using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ServiceNowFluent;

internal static class DependencyArtifactTests
{
    internal static (string Name, Func<Task> Run)[] Cases =>
    [
        ("release cache download validates and restores", () => Exercise("valid")),
        ("missing release cache preserves npm fallback", () => Exercise("missing")),
        ("release cache rejects wrong digest", () => Exercise("digest")),
        ("release cache rejects truncated download", () => Exercise("truncated")),
        ("release cache rejects wrong frozen recipe", () => Exercise("recipe")),
        ("release cache rejects archive traversal", () => Exercise("traversal")),
        ("release cache rejects unexpected asset URL", () => Exercise("url")),
        ("release cache rejects a different release tag", () => Exercise("tag")),
        ("release cache cancellation leaves no download", () => Exercise("cancel")),
        ("release cache cancellation removes an active download", () => Exercise("cancel-transfer"))
    ];

    private static async Task Exercise(string scenario)
    {
        var root = Path.Combine(Path.GetTempPath(), "fluent-artifact-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var source = Path.Combine(root, "source");
            Directory.CreateDirectory(source);
            await File.WriteAllTextAsync(Path.Combine(source, "package.json"), DependencyRecipe.Manifest.ToJsonString());
            Check(await DependencyRecipe.WriteLock(source, CancellationToken.None), "Fixture lock failed.");
            var npmLock = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(source, "package-lock.json")))!;
            if (scenario == "recipe") npmLock["lockfileVersion"] = -1;
            using var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            {
                await Write(zip, "package-lock.json", npmLock.ToJsonString());
                await Write(zip, "node_modules/.bin/now-sdk.cmd", "fixture");
                if (scenario == "traversal") await Write(zip, "../escaped.txt", "untrusted");
            }
            var body = bytes.ToArray();
            var digest = Convert.ToHexString(SHA256.HashData(body));
            var name = DependencyArtifact.AssetName;
            var url = $"https://github.com/rleonard55/servicenow-fluent-starter/releases/download/v0.1.29/{name}";
            var metadata = JsonSerializer.Serialize(new
            {
                tag_name = scenario == "tag" ? "v0.1.28" : "v0.1.29", draft = false, prerelease = false,
                assets = new[] { new { name, state = "uploaded", size = body.Length,
                    digest = "sha256:" + (scenario == "digest" ? new string('0', 64) : digest),
                    browser_download_url = scenario == "url" ? "https://example.invalid/archive.zip" : url } }
            });
            using var cancellation = new CancellationTokenSource();
            if (scenario == "cancel") cancellation.Cancel();
            using var client = new HttpClient(new Handler(request =>
            {
                if (request.RequestUri!.Host == "api.github.com")
                    return scenario == "missing" ? new(HttpStatusCode.NotFound)
                        : new(HttpStatusCode.OK) { Content = new StringContent(metadata, Encoding.UTF8, "application/json") };
                Check(request.RequestUri.ToString() == url, "Unapproved download URL requested.");
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(scenario == "truncated" ? body[..^1] : body) };
            }));
            var tools = Path.Combine(root, "tools");
            var artifact = new DependencyArtifact(client, tools, new Version(0, 1, 29));
            var cache = ProjectDependencyCache.ForRecipe(tools);
            var rejected = false;
            var downloadUpdates = 0;
            try
            {
                var available = await artifact.Stage(message =>
                {
                    if (scenario == "cancel-transfer" && message.StartsWith("Downloading", StringComparison.Ordinal)
                        && ++downloadUpdates == 2)
                    {
                        Check(Directory.EnumerateFiles(root, "*.download", SearchOption.AllDirectories).Any(),
                            "Cancellation did not intersect an active partial file.");
                        cancellation.Cancel();
                    }
                }, cancellation.Token);
                Check(available == (scenario == "valid"), "Unexpected availability.");
            }
            catch (OperationCanceledException) when (scenario is "cancel" or "cancel-transfer") { rejected = true; }
            catch (InvalidDataException) when (scenario is not ("valid" or "missing" or "cancel" or "cancel-transfer")) { rejected = true; }
            if (scenario is not ("valid" or "missing")) Check(rejected, "Untrusted cache was accepted.");
            Check(cache.HasRequiredEntries() == (scenario == "valid"), "Unexpected published cache.");
            Check(!Directory.EnumerateFiles(root, "*.download", SearchOption.AllDirectories).Any(), "Partial download remained.");
            Check(!File.Exists(Path.Combine(root, "escaped.txt")), "Archive escaped staging.");
            if (scenario == "valid")
            {
                var project = Path.Combine(root, "app");
                Directory.CreateDirectory(project);
                var manifest = DependencyRecipe.Manifest;
                manifest["name"] = "downloaded-cache-app";
                await File.WriteAllTextAsync(Path.Combine(project, "package.json"), manifest.ToJsonString());
                Check(await ProjectDependencyCache.ForProject(project, tools)!.TryRestore(CancellationToken.None), "Downloaded cache did not restore.");
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task Write(ZipArchive zip, string path, string text)
    {
        await using var stream = zip.CreateEntry(path).Open();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }
}
