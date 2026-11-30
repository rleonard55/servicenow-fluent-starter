using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ServiceNowFluent;

internal sealed class ProjectDependencyCache(string project, string packageName, string archivePath)
{
    private const string LockFile = "package-lock.json";
    private const string Modules = "node_modules";
    private static readonly string[] InstallScripts =
        ["preinstall", "install", "postinstall", "prepublish", "preprepare", "prepare", "postprepare", "dependencies"];
    private static readonly JsonSerializerOptions LockFormat = new() { WriteIndented = true };

    internal bool IsAvailable => File.Exists(archivePath);

    internal bool HasRequiredEntries()
    {
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            return archive.GetEntry(LockFile) is not null && archive.GetEntry("node_modules/.bin/now-sdk.cmd") is not null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    internal static ProjectDependencyCache? ForProject(string project, string tools)
    {
        if (File.Exists(Path.Combine(project, LockFile)) || Directory.Exists(Path.Combine(project, Modules)))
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

        // The scaffold pins Node and direct dependencies in this manifest. Project names and auth aliases vary.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifest.ToJsonString())));
        return new ProjectDependencyCache(project, name, Path.Combine(tools, "project-dependencies-v1", key + ".zip"));
    }

    internal async Task<bool> TryRestore(CancellationToken cancellationToken)
    {
        // Stage on the project volume so an interrupted restore never exposes half an install.
        var staging = Path.Combine(Path.GetDirectoryName(project)!, $".fluent-dependencies-{Guid.NewGuid():N}");
        try
        {
            await ZipFile.ExtractToDirectoryAsync(archivePath, staging, cancellationToken);
            var modules = Path.Combine(staging, Modules);
            if (!File.Exists(Path.Combine(modules, ".bin", "now-sdk.cmd")))
                return false;

            var lockPath = Path.Combine(staging, LockFile);
            if (JsonNode.Parse(await File.ReadAllTextAsync(lockPath, cancellationToken)) is not JsonObject npmLock ||
                npmLock["packages"] is not JsonObject packages || packages[""] is not JsonObject rootPackage)
                return false;
            npmLock["name"] = packageName;
            rootPackage["name"] = packageName;
            await File.WriteAllTextAsync(lockPath, npmLock.ToJsonString(LockFormat) + "\n", cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(modules, Path.Combine(project, Modules));
            File.Move(lockPath, Path.Combine(project, LockFile));
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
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

    internal void Save(CancellationToken cancellationToken = default)
    {
        var modules = Path.Combine(project, Modules);
        if (!File.Exists(Path.Combine(modules, ".bin", "now-sdk.cmd")))
            throw new InvalidDataException("The project dependencies are missing the ServiceNow SDK command.");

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
