using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ServiceNowFluent;

internal sealed partial class ReleaseUpdater(HttpClient http, string cachePath)
{
    private const string Repository = "rleonard55/servicenow-fluent-starter";
    private const string AssetName = "Install-ServiceNowFluent.exe";
    private const long MaximumInstallerSize = 512 * 1024 * 1024;
    private static readonly Uri LatestRelease = new($"https://api.github.com/repos/{Repository}/releases/latest");
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record Release(string TagName, bool Draft, bool Prerelease, Asset[] Assets);
    private sealed record Asset(string Name, string State, long Size, string Digest, string BrowserDownloadUrl);
    internal record Update(Version Version, string Installer);

    internal static HttpClient CreateClient(Version installedVersion)
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"ServiceNowFluentStarter/{installedVersion}");
        return client;
    }

    internal async Task<Update?> Stage(Version installedVersion, CancellationToken cancellationToken)
    {
        try
        {
            RemoveAppliedUpdates(installedVersion);
            using var checkTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            checkTimeout.CancelAfter(TimeSpan.FromSeconds(12));
            var release = await http.GetFromJsonAsync<Release>(LatestRelease, Json, checkTimeout.Token);
            if (release is null || release.Draft || release.Prerelease ||
                !TryVersion(release.TagName, out var version) || version <= installedVersion)
                return null;

            var asset = release.Assets?.SingleOrDefault(item => item.Name == AssetName);
            var url = $"https://github.com/{Repository}/releases/download/{release.TagName}/{AssetName}";
            if (asset is null || asset.State != "uploaded" || asset.BrowserDownloadUrl != url ||
                asset.Size is <= 0 or > MaximumInstallerSize || !Sha256Pattern().IsMatch(asset.Digest ?? ""))
                return null;

            Directory.CreateDirectory(cachePath);
            var installer = Path.Combine(cachePath, $"Install-ServiceNowFluent-{version}.exe");
            if (await Matches(installer, asset, version, cancellationToken))
                return new Update(version, installer);

            var partial = Path.Combine(cachePath, Guid.NewGuid().ToString("N") + ".download");
            try
            {
                using var response = await http.GetAsync(new Uri(url), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long length && length != asset.Size)
                    return null;

                await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    long received = 0;
                    int count;
                    while ((count = await input.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        received += count;
                        if (received > asset.Size)
                            return null;
                        await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    }
                }
                if (!await Matches(partial, asset, version, cancellationToken))
                    return null;
                File.Move(partial, installer, overwrite: true);
                return new Update(version, installer);
            }
            finally
            {
                File.Delete(partial);
            }
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or JsonException
            or UnauthorizedAccessException or InvalidOperationException)
        {
            // An unreachable release or failed download leaves the current installation in use.
            return null;
        }
    }

    private static async Task<bool> Matches(string path, Asset asset, Version expectedVersion, CancellationToken cancellationToken)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != asset.Size)
            return false;
        await using var input = File.OpenRead(path);
        var digest = Convert.ToHexString(await SHA256.HashDataAsync(input, cancellationToken));
        if (!asset.Digest.AsSpan("sha256:".Length).Equals(digest, StringComparison.OrdinalIgnoreCase))
            return false;
        return ReadVersion(path) == expectedVersion;
    }

    internal static Version ReadVersion(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    }

    private void RemoveAppliedUpdates(Version installedVersion)
    {
        if (!Directory.Exists(cachePath))
            return;
        const string prefix = "Install-ServiceNowFluent-";
        foreach (var file in Directory.EnumerateFiles(cachePath, prefix + "*.exe"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                Version.TryParse(name[prefix.Length..], out var version) && version <= installedVersion)
            {
                try { File.Delete(file); }
                catch (IOException) { } // The previous updater may still be running.
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static bool TryVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (tag is null || !TagPattern().IsMatch(tag) || !Version.TryParse(tag[1..], out var parsed))
            return false;
        version = parsed;
        return true;
    }

    [GeneratedRegex(@"\Av(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\z")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"\Asha256:[0-9a-fA-F]{64}\z")]
    private static partial Regex Sha256Pattern();
}
