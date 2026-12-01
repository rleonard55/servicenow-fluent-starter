using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ServiceNowFluent;

internal sealed partial class ProjectDependencyCache(string project, string packageName, string archivePath,
    string? legacyArchivePath = null, bool frozenRecipe = false)
{
    private const string LockFile = "package-lock.json";
    private const string Modules = "node_modules";
    private static readonly string[] InstallScripts =
        ["preinstall", "install", "postinstall", "prepublish", "preprepare", "prepare", "postprepare", "dependencies"];
    private static readonly JsonSerializerOptions LockFormat = new() { WriteIndented = true };

    private string SourceArchive => File.Exists(archivePath) ? archivePath : legacyArchivePath ?? archivePath;
    internal string ArchivePath => archivePath;
    internal bool UsesFrozenRecipe => frozenRecipe;
    internal bool IsAvailable => File.Exists(SourceArchive) && (!frozenRecipe || HasRequiredEntries());

    internal bool HasRequiredEntries()
    {
        try
        {
            using var archive = ZipFile.OpenRead(SourceArchive);
            return archive.GetEntry(LockFile) is { } entry && archive.GetEntry("node_modules/.bin/now-sdk.cmd") is not null
                && (!frozenRecipe || ValidFrozenLock(entry));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return false;
        }
    }

    internal static ProjectDependencyCache? ForProject(string project, string tools, bool useRecipe = true)
    {
        if (Path.Exists(Path.Combine(project, LockFile)) || Path.Exists(Path.Combine(project, Modules))
            || Path.Exists(Path.Combine(project, ".npmrc")) || Path.Exists(Path.Combine(project, "npm-shrinkwrap.json")))
            return null;

        if (JsonNode.Parse(File.ReadAllText(Path.Combine(project, "package.json"))) is not JsonObject manifest ||
            manifest["name"] is not JsonValue package || !package.TryGetValue<string>(out var name))
            return null;

        if (manifest["scripts"] is JsonObject scripts)
        {
            if (InstallScripts.Any(scripts.ContainsKey))
                return null;
            scripts.Remove("deploy:dev");
        }
        manifest.Remove("name");

        return ForManifest(project, name, manifest, tools, useRecipe);
    }

    internal static ProjectDependencyCache ForRecipe(string tools) => ForManifest(Path.Combine(tools, ".base-recipe"),
        "fluent-starter-dependencies", DependencyRecipe.Manifest, tools, useRecipe: true);

    private static ProjectDependencyCache ForManifest(string project, string name, JsonObject manifest, string tools, bool useRecipe)
    {
        var legacyManifest = manifest.DeepClone().AsObject();
        legacyManifest.Remove("name");
        if (legacyManifest["scripts"] is JsonObject scripts) scripts.Remove("deploy:dev");
        var legacyKey = DependencyRecipe.Hash(legacyManifest.ToJsonString());
        var frozen = useRecipe && DependencyRecipe.Matches(manifest);
        var key = DependencyRecipe.Hash(DependencyRecipe.CanonicalManifest(manifest) + (frozen ? "|" + DependencyRecipe.Identity : ""));
        var directory = Path.Combine(tools, "project-dependencies-v1");
        return new(project, name, Path.Combine(directory, key + ".zip"), Path.Combine(directory, legacyKey + ".zip"), frozen);
    }

    private static bool ValidFrozenLock(ZipArchiveEntry entry)
    {
        if (entry.Length > 4 * 1024 * 1024) return false;
        using var reader = new StreamReader(entry.Open());
        return JsonNode.Parse(reader.ReadToEnd()) is JsonObject npmLock && DependencyRecipe.MatchesLock(npmLock);
    }

    internal async Task<bool> TryRestore(CancellationToken cancellationToken, Action<int>? reportProgress = null)
    {
        // Stage beside the local cache to avoid extracting thousands of files in a synced project.
        // A different project drive keeps staging beside the project so dependencies can still be moved into place.
        var cacheDirectory = Path.GetDirectoryName(Path.GetFullPath(archivePath))!;
        var stagingParent = string.Equals(Path.GetPathRoot(Path.GetFullPath(project)), Path.GetPathRoot(cacheDirectory),
            StringComparison.OrdinalIgnoreCase) ? cacheDirectory : Path.GetDirectoryName(project)!;
        var staging = Path.Combine(stagingParent, $".fluent-dependencies-{Guid.NewGuid():N}");
        try
        {
            if (stagingParent == cacheDirectory && await Prepare(cancellationToken, reportProgress))
            {
                using var lease = await AcquirePreparationLock(cancellationToken);
                using var source = File.OpenRead(SourceArchive);
                var fingerprint = Convert.ToHexString(await SHA256.HashDataAsync(source, cancellationToken));
                if (ReadyIsValid(fingerprint)) Directory.Move(ReadyDirectory, staging);
            }
            if (!Directory.Exists(staging)) await ExtractArchive(staging, cancellationToken, reportProgress);
            var modules = Path.Combine(staging, Modules);
            if (!File.Exists(Path.Combine(modules, ".bin", "now-sdk.cmd")))
                return false;

            var lockPath = Path.Combine(staging, LockFile);
            if (JsonNode.Parse(await File.ReadAllTextAsync(lockPath, cancellationToken)) is not JsonObject npmLock ||
                npmLock["packages"] is not JsonObject packages || packages[""] is not JsonObject rootPackage
                || (frozenRecipe && !DependencyRecipe.MatchesLock(npmLock)))
                return false;
            npmLock["name"] = packageName;
            rootPackage["name"] = packageName;
            await File.WriteAllTextAsync(lockPath, npmLock.ToJsonString(LockFormat) + "\n", cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            var installedModules = Path.Combine(project, Modules);
            var installedLock = Path.Combine(project, LockFile);
            if (Path.Exists(installedModules) || Path.Exists(installedLock)) return false;
            Directory.Move(modules, installedModules);
            try { File.Move(lockPath, installedLock); }
            catch
            {
                try { Directory.Move(installedModules, modules); }
                catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
                {
                    throw new InvalidOperationException("Dependency publication could not be rolled back. Inspect the project before retrying setup.", rollback);
                }
                throw;
            }
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private async Task ExtractArchive(string staging, CancellationToken cancellationToken, Action<int>? reportProgress)
    {
        // Each worker uses its own reader. Keep the index open so the cache cannot be replaced mid-restore.
        var sourcePath = SourceArchive;
        using var index = ZipFile.OpenRead(sourcePath);
        var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        var files = new List<(int EntryIndex, string Destination)>(index.Entries.Count);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < index.Entries.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = index.Entries[i];
            if (Path.IsPathRooted(entry.FullName) || entry.FullName.Contains(':'))
                throw new InvalidDataException("The dependency cache contains an invalid path.");
            var destination = Path.GetFullPath(entry.FullName, staging);
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The dependency cache contains a path outside the project staging folder.");

            if (entry.Name.Length == 0)
            {
                directories.Add(destination);
                continue;
            }
            files.Add((i, destination));
            directories.Add(Path.GetDirectoryName(destination)!);
        }

        foreach (var directory in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(directory);
        }
        if (files.Count == 0)
            return;

        var workers = Math.Min(4, files.Count);
        var restored = 0;
        var lastPercent = 0;
        var reportEvery = Math.Max(1, files.Count / 20);
        var reportLock = new object();
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(Enumerable.Range(0, workers), options, (worker, token) =>
        {
            using var archive = ZipFile.OpenRead(sourcePath);
            for (var i = worker; i < files.Count; i += workers)
            {
                token.ThrowIfCancellationRequested();
                var (entryIndex, destination) = files[i];
                archive.Entries[entryIndex].ExtractToFile(destination);
                var count = Interlocked.Increment(ref restored);
                if (reportProgress is null || (count < files.Count && count % reportEvery != 0))
                    continue;
                lock (reportLock)
                {
                    var percent = (int)(Volatile.Read(ref restored) * 100L / files.Count);
                    if (percent > lastPercent)
                    {
                        lastPercent = percent;
                        reportProgress(percent);
                    }
                }
            }
            return ValueTask.CompletedTask;
        });
    }


    internal void Save(CancellationToken cancellationToken = default)
    {
        var modules = Path.Combine(project, Modules);
        if (!File.Exists(Path.Combine(modules, ".bin", "now-sdk.cmd")))
            throw new InvalidDataException("The project dependencies are missing the ServiceNow SDK command.");
        if (frozenRecipe && (JsonNode.Parse(File.ReadAllText(Path.Combine(project, LockFile))) is not JsonObject npmLock
            || !DependencyRecipe.MatchesLock(npmLock)))
            throw new InvalidDataException("The installed dependencies do not match the bundled recipe.");

        var staging = archivePath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);
            using (var archive = ZipFile.Open(staging, ZipArchiveMode.Create))
            {
                archive.CreateEntryFromFile(Path.Combine(project, LockFile), LockFile, CompressionLevel.Fastest);
                foreach (var file in Directory.EnumerateFiles(modules, "*", SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entry = Path.GetRelativePath(project, file).Replace(Path.DirectorySeparatorChar, '/');
                    archive.CreateEntryFromFile(file, entry, CompressionLevel.Fastest);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(staging, archivePath, overwrite: true);
        }
        finally
        {
            try { File.Delete(staging); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
