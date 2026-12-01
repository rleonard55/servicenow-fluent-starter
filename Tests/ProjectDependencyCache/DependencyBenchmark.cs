using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json.Nodes;
using ServiceNowFluent;

internal static class DependencyBenchmark
{
    internal static async Task<int> Run(string sourceArchive, string node, string sdk, string parent)
    {
        var id = Guid.NewGuid().ToString("N");
        var temporaryParent = Path.GetFullPath(Path.GetTempPath());
        var temporary = OwnedPath(temporaryParent, "fluent-dependency-benchmark-" + id);
        var projectsParent = Path.GetFullPath(parent);
        var projects = OwnedPath(projectsParent, "fluent-dependency-benchmark-" + id);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        var token = timeout.Token;
        try
        {
            Directory.CreateDirectory(temporary);
            Directory.CreateDirectory(projects);
            var tools = Path.Combine(temporary, "tools");
            var archives = Path.Combine(tools, "project-dependencies-v1");
            Directory.CreateDirectory(archives);
            // Release asset names differ from the cache's canonical local filename.
            var archiveCopy = ProjectDependencyCache.ForRecipe(tools).ArchivePath;
            File.Copy(sourceArchive, archiveCopy);
            var npm = Path.Combine(Path.GetDirectoryName(node)!, "node_modules", "npm", "bin", "npm-cli.js");
            await RunNode(node, ["--version"], temporary, token);
            await RunNode(node, [npm, "--version"], temporary, token);
            await RunNode(node, [sdk, "--version"], temporary, token);
            var cold = Path.Combine(projects, "cold");
            var warm = Path.Combine(projects, "warm");
            await Scaffold(cold, "cold", node, sdk, token);
            await Scaffold(warm, "warm", node, sdk, token);
            var coldId = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(cold, "now.config.json"), token))!["scopeId"]!.GetValue<string>();
            var warmId = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(warm, "now.config.json"), token))!["scopeId"]!.GetValue<string>();
            Check(coldId.Length == 32 && warmId.Length == 32 && coldId != warmId, "SDK did not generate independent app identities.");
            var coldCache = ProjectDependencyCache.ForProject(cold, tools)!;
            var warmCache = ProjectDependencyCache.ForProject(warm, tools)!;
            Check(coldCache.UsesFrozenRecipe && warmCache.UsesFrozenRecipe && coldCache.IsAvailable,
                "The actual SDK scaffold or source archive does not match the frozen recipe.");
            var watch = Stopwatch.StartNew();
            Check(await coldCache.TryRestore(token), "Cold restore failed.");
            Console.WriteLine($"Cold restore: {watch.Elapsed.TotalSeconds:F2}s");
            watch.Restart();
            Check(await warmCache.Prepare(token), "Preparation failed.");
            Console.WriteLine($"Preparation outside Create: {watch.Elapsed.TotalSeconds:F2}s");
            watch.Restart();
            Check(await warmCache.TryRestore(token, _ => throw new Exception("Prepared restore unexpectedly extracted files.")), "Prepared restore failed.");
            Console.WriteLine($"Prepared restore during Create: {watch.Elapsed.TotalSeconds:F2}s");
            VerifyContents(archiveCopy, [cold, warm]);
            Console.WriteLine("Both restores verified byte for byte; app identities are distinct.");
            watch.Restart();
            await RunNode(node, [npm, "run", "build"], warm, token);
            Console.WriteLine($"Actual SDK build after prepared restore: {watch.Elapsed.TotalSeconds:F2}s");

            var frozen = Path.Combine(temporary, "frozen-install");
            Directory.CreateDirectory(frozen);
            var manifest = DependencyRecipe.Manifest;
            manifest["name"] = "frozen-install-test";
            await File.WriteAllTextAsync(Path.Combine(frozen, "package.json"), manifest.ToJsonString(), token);
            Check(await DependencyRecipe.WriteLock(frozen, token), "Could not write bundled lock.");
            var before = await File.ReadAllBytesAsync(Path.Combine(frozen, "package-lock.json"), token);
            await RunNode(node, [npm, "ci", "--offline", "--no-fund", "--include=dev"], frozen, token);
            var after = await File.ReadAllBytesAsync(Path.Combine(frozen, "package-lock.json"), token);
            Check(before.SequenceEqual(after), "npm ci changed the frozen lock.");
            Check(File.Exists(Path.Combine(frozen, "node_modules", ".bin", "now-sdk.cmd")), "Frozen npm install did not install SDK.");
            Console.WriteLine("Offline npm ci succeeded with the bundled lock unchanged.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally
        {
            // Both roots are unique children verified by OwnedPath; never delete the supplied parent or original cache.
            if (Directory.Exists(projects)) Directory.Delete(projects, recursive: true);
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    private static async Task Scaffold(string project, string suffix, string node, string sdk, CancellationToken token)
    {
        Directory.CreateDirectory(project);
        using var source = typeof(DependencyBenchmark).Assembly.GetManifestResourceStream("scaffold-project.cjs")!;
        using var reader = new StreamReader(source);
        var script = await reader.ReadToEndAsync(token);
        var watch = Stopwatch.StartNew();
        await RunNode(node, ["--eval", script, sdk, "Dependency benchmark " + suffix, "benchmark-" + suffix,
            "x_fluent_" + suffix, DependencyRecipe.SdkVersion], project, token);
        Console.WriteLine($"Local SDK scaffold {suffix}: {watch.Elapsed.TotalSeconds:F2}s");
        var path = Path.Combine(project, "package.json");
        var manifest = JsonNode.Parse(await File.ReadAllTextAsync(path, token))!.AsObject();
        manifest["devDependencies"] = new JsonObject(manifest["devDependencies"]!.AsObject().OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => KeyValuePair.Create(pair.Key, pair.Value?.DeepClone())));
        manifest["engines"] = new JsonObject { ["node"] = DependencyRecipe.NodeVersion };
        DependencyRecipe.ApplyReviewedOverrides(manifest);
        await File.WriteAllTextAsync(path, manifest.ToJsonString(), token);
    }

    private static async Task RunNode(string node, string[] arguments, string directory, CancellationToken token)
    {
        var start = new ProcessStartInfo(node) { WorkingDirectory = directory, UseShellExecute = false,
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.Environment["PATH"] = Path.GetDirectoryName(node) + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        start.Environment["NO_TELEMETRY"] = "1";
        using var child = Process.Start(start)!;
        var output = child.StandardOutput.ReadToEndAsync(token);
        var error = child.StandardError.ReadToEndAsync(token);
        try { await child.WaitForExitAsync(token); }
        catch { if (!child.HasExited) child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); throw; }
        var stdout = await output;
        var stderr = await error;
        Console.WriteLine(stdout.Trim());
        if (child.ExitCode != 0) throw new Exception($"Node command failed ({child.ExitCode}): {stderr}");
    }

    private static void VerifyContents(string archive, string[] projects)
    {
        using var zip = ZipFile.OpenRead(archive);
        var expected = new byte[65536];
        var actual = new byte[65536];
        var files = 0;
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.StartsWith("node_modules/", StringComparison.Ordinal) || entry.Name.Length == 0) continue;
            foreach (var project in projects)
            {
                using var original = entry.Open();
                using var restored = File.OpenRead(Path.Combine(project, entry.FullName));
                Check(restored.Length == entry.Length, "Restored file length differs.");
                int size;
                while ((size = original.Read(expected)) > 0)
                {
                    restored.ReadExactly(actual.AsSpan(0, size));
                    Check(expected.AsSpan(0, size).SequenceEqual(actual.AsSpan(0, size)), "Restored file bytes differ.");
                }
            }
            files++;
        }
        Console.WriteLine($"Verified {files} dependency files in each project.");
    }

    private static string OwnedPath(string parent, string name)
    {
        var root = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var child = Path.GetFullPath(Path.Combine(parent, name));
        Check(child.StartsWith(root, StringComparison.OrdinalIgnoreCase), "Benchmark path escaped its parent.");
        return child;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
