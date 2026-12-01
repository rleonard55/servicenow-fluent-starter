using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

// Opt-in real local stage benchmark. --npm additionally exercises a pinned npm
// install and cache save. Never deploys, publishes a repo, or starts an editor/model.
var npmMode = args.Length == 5 && args[4] == "--npm";
var warmMode = args.Length == 5 && args[4] == "--warm";
if (args.Length != 4 && !npmMode && !warmMode)
{
    Console.Error.WriteLine("Usage: CreationBenchmark <ServiceNowFluent.dll> <cache.zip> <project-parent> <report.json> [--npm|--warm]");
    return 2;
}

var benchmark = new CreationBenchmark(args[0], args[1], args[2], args[3], npmMode, warmMode);
return await benchmark.Run();

internal sealed class CreationBenchmark
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly Assembly assembly;
    private readonly Type workstation;
    private readonly Type cacheType;
    private readonly string sourceArchive;
    private readonly string reportPath;
    private readonly string temporary;
    private readonly string projects;
    private readonly bool npmMode;
    private readonly string projectLocation;
    private readonly bool warmMode;
    private object? worker;
    private readonly List<Measurement> measurements = [];
    private readonly List<object> verification = [];
    private readonly List<object> progress = [];
    private readonly CancellationTokenSource timeout = new(TimeSpan.FromMinutes(20));
    private string? failure;

    internal CreationBenchmark(string assemblyPath, string sourceArchive, string parent, string reportPath, bool npmMode, bool warmMode)
    {
        assembly = Assembly.LoadFrom(Path.GetFullPath(assemblyPath));
        workstation = assembly.GetType("ServiceNowFluent.Workstation", true)!;
        cacheType = assembly.GetType("ServiceNowFluent.ProjectDependencyCache", true)!;
        this.sourceArchive = Path.GetFullPath(sourceArchive);
        this.reportPath = Path.GetFullPath(reportPath);
        this.npmMode = npmMode;
        this.warmMode = warmMode;
        projectLocation = Path.GetFullPath(parent).Contains("OneDrive", StringComparison.OrdinalIgnoreCase) ? "OneDrive" : "local non-OneDrive path";
        var name = "fluent-creation-benchmark-" + Guid.NewGuid().ToString("N");
        temporary = OwnedChild(Path.GetTempPath(), name);
        projects = OwnedChild(parent, name);
        if (string.Equals(temporary, projects, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a project parent other than the temporary directory.");
    }

    internal async Task<int> Run()
    {
        // Override identity for this process and its Git children only. Real user
        // identity never enters a fixture commit or the benchmark report.
        Environment.SetEnvironmentVariable("GIT_CONFIG_COUNT", "2");
        Environment.SetEnvironmentVariable("GIT_CONFIG_KEY_0", "user.name");
        Environment.SetEnvironmentVariable("GIT_CONFIG_VALUE_0", "Starter benchmark");
        Environment.SetEnvironmentVariable("GIT_CONFIG_KEY_1", "user.email");
        Environment.SetEnvironmentVariable("GIT_CONFIG_VALUE_1", "benchmark@example.invalid");
        Environment.SetEnvironmentVariable("NO_TELEMETRY", "1");
        try
        {
            Directory.CreateDirectory(temporary);
            Directory.CreateDirectory(projects);
            // Fail before any tool installation or cache changes if prerequisites
            // are missing. All dependency writes use an isolated archive copy.
            foreach (var property in new[] { "Node", "Npm", "SdkEntry" })
                Check(File.Exists((string)workstation.GetField(property, Static)!.GetValue(null)!), "Installed tool missing: " + property);
            Check(workstation.GetProperty("Git", Static)!.GetValue(null) is string git && File.Exists(git), "Installed Git missing.");
            var tools = Path.Combine(temporary, "tools");
            var archives = Path.Combine(tools, "project-dependencies-v1");
            Directory.CreateDirectory(archives);
            if (!npmMode)
            {
                var recipe = Call(cacheType, "ForRecipe", null, tools)!;
                var archive = (string?)cacheType.GetProperty("ArchivePath", Instance)?.GetValue(recipe)
                    ?? Path.Combine(archives, Path.GetFileName(sourceArchive)); // Published v0.1.28 has no accessor.
                File.Copy(sourceArchive, archive);
            }
            if (warmMode)
            {
                worker = Call(workstation, "CreateScaffoldWorker", null)!;
                await Measure("background", "SDK startup outside Create", () => Invoke("WarmAvailableScaffold", worker, timeout.Token));
                Check((bool)worker.GetType().GetProperty("IsReady", Instance)!.GetValue(worker)!, "SDK warmup did not complete.");
                verification.Add(new { workerWorkingSetBytes = worker.GetType().GetProperty("WorkingSetBytes", Instance)!.GetValue(worker) });
            }
            var ids = new HashSet<string>();
            string? preparedProject = null;
            foreach (var scenario in npmMode ? new[] { "no-project-cache" } : new[] { "cold-cache", "prepared-cache" })
            {
                if (scenario == "prepared-cache")
                {
                    var recipe = Call(cacheType, "ForRecipe", null, tools)!;
                    await Measure(scenario, "background dependency preparation (outside Create)", async () =>
                        Check((bool)(await Await(Call(cacheType, "Prepare", recipe, timeout.Token, (Action<int>)(percent => Progress(scenario, "prepare", percent)))))!, "Preparation failed."));
                }
                var total = Stopwatch.StartNew();
                var package = scenario == "cold-cache" ? "benchmark-cold" : "benchmark-prepared";
                var project = Path.Combine(projects, package);
                if (scenario == "prepared-cache" || npmMode) preparedProject = project;
                Action<string> status = _ => { };
                await Measure(scenario, "tool availability", () => Invoke("EnsureTools", status, true, false, timeout.Token));
                await Measure(scenario, "SDK availability", () => Invoke("EnsureSdk", status, timeout.Token));
                await Measure(scenario, "project directory", () => { Call(workstation, "CreateProjectDirectory", null, projects, project); return Task.CompletedTask; });
                await Measure(scenario, "SDK scaffold and dependency pinning", () => worker is null
                    ? Invoke("ScaffoldProject", project, "Creation benchmark", package, "x_fluent_bench", "benchmark-local", timeout.Token)
                    : Invoke("ScaffoldProjectUsingWorker", project, "Creation benchmark", package, "x_fluent_bench", "benchmark-local", worker, timeout.Token));
                await Measure(scenario, "app instructions and design brief", async () =>
                {
                    await using var source = assembly.GetManifestResourceStream("App-AGENTS.md")!;
                    await using var target = File.Create(Path.Combine(project, "AGENTS.md"));
                    await source.CopyToAsync(target, timeout.Token);
                    var briefType = assembly.GetType("ServiceNowFluent.DesignBrief", true)!;
                    var brief = Activator.CreateInstance(briefType, Instance, null, ["Local creation timing fixture.", Array.Empty<string>()], null)!;
                    await Await(Call(briefType, "Save", brief, project, timeout.Token));
                });
                object? cache = null;
                await Measure(scenario, "dependency cache eligibility", () =>
                {
                    cache = Call(cacheType, "ForProject", null, project, tools, true);
                    Check(cache is not null && (bool)cacheType.GetProperty("IsAvailable", Instance)!.GetValue(cache)! == !npmMode,
                        "Unexpected dependency cache state.");
                    return Task.CompletedTask;
                });
                if (npmMode)
                {
                    var recipeType = assembly.GetType("ServiceNowFluent.DependencyRecipe", true)!;
                    await Measure(scenario, "write frozen dependency lock", async () =>
                        Check((bool)(await Await(Call(recipeType, "WriteLock", null, project, timeout.Token)))!, "Recipe did not match."));
                    await Measure(scenario, "npm ci (existing npm cache, normal production flags)", () =>
                        Invoke("InstallWithNpm", project, timeout.Token, true));
                    await Measure(scenario, "save project dependency archive", () =>
                    {
                        Call(cacheType, "Save", cache, timeout.Token);
                        return Task.CompletedTask;
                    });
                }
                else
                    await Measure(scenario, "dependency restore", async () =>
                        Check((bool)(await Await(Call(cacheType, "TryRestore", cache, timeout.Token,
                            (Action<int>)(percent => Progress(scenario, "restore", percent)))))!, "Dependency restore failed."));
                await Measure(scenario, "deployment guard and scripts", () => Invoke("AddDeploymentCheck", project, "benchmark-local", timeout.Token));
                await Measure(scenario, "Git initialize and identity lookup", async () =>
                {
                    await Git(project, "init", "--initial-branch=main");
                    await Git(project, "config", "--get", "user.name");
                    await Git(project, "config", "--get", "user.email");
                });
                await Measure(scenario, "Git add", () => Git(project, "add", "--all"));
                await Measure(scenario, "Git commit", () => Git(project, "commit", "-m", "Scaffold ServiceNow Fluent app"));
                await Measure(scenario, "editor handoff files", () =>
                {
                    var destinationType = assembly.GetType("ServiceNowFluent.ProjectDestination", true)!;
                    var destination = Enum.Parse(destinationType, "VsCode");
                    var handoffType = assembly.GetType("ServiceNowFluent.EditorHandoff", true)!;
                    var handoff = Activator.CreateInstance(handoffType, Instance, null,
                        [destination, Path.Combine(project, ".git", "benchmark-editor-result")], null)!;
                    Call(workstation, "OpenProject", null, project, package, destination, handoff, status, Path.Combine(project, "DESIGN-BRIEF.md"), false);
                    return Task.CompletedTask;
                });
                measurements.Add(new(scenario, "TOTAL local creation (excludes preparation and verification)", total.Elapsed.TotalSeconds));

                var config = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(project, "now.config.json")))!;
                var appId = config["scopeId"]!.GetValue<string>();
                Check(appId.Length == 32 && ids.Add(appId), "App IDs were not independent.");
                var manifest = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(project, "package.json")))!;
                Check(manifest["scripts"]!["deploy:dev"]!.GetValue<string>().Contains("verify-deploy.mjs"), "Deployment guard missing.");
                var npmLock = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(project, "package-lock.json")))!;
                Check(npmLock["name"]!.GetValue<string>() == package, "Lockfile was not personalized.");
                Check(!Directory.Exists(Path.Combine(project, "dist")), "An unexpected app build ran.");
                Check(File.Exists(Path.Combine(project, "node_modules", ".bin", "now-sdk.cmd")), "Dependencies missing.");
                Check(File.Exists(Path.Combine(project, ".git", "benchmark-editor-result.preview")), "Editor handoff missing.");
                verification.Add(new { scenario, distinctIdentity = true, personalizedLock = true, deploymentGuard = true, noInitialBuild = true, editorHandoff = true });
                WriteReport();
            }
            await Measure("microbenchmark", "SHA-256 of dependency archive", async () =>
            {
                await using var source = File.OpenRead(sourceArchive);
                await SHA256.HashDataAsync(source, timeout.Token);
            });
            var recipeCache = Call(cacheType, "ForRecipe", null, tools)!;
            await Measure("microbenchmark", "ZIP index and frozen lock validation", () =>
            {
                Check((bool)Call(cacheType, "HasRequiredEntries", recipeCache)!, "Archive invalid.");
                return Task.CompletedTask;
            });
            await Measure("microbenchmark", "prepared schema and launcher validation", () =>
            {
                Check((bool)Call(cacheType, "ValidPreparedContents", recipeCache, preparedProject)!, "Restored contents invalid.");
                return Task.CompletedTask;
            });
            var modules = Path.Combine(preparedProject!, "node_modules");
            var movedModules = Path.Combine(temporary, "moved-modules");
            await Measure("microbenchmark", "move dependency tree out of project parent", () =>
            {
                Directory.Move(modules, movedModules);
                return Task.CompletedTask;
            });
            await Measure("microbenchmark", "move dependency tree into project parent", () =>
            {
                Directory.Move(movedModules, modules);
                return Task.CompletedTask;
            });
            await Measure("microbenchmark", "Node startup and SDK API import only", async () =>
            {
                var node = (string)workstation.GetField("Node", Static)!.GetValue(null)!;
                var sdk = (string)workstation.GetField("SdkEntry", Static)!.GetValue(null)!;
                var toolPath = (string)workstation.GetProperty("ToolPath", Static)!.GetValue(null)!;
                var processType = assembly.GetType("ServiceNowFluent.ToolProcess", true)!;
                var result = await Await(Call(processType, "Run", null, node,
                    new[] { "--eval", "require('node:module').createRequire(process.argv[1])('@servicenow/sdk-api');", sdk },
                    temporary, toolPath, false, timeout.Token, null, null));
                Call(result!.GetType(), "RequireSuccess", result, "SDK import probe");
            });
            return 0;
        }
        catch (Exception error)
        {
            while (error is TargetInvocationException && error.InnerException is not null) error = error.InnerException;
            failure = error.GetType().Name; // Reports contain no user paths, tool stdout, or identities.
            Console.Error.WriteLine("Benchmark failed: " + failure);
            return 1;
        }
        finally
        {
            if (worker is IAsyncDisposable helper) await helper.DisposeAsync();
            var cleanup = Stopwatch.StartNew();
            // Only delete the exact unique children constructed and checked by OwnedChild.
            foreach (var directory in new[] { projects, temporary })
            {
                if (!Directory.Exists(directory)) continue;
                try { Directory.Delete(directory, recursive: true); }
                catch (UnauthorizedAccessException)
                {
                    // Git object files are read-only on Windows. Only touch files
                    // in this benchmark's checked, uniquely owned fixture roots.
                    foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                    {
                        var attributes = File.GetAttributes(file);
                        if (attributes.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                    }
                    Directory.Delete(directory, recursive: true);
                }
            }
            measurements.Add(new("fixture", "cleanup (outside Create)", cleanup.Elapsed.TotalSeconds));
            WriteReport();
            timeout.Dispose();
        }
    }

    private Task Invoke(string name, params object?[] arguments) => Await(Call(workstation, name, null, arguments));
    private Task Git(string project, params string[] arguments) => Invoke("RunGit", arguments, project);
    private static object? Call(Type type, string name, object? instance, params object?[] arguments) =>
        type.GetMethod(name, instance is null ? Static : Instance)!.Invoke(instance, arguments);
    private static async Task<object?> Await(object? operation)
    {
        var task = (Task)operation!;
        await task;
        return task.GetType().GetProperty("Result")?.GetValue(task);
    }
    private async Task Measure(string scenario, string stage, Func<Task> operation)
    {
        var watch = Stopwatch.StartNew();
        await operation();
        measurements.Add(new(scenario, stage, watch.Elapsed.TotalSeconds));
        Console.WriteLine($"{scenario}: {stage}: {watch.Elapsed.TotalSeconds:F3}s");
        WriteReport();
    }
    private void Progress(string scenario, string stage, int percent)
    {
        lock (progress) progress.Add(new { scenario, stage, percent, atUtc = DateTimeOffset.UtcNow });
        Console.WriteLine($"{scenario}: {stage}: {percent}%");
    }
    private void WriteReport() => File.WriteAllText(reportPath, JsonSerializer.Serialize(new
    {
        version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
        measuredAtUtc = DateTimeOffset.UtcNow,
        mode = "Built starter stage functions, cached tools, local Git; isolated project cache; "
            + (npmMode ? "pinned npm install with existing npm cache; " : "no npm install; ") + "no visible editor or external application writes",
        sdkWarmedBeforeCreate = warmMode,
        projectLocation,
        unmeasured = new[] { "first-time tool download and installation", "ServiceNow sign-in and connection setup", "empty npm download cache", "GitHub authentication/publication", "visible editor startup", "AI planning", "import/conversion" },
        measurements, verification, progress, failure
    }, new JsonSerializerOptions { WriteIndented = true }));
    private static string OwnedChild(string parent, string name)
    {
        var root = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var child = Path.GetFullPath(Path.Combine(root, name));
        Check(child.StartsWith(root, StringComparison.OrdinalIgnoreCase) && name.StartsWith("fluent-creation-benchmark-"), "Benchmark path escaped its parent.");
        return child;
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private sealed record Measurement(string Scenario, string Stage, double Seconds);
}
