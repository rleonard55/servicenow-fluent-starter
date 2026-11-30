using System.IO.Compression;
using System.Reflection;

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
                    (await ToolProcess.Run(executable, [cli, "--install-extension", extension], folder.FullName,
                        cancellationToken: timeout.Token, environment: new Dictionary<string, string> { ["ELECTRON_RUN_AS_NODE"] = "1" }))
                        .RequireSuccess($"Registering the {name} command");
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
