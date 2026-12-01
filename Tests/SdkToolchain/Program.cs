using System.Reflection;
using System.IO.Compression;
using System.Text.Json.Nodes;

const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
var assembly = Assembly.Load("ServiceNowFluent");
var recipe = assembly.GetType("ServiceNowFluent.DependencyRecipe", true)!;
var workstation = assembly.GetType("ServiceNowFluent.Workstation", true)!;
var cacheType = assembly.GetType("ServiceNowFluent.ProjectDependencyCache", true)!;
var identity = (string)recipe.GetField("Identity", Static)!.GetValue(null)!;
var directoryName = (string)recipe.GetProperty("SdkDirectoryName", Static)!.GetValue(null)!;
Check(directoryName == "sdk-4.14.3-" + identity.ToLowerInvariant(), "SDK path is not bound to the qualified graph.");
Console.WriteLine("PASS SDK directory is bound to the exact recipe, not the old vendor installation");
if (args.Length == 0) return 0;
if (args is not ["--qualify", var node, var archive, var parent]) return 2;

node = Path.GetFullPath(node);
archive = Path.GetFullPath(archive);
parent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
var root = Path.GetFullPath(Path.Combine(parent, "fluent-sdk-test-" + Guid.NewGuid().ToString("N")));
if (!root.StartsWith(parent, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected fixture path.");
Directory.CreateDirectory(root);
// Must be set before Workstation's static fields initialize. It affects this
// process only; no installed SDK, user credentials or real cache are modified.
Environment.SetEnvironmentVariable("LOCALAPPDATA", root);
Environment.SetEnvironmentVariable("NO_TELEMETRY", "1");
try
{
    var tools = (string)workstation.GetProperty("Tools", Static)!.GetValue(null)!;
    Check(tools.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "Isolation failed.");
    var nodeDirectory = Path.Combine(tools, "node-v24.22.3-win-x64");
    Directory.CreateDirectory(nodeDirectory);
    File.Copy(node, Path.Combine(nodeDirectory, "node.exe"));
    var npm = Path.Combine(nodeDirectory, "node_modules", "npm", "bin", "npm-cli.js");
    Directory.CreateDirectory(Path.GetDirectoryName(npm)!);
    await File.WriteAllTextAsync(npm, "throw new Error('SDK cache qualification must not run npm');");
    var oldEntry = Path.Combine(tools, "sdk-4.14.3", "node_modules", "@servicenow", "sdk", "bin", "index.js");
    Directory.CreateDirectory(Path.GetDirectoryName(oldEntry)!);
    const string oldMarker = "throw new Error('Unpatched SDK must never be selected');";
    await File.WriteAllTextAsync(oldEntry, oldMarker);

    var cache = cacheType.GetMethod("ForRecipe", Static)!.Invoke(null, [tools])!;
    var archivePath = (string)cacheType.GetProperty("ArchivePath", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cache)!;
    Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);
    File.Copy(archive, archivePath);
    var ensure = workstation.GetMethod("EnsureSdk", Static)!;
    Task Ensure(Action<string> status, CancellationToken token) => (Task)ensure.Invoke(null, [status, token])!;
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    try { await Ensure(_ => { }, cancelled.Token); throw new Exception("Pre-cancelled SDK setup succeeded."); }
    catch (OperationCanceledException) { }
    Check(!Directory.Exists(Path.Combine(tools, directoryName)) && !Directory.GetDirectories(tools, ".sdk-install-*").Any(),
        "Cancelled SDK setup exposed a tool or left staging.");
    Console.WriteLine("PASS cancelled SDK migration leaves no published tool or staging");

    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
    // A matching lock alone must not allow a launcher reporting another SDK.
    // Mutate only the fixture's copied cache; preserve the supplied source ZIP.
    using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Update))
    {
        const string entry = "node_modules/@servicenow/sdk/bin/index.js";
        zip.GetEntry(entry)!.Delete();
        using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
        writer.Write("console.log('0.0.0');");
    }
    try { await Ensure(_ => { }, timeout.Token); throw new Exception("A different SDK version was published."); }
    catch (InvalidDataException) { }
    Check(!Directory.Exists(Path.Combine(tools, directoryName)) && !Directory.GetDirectories(tools, ".sdk-install-*").Any(),
        "Wrong-version SDK setup exposed a tool or left staging.");
    Console.WriteLine("PASS a launcher reporting a different SDK version is rejected before publication");
    File.Copy(archive, archivePath, overwrite: true);

    await Ensure(_ => { }, timeout.Token);
    var sdkDirectory = (string)workstation.GetField("SdkDirectory", Static)!.GetValue(null)!;
    Check(sdkDirectory == Path.Combine(tools, directoryName), "A different SDK was selected.");
    var manifest = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(sdkDirectory, "package.json")))!.AsObject();
    var npmLock = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(sdkDirectory, "package-lock.json")))!.AsObject();
    Check((bool)recipe.GetMethod("Matches", Static)!.Invoke(null, [manifest])!, "SDK manifest differs from the reviewed recipe.");
    Check((bool)recipe.GetMethod("MatchesLock", Static)!.Invoke(null, [npmLock])!, "SDK graph differs from the reviewed recipe.");
    Check(manifest["name"]!.GetValue<string>() == "fluent-starter-toolchain", "SDK manifest was not personalized.");
    Check(File.Exists(Path.Combine(sdkDirectory, "node_modules", "@servicenow", "sdk", "bin", "index.js")), "SDK entry is absent.");
    Check(await File.ReadAllTextAsync(oldEntry) == oldMarker, "Migration changed the previous installation.");
    Console.WriteLine("PASS real SDK boots from the frozen cache and preserves the old installation");

    var timestamp = File.GetLastWriteTimeUtc(Path.Combine(sdkDirectory, "package-lock.json"));
    await Ensure(_ => throw new Exception("Qualified SDK was unnecessarily installed again."), timeout.Token);
    Check(File.GetLastWriteTimeUtc(Path.Combine(sdkDirectory, "package-lock.json")) == timestamp, "Repeated SDK setup rewrote the graph.");
    Check(!Directory.GetDirectories(tools, ".sdk-install-*").Any(), "SDK setup left staging.");
    Console.WriteLine("PASS repeated SDK setup reuses the qualified graph without npm or replacement");
    return 0;
}
finally { Directory.Delete(root, recursive: true); }

static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
