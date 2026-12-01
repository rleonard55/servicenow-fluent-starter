using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using ServiceNowFluent;

if (args is ["--verify-release", var releaseVersion, var verificationDirectory])
{
    using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ServiceNowFluent-ReleaseVerification/" + releaseVersion);
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    using var verificationTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
    var verified = await new DependencyArtifact(client, Path.GetFullPath(verificationDirectory), Version.Parse(releaseVersion))
        .Stage(Console.WriteLine, verificationTimeout.Token);
    Console.WriteLine(verified ? "Published dependency asset verified." : "The release has no matching dependency asset.");
    return verified ? 0 : 1;
}

if (args is not [var node, var outputDirectory])
{
    Console.Error.WriteLine("Usage: DependencyArtifact <pinned-node.exe> <output-directory>");
    return 2;
}
node = Path.GetFullPath(node);
outputDirectory = Path.GetFullPath(outputDirectory);
var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
var staging = Path.GetFullPath(Path.Combine(parent, "fluent-asset-" + Guid.NewGuid().ToString("N")));
if (!staging.StartsWith(parent, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected asset staging path.");
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
try
{
    Directory.CreateDirectory(staging);
    Directory.CreateDirectory(outputDirectory);
    var npm = Path.Combine(Path.GetDirectoryName(node)!, "node_modules", "npm", "bin", "npm-cli.js");
    if ((await Run(["--version"])).Output.Trim() != "v" + DependencyRecipe.NodeVersion
        || (await Run([npm, "--version"])).Output.Trim() != DependencyRecipe.NpmVersion)
        throw new InvalidOperationException("The asset must use the recipe's pinned Node and npm versions.");
    await File.WriteAllTextAsync(Path.Combine(staging, "package.json"), DependencyRecipe.Manifest.ToJsonString());
    var cache = ProjectDependencyCache.ForProject(staging, Path.Combine(staging, "cache"))!;
    if (!await DependencyRecipe.WriteLock(staging, timeout.Token)) throw new InvalidOperationException("Cannot write the frozen recipe.");
    var before = await File.ReadAllBytesAsync(Path.Combine(staging, "package-lock.json"));
    Console.WriteLine("Installing the frozen dependency graph in local staging…");
    var install = await Run([npm, "ci", "--prefer-offline", "--no-fund", "--include=dev"]);
    if (install.Code != 0) throw new InvalidOperationException("npm ci failed. Inspect npm's local log; no cache asset was published.");
    var after = await File.ReadAllBytesAsync(Path.Combine(staging, "package-lock.json"));
    if (!before.SequenceEqual(after))
        throw new InvalidDataException("npm ci changed the frozen lockfile.");
    Console.WriteLine("Auditing the complete dependency graph…");
    var audit = await Run([npm, "audit", "--json"]);
    var result = JsonNode.Parse(audit.Output) ?? throw new InvalidDataException("npm audit returned no JSON result.");
    await File.WriteAllTextAsync(Path.Combine(outputDirectory, "dependency-audit.json"), result.ToJsonString());
    if (result["error"] is not null || result["metadata"]?["vulnerabilities"] is not JsonObject vulnerabilities)
        throw new InvalidOperationException("Dependency audit did not complete. No cache asset was published.");
    if (vulnerabilities["high"]!.GetValue<int>() > 0 || vulnerabilities["critical"]!.GetValue<int>() > 0)
        throw new InvalidOperationException("Dependency audit reports high or critical vulnerabilities. No cache asset was published; review dependency-audit.json.");
    cache.Save(timeout.Token);
    DependencyArtifact.ValidateArchive(cache.ArchivePath);
    var inventory = new JsonArray();
    using (var zip = ZipFile.OpenRead(cache.ArchivePath))
    {
        foreach (var entry in zip.Entries.Where(entry => entry.FullName.StartsWith("node_modules/", StringComparison.Ordinal)
            && entry.FullName.EndsWith("/package.json", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open());
            var manifest = JsonNode.Parse(await reader.ReadToEndAsync());
            if (manifest?["name"] is null || manifest["version"] is null) continue;
            inventory.Add(new JsonObject { ["name"] = manifest["name"]!.DeepClone(), ["version"] = manifest["version"]!.DeepClone(),
                ["license"] = manifest["license"]?.DeepClone() });
        }
    }
    await File.WriteAllTextAsync(Path.Combine(outputDirectory, "dependency-licenses.json"), inventory.ToJsonString());
    var asset = Path.Combine(outputDirectory, DependencyArtifact.AssetName);
    File.Copy(cache.ArchivePath, asset, overwrite: false);
    await using var input = File.OpenRead(asset);
    var digest = Convert.ToHexString(await SHA256.HashDataAsync(input, timeout.Token)).ToLowerInvariant();
    await File.WriteAllTextAsync(asset + ".sha256", digest + "  " + DependencyArtifact.AssetName + "\n");
    Console.WriteLine("Created " + DependencyArtifact.AssetName);
    Console.WriteLine("Review the audit, license inventory, and included package notices before release upload. Nothing was uploaded.");
    return 0;
}
catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
finally { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }

async Task<(int Code, string Output)> Run(string[] command)
{
    var start = new ProcessStartInfo(node) { WorkingDirectory = staging, UseShellExecute = false, CreateNoWindow = true,
        RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var argument in command) start.ArgumentList.Add(argument);
    start.Environment["PATH"] = Path.GetDirectoryName(node) + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
    start.Environment["NO_TELEMETRY"] = "1";
    using var child = Process.Start(start)!;
    var output = child.StandardOutput.ReadToEndAsync(timeout.Token);
    var error = child.StandardError.ReadToEndAsync(timeout.Token);
    try { await child.WaitForExitAsync(timeout.Token); }
    catch { if (!child.HasExited) child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); throw; }
    await error; // Never copy registry configuration or raw npm diagnostics into a release asset.
    return (child.ExitCode, await output);
}
