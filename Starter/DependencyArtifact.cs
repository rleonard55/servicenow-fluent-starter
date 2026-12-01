using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace ServiceNowFluent;

internal sealed class DependencyArtifact(HttpClient http, string tools, Version version)
{
    private const string Repository = "rleonard55/servicenow-fluent-starter";
    private const long MaximumArchiveSize = 512L * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    internal static string AssetName => $"ProjectDependencies-{DependencyRecipe.Identity.ToLowerInvariant()}.zip";
    private sealed record Release(string TagName, bool Draft, bool Prerelease, Asset[] Assets);
    private sealed record Asset(string Name, string State, long Size, string Digest, string BrowserDownloadUrl);

    internal async Task<bool> Stage(Action<string> report, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var cache = ProjectDependencyCache.ForRecipe(tools);
        if (cache.HasRequiredEntries()) return true;
        var tag = "v" + version.ToString(3);
        report("Checking for the pinned dependency download…");
        using var check = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        check.CancelAfter(TimeSpan.FromSeconds(12));
        using var response = await http.GetAsync($"https://api.github.com/repos/{Repository}/releases/tags/{tag}",
            HttpCompletionOption.ResponseHeadersRead, check.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        response.EnsureSuccessStatusCode();
        using var metadata = new MemoryStream();
        await CopyBounded(response.Content, metadata, 1024 * 1024, null, check.Token);
        var release = JsonSerializer.Deserialize<Release>(metadata.ToArray(), Json);
        if (release is null || release.Draft || release.Prerelease || release.TagName != tag)
            throw new InvalidDataException("The dependency release metadata is invalid.");
        var assets = release.Assets?.Where(item => item is not null && item.Name == AssetName).ToArray() ?? [];
        if (assets.Length == 0) return false;
        var url = $"https://github.com/{Repository}/releases/download/{tag}/{AssetName}";
        if (assets.Length != 1 || assets[0] is not { State: "uploaded", Size: > 0 and <= MaximumArchiveSize } asset
            || asset.BrowserDownloadUrl != url || !ValidDigest(asset.Digest))
            throw new InvalidDataException("The dependency asset metadata is invalid.");

        var destination = cache.ArchivePath;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var partial = destination + "." + Guid.NewGuid().ToString("N") + ".download";
        try
        {
            using var download = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            download.CancelAfter(TimeSpan.FromMinutes(5));
            using var content = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, download.Token);
            content.EnsureSuccessStatusCode();
            if (content.Content.Headers.ContentLength is long length && length != asset.Size)
                throw new InvalidDataException("The dependency download size differs from the release metadata.");
            report("Downloading pinned project dependencies… 0%");
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var received = await CopyBounded(content.Content, output, asset.Size,
                    percent => report($"Downloading pinned project dependencies… {percent}%"), download.Token);
                if (received != asset.Size) throw new InvalidDataException("The dependency download was incomplete.");
            }
            report("Verifying the pinned dependency download…");
            await using (var input = File.OpenRead(partial))
            {
                var digest = Convert.ToHexString(await SHA256.HashDataAsync(input, download.Token));
                if (!digest.Equals(asset.Digest[7..], StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The dependency download checksum did not match.");
            }
            ValidateArchive(partial);
            cancellationToken.ThrowIfCancellationRequested();
            // Concurrent callers may publish the same verified recipe; existing
            // usable local caches take precedence over a redundant download.
            if (!cache.HasRequiredEntries()) File.Move(partial, destination, overwrite: true);
            return true;
        }
        finally { File.Delete(partial); }
    }

    internal static void ValidateArchive(string path)
    {
        var candidate = new ProjectDependencyCache("", "fluent-starter-dependencies", path, frozenRecipe: true);
        if (!candidate.HasRequiredEntries()) throw new InvalidDataException("The dependency archive does not match the pinned recipe.");
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count > 100_000) throw new InvalidDataException("The dependency archive has too many entries.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name.Length > 4096 || name.Contains(':') || name.Contains('\0') || name.StartsWith('/')
                || name.Split('/').Any(part => part is "." or "..") || !names.Add(name)
                || !(name == "package-lock.json" || name.StartsWith("node_modules/", StringComparison.Ordinal))
                || ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                throw new InvalidDataException("The dependency archive contains an invalid entry.");
            expanded = checked(expanded + entry.Length);
            if (expanded > 1024L * 1024 * 1024) throw new InvalidDataException("The expanded dependency archive is too large.");
        }
    }

    private static bool ValidDigest(string? value) => value is { Length: 71 } && value.StartsWith("sha256:", StringComparison.Ordinal)
        && value.AsSpan(7).ToArray().All(Uri.IsHexDigit);

    private static async Task<long> CopyBounded(HttpContent content, Stream output, long maximum,
        Action<int>? report, CancellationToken token)
    {
        await using var input = await content.ReadAsStreamAsync(token);
        var buffer = new byte[81920];
        long received = 0;
        var previous = -1;
        int count;
        while ((count = await input.ReadAsync(buffer, token)) > 0)
        {
            received += count;
            if (received > maximum) throw new InvalidDataException("The dependency response is larger than expected.");
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            var percent = (int)(received * 100 / maximum);
            if (percent != previous) { report?.Invoke(percent); previous = percent; }
        }
        return received;
    }
}
