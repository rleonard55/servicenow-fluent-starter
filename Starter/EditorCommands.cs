using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ServiceNowFluent;

internal static class EditorCommands
{
    internal static async Task Install()
    {
        var editors = new List<(ProjectDestination Destination, string Executable, string Cli)>();
        foreach (var destination in new[] { ProjectDestination.VsCode, ProjectDestination.Antigravity })
        {
            var executable = Workstation.FindEditor(destination);
            if (executable is null)
                continue;
            var cli = FindCli(Path.GetDirectoryName(executable)!);
            if (cli is not null)
                editors.Add((destination, executable, cli));
        }
        if (editors.Count == 0)
            return;

        var folder = Directory.CreateTempSubdirectory("fluent-starter-extension-");
        var extension = Path.Combine(folder.FullName, "servicenow-fluent-starter.vsix");
        try
        {
            CreatePackage(extension);
            foreach (var (destination, executable, cli) in editors)
            {
                var name = Workstation.DestinationName(destination);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                try
                {
                    var result = await ToolProcess.Run(executable, [cli, "--install-extension", extension], folder.FullName,
                        cancellationToken: timeout.Token, environment: new Dictionary<string, string> { ["ELECTRON_RUN_AS_NODE"] = "1" });
                    // Antigravity can crash after committing the installation. A success message alone
                    // is insufficient: require its native lookup and the exact bundled runtime content.
                    if (destination == ProjectDestination.Antigravity && result.ExitCode == 134
                        && result.Error.Contains("extensionManagementService depends on antigravityAnalytics which is NOT registered.", StringComparison.Ordinal)
                        && await VerifyInstalledExtension(executable, cli, folder.FullName, timeout.Token))
                    {
                        Trace.TraceWarning("The {0} extension CLI exited with code {1}; native lookup and bundled extension content verified registration.", name, result.ExitCode);
                        continue;
                    }
                    result.RequireSuccess($"Registering the {name} command");
                }
                catch (OperationCanceledException error) when (timeout.IsCancellationRequested)
                {
                    throw new TimeoutException($"Registering the {name} command timed out.", error);
                }
            }
        }
        finally
        {
            File.Delete(extension);
            folder.Delete();
        }
    }

    private static async Task<bool> VerifyInstalledExtension(string executable, string cli, string directory, CancellationToken token)
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var manifest = assembly.GetManifestResourceStream("Editor.package.json");
            if (manifest is null || JsonNode.Parse(manifest) is not JsonObject expected)
                return false;
            var id = $"{expected["publisher"]!.GetValue<string>()}.{expected["name"]!.GetValue<string>()}";
            var located = await ToolProcess.Run(executable, [cli, "--locate-extension", id], directory,
                cancellationToken: token, environment: new Dictionary<string, string> { ["ELECTRON_RUN_AS_NODE"] = "1" });
            if (located.ExitCode != 0)
                return false;
            var paths = located.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (paths.Length != 1 || !Path.IsPathFullyQualified(paths[0]))
                return false;
            var manifestPath = Path.Combine(paths[0], "package.json");
            if (new FileInfo(manifestPath).Length > 1024 * 1024
                || JsonNode.Parse(File.ReadAllText(manifestPath)) is not JsonObject actual)
                return false;
            // Editors add installation metadata; all authored manifest fields must still match.
            actual.Remove("__metadata");
            if (!JsonNode.DeepEquals(expected, actual))
                return false;
            using var script = assembly.GetManifestResourceStream("Editor.extension.js");
            var scriptPath = Path.Combine(paths[0], "extension.js");
            if (script is null || new FileInfo(scriptPath).Length != script.Length)
                return false;
            using var expectedScript = new MemoryStream();
            script.CopyTo(expectedScript);
            return expectedScript.ToArray().AsSpan().SequenceEqual(File.ReadAllBytes(scriptPath));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            // Preserve the original installation failure when readback is unavailable or invalid.
            return false;
        }
    }

    private static string? FindCli(string installDirectory)
    {
        static string CliIn(string root) => Path.Combine(root, "resources", "app", "out", "cli.js");
        var standard = CliIn(installDirectory);
        if (File.Exists(standard))
            return standard;

        // Some editor installers place the active resources in a versioned directory.
        return Directory.EnumerateDirectories(installDirectory)
            .Select(CliIn).Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static void CreatePackage(string path)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (resource, name) in new[]
        {
            ("Editor.ContentTypes.xml", "[Content_Types].xml"),
            ("Editor.extension.vsixmanifest", "extension.vsixmanifest"),
            ("Editor.package.json", "extension/package.json"),
            ("Editor.extension.js", "extension/extension.js")
        })
        {
            using var input = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException("The bundled editor extension is incomplete.");
            using var output = zip.CreateEntry(name).Open();
            input.CopyTo(output);
        }
    }
}
