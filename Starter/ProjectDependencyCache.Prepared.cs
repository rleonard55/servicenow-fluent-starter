using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ServiceNowFluent;

internal sealed partial class ProjectDependencyCache
{
    private string ReadyDirectory => archivePath + ".ready";
    private const string ReadyMarker = ".fluent-ready-sha256";

    internal async Task<bool> Prepare(CancellationToken cancellationToken, Action<int>? reportProgress = null)
    {
        string? staging = null;
        string? obsolete = null;
        try
        {
            if (!HasRequiredEntries()) return false;
            using var lease = await AcquirePreparationLock(cancellationToken);
            // Hold the source open through publication so a cache replacement cannot mix versions.
            using var source = File.OpenRead(SourceArchive);
            var fingerprint = Convert.ToHexString(await SHA256.HashDataAsync(source, cancellationToken));
            if (ReadyIsValid(fingerprint)) return true;
            if (Directory.Exists(ReadyDirectory))
            {
                obsolete = Path.Combine(Path.GetDirectoryName(archivePath)!, $".fluent-dependencies-{Guid.NewGuid():N}");
                Directory.Move(ReadyDirectory, obsolete);
            }
            staging = Path.Combine(Path.GetDirectoryName(archivePath)!, $".fluent-dependencies-{Guid.NewGuid():N}");
            await ExtractArchive(staging, cancellationToken, reportProgress);
            if (!ValidPreparedContents(staging)) return false;
            await File.WriteAllTextAsync(Path.Combine(staging, ReadyMarker), fingerprint, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(staging, ReadyDirectory);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or ArgumentException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            DeletePreparation(staging);
            DeletePreparation(obsolete);
        }
    }

    private bool ReadyIsValid(string fingerprint)
    {
        try
        {
            var marker = Path.Combine(ReadyDirectory, ReadyMarker);
            return File.Exists(marker) && new FileInfo(marker).Length == 64
                && File.ReadAllText(marker) == fingerprint && ValidPreparedContents(ReadyDirectory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    private bool ValidPreparedContents(string directory)
    {
        var lockPath = Path.Combine(directory, LockFile);
        if (!File.Exists(Path.Combine(directory, Modules, ".bin", "now-sdk.cmd")) || !File.Exists(lockPath)
            || new FileInfo(lockPath).Length > 4 * 1024 * 1024) return false;
        return JsonNode.Parse(File.ReadAllText(lockPath)) is JsonObject npmLock
            && npmLock["packages"] is JsonObject packages && packages[""] is JsonObject
            && (!frozenRecipe || DependencyRecipe.MatchesLock(npmLock));
    }

    private async Task<FileStream> AcquirePreparationLock(CancellationToken cancellationToken)
    {
        var elapsed = Stopwatch.StartNew();
        Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return new FileStream(archivePath + ".prepare.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33 && elapsed.Elapsed < TimeSpan.FromMinutes(5))
            {
                await Task.Delay(100, cancellationToken);
            }
        }
    }

    private static void DeletePreparation(string? directory)
    {
        if (directory is null || !Directory.Exists(directory)) return;
        try { Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
