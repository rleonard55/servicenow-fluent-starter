using System.IO.Compression;
using System.Text.Json.Nodes;
using ServiceNowFluent;

// Exercise the real installer and process wrapper. Only the external editor process is a fixture.
if (args.Length > 1)
{
    var scenario = Environment.GetEnvironmentVariable("FLUENT_EDITOR_TEST_SCENARIO")!;
    var directory = Environment.GetEnvironmentVariable("FLUENT_EDITOR_TEST_DIRECTORY")!;
    var installed = Path.Combine(directory, "installed");
    if (args[1] == "--locate-extension")
    {
        if (args is not [_, "--locate-extension", "fluent-starter.servicenow-fluent-starter"])
            return 2;
        if (scenario == "lookup-failure")
        {
            Console.WriteLine(installed);
            return 1;
        }
        if (scenario != "unregistered" && Directory.Exists(installed)) Console.WriteLine(installed);
        return 0;
    }
    if (args is not [_, "--install-extension", var package]) return 2;
    if (scenario != "missing")
    {
        ZipFile.ExtractToDirectory(package, directory);
        Directory.Move(Path.Combine(directory, "extension"), installed);
        var manifestPath = Path.Combine(installed, "package.json");
        var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!.AsObject();
        manifest["__metadata"] = new JsonObject { ["source"] = "vsix" };
        if (scenario == "wrong-version") manifest["version"] = "0.0.0";
        if (scenario == "wrong-manifest") manifest["contributes"]!["commands"]!.AsArray().RemoveAt(0);
        File.WriteAllText(manifestPath, manifest.ToJsonString());
        if (scenario == "wrong-script")
        {
            var scriptPath = Path.Combine(installed, "extension.js");
            var script = File.ReadAllBytes(scriptPath);
            script[0] ^= 1;
            File.WriteAllBytes(scriptPath, script);
        }
        if (scenario == "invalid-manifest") File.WriteAllText(manifestPath, "{");
    }
    Console.WriteLine("Installing extensions...\nExtension 'servicenow-fluent-starter.vsix' was successfully installed.");
    if (scenario == "normal") return 0;
    Console.Error.WriteLine(scenario == "unrelated-error" ? "An unrelated installation failure." : "[createInstance] extensionManagementService depends on antigravityAnalytics which is NOT registered.");
    return 134;
}

var cliDirectory = Path.Combine(AppContext.BaseDirectory, "resources", "app", "out");
Directory.CreateDirectory(cliDirectory);
File.WriteAllText(Path.Combine(cliDirectory, "cli.js"), "// External editor fixture");
var cases = new (string Scenario, bool Success)[]
{
    ("normal", true),
    ("crash-after-install", true),
    ("missing", false),
    ("wrong-version", false),
    ("wrong-manifest", false),
    ("wrong-script", false),
    ("invalid-manifest", false),
    ("unregistered", false),
    ("lookup-failure", false),
    ("unrelated-error", false),
    ("vscode-crash", false)
};
var failures = 0;
foreach (var (scenario, expectedSuccess) in cases)
{
    var directory = Path.Combine(AppContext.BaseDirectory, "cases", scenario + "-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    Environment.SetEnvironmentVariable("FLUENT_EDITOR_TEST_SCENARIO", scenario);
    Environment.SetEnvironmentVariable("FLUENT_EDITOR_TEST_DIRECTORY", directory);
    var success = true;
    try { await EditorCommands.Install(); }
    catch (ToolProcess.ToolFailure error)
    {
        success = false;
        if (error.Result.ExitCode != 134) throw;
    }
    if (success != expectedSuccess)
    {
        Console.WriteLine($"FAIL {scenario}: expected success={expectedSuccess}, actual={success}");
        failures++;
    }
    else Console.WriteLine($"PASS {scenario}");
}
Environment.SetEnvironmentVariable("FLUENT_EDITOR_TEST_SCENARIO", null);
Environment.SetEnvironmentVariable("FLUENT_EDITOR_TEST_DIRECTORY", null);
Console.WriteLine($"{cases.Length - failures}/{cases.Length} passed");
return failures == 0 ? 0 : 1;

namespace ServiceNowFluent
{
    internal static class Workstation
    {
        internal static string Tools => AppContext.BaseDirectory;
        internal static string? FindEditor(ProjectDestination destination)
        {
            var target = Environment.GetEnvironmentVariable("FLUENT_EDITOR_TEST_SCENARIO") == "vscode-crash"
                ? ProjectDestination.VsCode : ProjectDestination.Antigravity;
            return destination == target ? Environment.ProcessPath : null;
        }
        internal static string DestinationName(ProjectDestination destination) =>
            destination == ProjectDestination.VsCode ? "VS Code" : "Antigravity IDE";
    }
}
