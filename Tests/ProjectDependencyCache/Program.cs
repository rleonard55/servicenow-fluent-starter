using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using ServiceNowFluent;

if (args is ["--benchmark", var sourceArchive, var node, var sdk, var parent])
    return await DependencyBenchmark.Run(sourceArchive, node, sdk, parent);

// Exercise the production cache with synthetic files only. No npm, SDK, or user cache access.
var cases = new (string Name, Func<Task> Run)[]
{
    ("restore integrity, lock names, and progress", RestoreIntegrity),
    ("cancellation removes staging", CancellationCleanup),
    ("unsafe archive paths", UnsafePaths),
    ("corrupt archive", CorruptArchive),
    ("missing SDK launcher", MissingSdk),
    ("invalid lockfiles", InvalidLocks),
    ("cache identity and eligibility", CacheIdentity),
    ("save and restore round trip", SaveRoundTrip),
    ("canonical manifest identity", CanonicalIdentity),
    ("frozen recipe lockfile", FrozenRecipe),
    ("reviewed patches apply only to the unchanged base scaffold", ReviewedOverrides),
    ("prepared restore skips extraction", PreparedRestore),
    ("prepared cancellation removes staging", PreparedCancellation),
    ("concurrent consumers get independent dependencies", ConcurrentConsumers),
    ("invalid prepared folder is rebuilt", InvalidPrepared),
    ("cancelled lock wait starts no extraction", CancelledLockWait),
    ("foreground waits for background preparation", ForegroundWaits),
    ("changed archive invalidates prepared dependencies", ChangedArchive),
    ("publication conflict leaves project untouched", PublicationConflict),
    ("frozen recipe rejects an unrelated archive", RejectUnrelatedArchive)
}.Concat(DependencyArtifactTests.Cases).ToArray();
var failures = 0;
foreach (var (name, run) in cases)
{
    try { await run(); Console.WriteLine($"PASS {name}"); }
    catch (Exception error) { failures++; Console.WriteLine($"FAIL {name}: {error}"); }
}
Console.WriteLine($"{cases.Length - failures}/{cases.Length} passed");
return failures == 0 ? 0 : 1;

static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

static async Task RestoreIntegrity()
{
    // The lockfile and launcher give two entries; exercise below, at, and above the worker limit.
    foreach (var count in new[] { 0, 1, 2, 5, 6, 7, 239 })
    {
        using var fixture = new Fixture();
        fixture.AddModuleFiles(count);
        var expected = fixture.ModuleContents();
        fixture.SaveAndClear();
        var percentages = new List<int>();
        var cacheParent = Path.GetDirectoryName(fixture.ArchivePath)!;
        Require(string.Equals(Path.GetPathRoot(fixture.Project), Path.GetPathRoot(cacheParent), StringComparison.OrdinalIgnoreCase),
            "The fixture must place project and cache on the same volume.");
        Require(await fixture.Cache.TryRestore(CancellationToken.None, percent =>
        {
            percentages.Add(percent);
            Require(Directory.EnumerateDirectories(cacheParent, ".fluent-dependencies-*").Count() == 1,
                "Same-volume restore did not stage beside the cache archive.");
            fixture.AssertUninstalled();
        }), "Restore failed.");
        fixture.AssertModuleContents(expected);
        var npmLock = JsonNode.Parse(File.ReadAllText(Path.Combine(fixture.Project, "package-lock.json")))!;
        Require(npmLock["name"]!.GetValue<string>() == "destination-app", "Top-level lock name was not changed.");
        Require(npmLock["packages"]![""]!["name"]!.GetValue<string>() == "destination-app", "Root package name was not changed.");
        Require(npmLock["packages"]!["node_modules/example"]!["version"]!.GetValue<string>() == "1.2.3", "Dependency lock metadata changed.");
        Require(percentages.Count > 0 && percentages[^1] == 100, "Extraction did not report completion.");
        Require(percentages.All(value => value is > 0 and <= 100), "Progress was out of range.");
        Require(percentages.Zip(percentages.Skip(1)).All(pair => pair.First < pair.Second), "Progress did not increase monotonically.");
        fixture.AssertNoStaging();
    }
}

static async Task CancellationCleanup()
{
    using var fixture = new Fixture();
    fixture.AddModuleFiles(400);
    fixture.SaveAndClear();
    using var cancellation = new CancellationTokenSource();
    var sawProgress = false;
    try
    {
        await fixture.Cache.TryRestore(cancellation.Token, _ => { sawProgress = true; cancellation.Cancel(); });
        throw new Exception("Restore swallowed cancellation.");
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    Require(sawProgress, "Cancellation was not exercised during extraction.");
    fixture.AssertUninstalled();
    fixture.AssertNoStaging();
}

static async Task UnsafePaths()
{
    foreach (var shape in new[] { "parent", "nested-parent", "absolute" })
    {
        using var fixture = new Fixture();
        fixture.SaveAndClear();
        // Even an incorrectly accepted absolute entry stays inside this disposable fixture.
        var entry = shape switch
        {
            "parent" => "../escaped.txt",
            "nested-parent" => "node_modules/../../escaped.txt",
            _ => Path.Combine(fixture.Root, "escaped.txt").Replace(Path.DirectorySeparatorChar, '/')
        };
        fixture.ReplaceEntry(entry, "untrusted");
        Require(!await fixture.Cache.TryRestore(CancellationToken.None), $"Accepted unsafe entry {entry}.");
        fixture.AssertUninstalled();
        fixture.AssertNoStaging();
        Require(!Directory.EnumerateFiles(fixture.Root, "escaped.txt", SearchOption.AllDirectories).Any(), "Archive escaped its staging directory.");
    }
}

static async Task CorruptArchive()
{
    using var fixture = new Fixture();
    fixture.SaveAndClear();
    File.WriteAllText(fixture.ArchivePath, "not a zip archive");
    Require(!fixture.Cache.HasRequiredEntries(), "Corrupt cache was considered usable.");
    Require(!await fixture.Cache.TryRestore(CancellationToken.None), "Corrupt cache restored.");
    fixture.AssertUninstalled();
    fixture.AssertNoStaging();
}

static async Task MissingSdk()
{
    using var fixture = new Fixture();
    fixture.SaveAndClear();
    using (var archive = ZipFile.Open(fixture.ArchivePath, ZipArchiveMode.Update))
        archive.GetEntry("node_modules/.bin/now-sdk.cmd")!.Delete();
    Require(!fixture.Cache.HasRequiredEntries(), "Cache without SDK was considered usable.");
    Require(!await fixture.Cache.TryRestore(CancellationToken.None), "Restored without SDK launcher.");
    fixture.AssertUninstalled();
    fixture.AssertNoStaging();
}

static async Task InvalidLocks()
{
    foreach (var value in new[] { "{", "[]", "{}", "{\"packages\":{}}", "{\"packages\":{\"\":[]}}" })
    {
        using var fixture = new Fixture();
        fixture.SaveAndClear();
        fixture.ReplaceEntry("package-lock.json", value);
        Require(!await fixture.Cache.TryRestore(CancellationToken.None), "Accepted an invalid lockfile.");
        fixture.AssertUninstalled();
        fixture.AssertNoStaging();
    }
    using var missing = new Fixture();
    missing.SaveAndClear();
    using (var archive = ZipFile.Open(missing.ArchivePath, ZipArchiveMode.Update))
        archive.GetEntry("package-lock.json")!.Delete();
    Require(!missing.Cache.HasRequiredEntries(), "Cache without lockfile was considered usable.");
    Require(!await missing.Cache.TryRestore(CancellationToken.None), "Restored without lockfile.");
    missing.AssertUninstalled();
    missing.AssertNoStaging();
}

static Task CacheIdentity()
{
    using var fixture = new Fixture();
    fixture.SaveAndClear();
    var path = Path.Combine(fixture.Project, "package.json");
    var baseline = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    ProjectDependencyCache? Candidate(Action<JsonObject> change)
    {
        var manifest = baseline.DeepClone().AsObject();
        change(manifest);
        File.WriteAllText(path, manifest.ToJsonString());
        return ProjectDependencyCache.ForProject(fixture.Project, fixture.Tools);
    }
    Require(Candidate(manifest =>
    {
        manifest["name"] = "another-app";
        manifest["scripts"]!["deploy:dev"] = "npm run build && now-sdk install --auth another-alias";
    }) is { IsAvailable: true }, "Project name or deployment alias changed cache identity.");
    Require(Candidate(manifest => manifest["engines"]!["node"] = "25.0.0") is { IsAvailable: false }, "Node change reused cache.");
    Require(Candidate(manifest => manifest["devDependencies"]!["@servicenow/sdk"] = "4.14.4") is { IsAvailable: false }, "SDK change reused cache.");
    Require(Candidate(manifest => manifest["devDependencies"]!["example"] = "2.0.0") is { IsAvailable: false }, "Dependency change reused cache.");
    foreach (var script in new[] { "preinstall", "install", "postinstall", "prepublish", "preprepare", "prepare", "postprepare", "dependencies" })
        Require(Candidate(manifest => manifest["scripts"]![script] = "echo fixture") is null, $"Lifecycle script {script} allowed cache reuse.");
    File.WriteAllText(path, baseline.ToJsonString());
    File.WriteAllText(Path.Combine(fixture.Project, "package-lock.json"), "{}");
    Require(ProjectDependencyCache.ForProject(fixture.Project, fixture.Tools) is null, "Existing lockfile allowed cache reuse.");
    File.Delete(Path.Combine(fixture.Project, "package-lock.json"));
    Directory.CreateDirectory(Path.Combine(fixture.Project, "node_modules"));
    Require(ProjectDependencyCache.ForProject(fixture.Project, fixture.Tools) is null, "Existing node_modules allowed cache reuse.");
    return Task.CompletedTask;
}

static async Task SaveRoundTrip()
{
    using var fixture = new Fixture();
    fixture.AddModuleFiles(21);
    var expected = fixture.ModuleContents();
    fixture.SaveAndClear();
    Require(fixture.Cache.HasRequiredEntries(), "Saved archive lacks required entries.");
    var original = File.ReadAllBytes(fixture.ArchivePath);
    Require(await fixture.Cache.TryRestore(CancellationToken.None), "Saved archive did not restore.");
    fixture.AssertModuleContents(expected);
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    try { fixture.Cache.Save(cancelled.Token); throw new Exception("Save swallowed cancellation."); }
    catch (OperationCanceledException) when (cancelled.IsCancellationRequested) { }
    Require(File.ReadAllBytes(fixture.ArchivePath).SequenceEqual(original), "Cancelled save replaced a valid archive.");
    Require(!Directory.EnumerateFiles(Path.GetDirectoryName(fixture.ArchivePath)!, "*.tmp").Any(), "Save left a temporary archive.");
}

static Task CanonicalIdentity()
{
    using var fixture = new Fixture();
    fixture.SaveAndClear();
    var path = Path.Combine(fixture.Project, "package.json");
    var original = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    var reordered = new JsonObject(original.Reverse().Select(pair => KeyValuePair.Create(pair.Key, pair.Value?.DeepClone())));
    reordered["devDependencies"] = new JsonObject(original["devDependencies"]!.AsObject().Reverse()
        .Select(pair => KeyValuePair.Create(pair.Key, pair.Value?.DeepClone())));
    File.WriteAllText(path, reordered.ToJsonString());
    Require(ProjectDependencyCache.ForProject(fixture.Project, fixture.Tools) is { IsAvailable: true },
        "JSON property ordering changed cache identity.");
    return Task.CompletedTask;
}

static Task ReviewedOverrides()
{
    var scaffold = DependencyRecipe.Manifest;
    scaffold.Remove("overrides");
    scaffold["name"] = "fresh-app";
    scaffold["scripts"]!["deploy:dev"] = "npm run build && now-sdk install --auth fixture";
    DependencyRecipe.ApplyReviewedOverrides(scaffold);
    Require(DependencyRecipe.Matches(scaffold), "Fresh scaffold missed the reviewed graph.");
    Require(scaffold["devDependencies"]!["@servicenow/sdk"]!.GetValue<string>() == "4.14.3", "SDK version changed.");
    foreach (var customize in new Action<JsonObject>[] {
        value => value["devDependencies"]!["example"] = "1.0.0",
        value => value["overrides"] = new JsonObject { ["joi"] = "user-choice" }
    })
    {
        var custom = DependencyRecipe.Manifest;
        custom.Remove("overrides");
        customize(custom);
        var before = custom.ToJsonString();
        DependencyRecipe.ApplyReviewedOverrides(custom);
        Require(custom.ToJsonString() == before, "Custom manifest was rewritten.");
    }
    return Task.CompletedTask;
}

static async Task FrozenRecipe()
{
    using var fixture = new Fixture();
    fixture.SaveAndClear();
    var manifest = DependencyRecipe.Manifest;
    manifest["name"] = "fresh-project";
    manifest["scripts"]!["deploy:dev"] = "now-sdk install --auth fixture";
    var path = Path.Combine(fixture.Project, "package.json");
    File.WriteAllText(path, manifest.ToJsonString());
    Require(await DependencyRecipe.WriteLock(fixture.Project, CancellationToken.None), "Bundled recipe was not selected.");
    var lockPath = Path.Combine(fixture.Project, "package-lock.json");
    var npmLock = JsonNode.Parse(File.ReadAllText(lockPath))!.AsObject();
    Require(DependencyRecipe.MatchesLock(npmLock), "Written lock differs from the frozen recipe.");
    Require(npmLock["name"]!.GetValue<string>() == "fresh-project" && npmLock["packages"]![""]!["name"]!.GetValue<string>() == "fresh-project",
        "Recipe retained a different project's package name.");
    npmLock["packages"]!["node_modules/@servicenow/sdk"]!["version"] = "0.0.0";
    Require(!DependencyRecipe.MatchesLock(npmLock), "Modified dependency graph matched frozen recipe.");
    File.WriteAllText(lockPath, "user-owned lock");
    Require(!await DependencyRecipe.WriteLock(fixture.Project, CancellationToken.None), "Overwrote an existing lockfile.");
    Require(File.ReadAllText(lockPath) == "user-owned lock", "Existing lockfile was changed.");
    File.Delete(lockPath);
    manifest["devDependencies"]!["example"] = "2.0.0";
    File.WriteAllText(path, manifest.ToJsonString());
    Require(!await DependencyRecipe.WriteLock(fixture.Project, CancellationToken.None), "Applied base lock to a custom manifest.");
    Require(!File.Exists(lockPath), "Custom project received a base lockfile.");
}

static async Task PreparedRestore()
{
    using var fixture = new Fixture();
    fixture.AddModuleFiles(91);
    var expected = fixture.ModuleContents();
    fixture.SaveAndClear();
    Require(await fixture.Cache.Prepare(CancellationToken.None), "Preparation failed.");
    Require(Directory.Exists(fixture.ArchivePath + ".ready"), "Prepared folder was not published.");
    fixture.AssertUninstalled();
    Require(await fixture.Cache.TryRestore(CancellationToken.None, _ => throw new Exception("Prepared restore extracted the archive again.")),
        "Prepared restore failed.");
    fixture.AssertModuleContents(expected);
    Require(!Directory.Exists(fixture.ArchivePath + ".ready"), "Prepared folder was shared rather than consumed.");
    fixture.AssertNoStaging();
}

static async Task PreparedCancellation()
{
    using var fixture = new Fixture();
    fixture.AddModuleFiles(83);
    fixture.SaveAndClear();
    using var cancellation = new CancellationTokenSource();
    try
    {
        await fixture.Cache.Prepare(cancellation.Token, _ => cancellation.Cancel());
        throw new Exception("Preparation swallowed cancellation.");
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    Require(!Directory.Exists(fixture.ArchivePath + ".ready"), "Cancelled preparation published a ready folder.");
    fixture.AssertUninstalled();
    fixture.AssertNoStaging();
}

static async Task ConcurrentConsumers()
{
    using var fixture = new Fixture();
    fixture.AddModuleFiles(41);
    var expected = fixture.ModuleContents();
    fixture.SaveAndClear();
    Require(await fixture.Cache.Prepare(CancellationToken.None), "Preparation failed.");
    var second = Path.Combine(fixture.Root, "second-project");
    Directory.CreateDirectory(second);
    File.Copy(Path.Combine(fixture.Project, "package.json"), Path.Combine(second, "package.json"));
    var other = ProjectDependencyCache.ForProject(second, fixture.Tools)!;
    var results = await Task.WhenAll(fixture.Cache.TryRestore(CancellationToken.None), other.TryRestore(CancellationToken.None));
    Require(results.All(value => value), "Concurrent consumers did not both restore.");
    fixture.AssertModuleContents(expected);
    foreach (var pair in expected)
        Require(File.ReadAllBytes(Path.Combine(second, pair.Key)).SequenceEqual(pair.Value), "Second consumer received incomplete dependencies.");
    var firstFile = Path.Combine(fixture.Project, "node_modules", ".bin", "now-sdk.cmd");
    File.WriteAllText(firstFile, "changed in first project");
    Require(File.ReadAllBytes(Path.Combine(second, "node_modules", ".bin", "now-sdk.cmd")).SequenceEqual(expected[Path.Combine("node_modules", ".bin", "now-sdk.cmd")]),
        "Projects share writable dependency files.");
    fixture.AssertNoStaging();
}

static async Task InvalidPrepared()
{
    foreach (var malformedLock in new[] { false, true })
    {
        using var fixture = new Fixture();
        fixture.SaveAndClear();
        Require(await fixture.Cache.Prepare(CancellationToken.None), "Preparation failed.");
        if (malformedLock) File.WriteAllText(Path.Combine(fixture.ArchivePath + ".ready", "package-lock.json"), "{");
        else File.Delete(Path.Combine(fixture.ArchivePath + ".ready", "node_modules", ".bin", "now-sdk.cmd"));
        var extracted = false;
        Require(await fixture.Cache.TryRestore(CancellationToken.None, _ => extracted = true), "Invalid prepared folder did not fall back safely.");
        Require(extracted, "An invalid prepared folder was accepted.");
        fixture.AssertNoStaging();
    }
}

static async Task CancelledLockWait()
{
    using var fixture = new Fixture();
    fixture.SaveAndClear();
    using var locked = new FileStream(fixture.ArchivePath + ".prepare.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    using var cancellation = new CancellationTokenSource();
    var preparation = fixture.Cache.Prepare(cancellation.Token, _ => throw new Exception("A locked cache started extracting."));
    Require(!preparation.IsCompleted, "The preparation lock was not respected.");
    cancellation.Cancel();
    try { await preparation; throw new Exception("Cancellation was ignored while waiting for the lock."); }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    fixture.AssertUninstalled();
    fixture.AssertNoStaging();
}

static async Task ForegroundWaits()
{
    using var fixture = new Fixture();
    fixture.AddModuleFiles(73);
    fixture.SaveAndClear();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var release = new ManualResetEventSlim();
    var preparing = Task.Run(() => fixture.Cache.Prepare(timeout.Token, _ => { entered.TrySetResult(); release.Wait(timeout.Token); }));
    await entered.Task.WaitAsync(timeout.Token);
    var restore = fixture.Cache.TryRestore(timeout.Token, _ => throw new Exception("Foreground duplicated background extraction."));
    Require(!restore.IsCompleted, "Foreground ignored active preparation.");
    release.Set();
    Require(await preparing && await restore, "Preparation and restore did not complete.");
    fixture.AssertNoStaging();
}

static async Task ChangedArchive()
{
    using var fixture = new Fixture();
    fixture.SaveAndClear();
    Require(await fixture.Cache.Prepare(CancellationToken.None), "Preparation failed.");
    fixture.ReplaceEntry("node_modules/.bin/now-sdk.cmd", "updated archive command");
    var extracted = false;
    Require(await fixture.Cache.TryRestore(CancellationToken.None, _ => extracted = true), "Changed archive did not restore.");
    Require(extracted, "Stale prepared dependencies were reused.");
    Require(File.ReadAllText(Path.Combine(fixture.Project, "node_modules", ".bin", "now-sdk.cmd")).Contains("updated archive command"),
        "Restored stale file contents.");
    fixture.AssertNoStaging();
}

static async Task PublicationConflict()
{
    using var fixture = new Fixture();
    fixture.SaveAndClear();
    Require(await fixture.Cache.Prepare(CancellationToken.None), "Preparation failed.");
    Directory.CreateDirectory(Path.Combine(fixture.Project, "package-lock.json"));
    Require(!await fixture.Cache.TryRestore(CancellationToken.None), "Conflicting project destination was overwritten.");
    Require(!Directory.Exists(Path.Combine(fixture.Project, "node_modules")), "Failed publication left partial dependencies.");
    Require(Directory.Exists(Path.Combine(fixture.Project, "package-lock.json")), "Existing destination was changed.");
    fixture.AssertNoStaging();
}

static Task RejectUnrelatedArchive()
{
    using var fixture = new Fixture();
    fixture.SaveAndClear();
    var frozen = new ProjectDependencyCache(fixture.Project, "destination-app", fixture.ArchivePath, frozenRecipe: true);
    Require(!frozen.HasRequiredEntries() && !frozen.IsAvailable, "An unrelated dependency graph passed the frozen recipe check.");
    return Task.CompletedTask;
}

sealed class Fixture : IDisposable
{
    internal string Root { get; } = Path.Combine(Path.GetTempPath(), "fluent-cache-tests-" + Guid.NewGuid().ToString("N"));
    internal string Project => Path.Combine(Root, "project");
    internal string Tools => Path.Combine(Root, "tools");
    internal ProjectDependencyCache Cache { get; }
    internal string ArchivePath => Directory.GetFiles(Path.Combine(Tools, "project-dependencies-v1"), "*.zip").Single();

    internal Fixture()
    {
        Directory.CreateDirectory(Project);
        File.WriteAllText(Path.Combine(Project, "package.json"), """
            {"name":"destination-app","private":true,"scripts":{"build":"echo fixture","deploy:dev":"npm run build && now-sdk install --auth fixture"},"engines":{"node":"24.22.3"},"devDependencies":{"@servicenow/sdk":"4.14.3","example":"1.2.3"}}
            """);
        Cache = ProjectDependencyCache.ForProject(Project, Tools) ?? throw new Exception("Fixture was not eligible for caching.");
        Directory.CreateDirectory(Path.Combine(Project, "node_modules", ".bin"));
        File.WriteAllText(Path.Combine(Project, "node_modules", ".bin", "now-sdk.cmd"), "@echo fixture\r\n");
        File.WriteAllText(Path.Combine(Project, "package-lock.json"), """
            {"name":"cached-app","lockfileVersion":3,"packages":{"":{"name":"cached-app","devDependencies":{"@servicenow/sdk":"4.14.3","example":"1.2.3"}},"node_modules/example":{"version":"1.2.3"}}}
            """);
    }

    internal void AddModuleFiles(int count)
    {
        for (var i = 0; i < count; i++)
        {
            var path = Path.Combine(Project, "node_modules", "example", "nested-" + i % 7, $"file-{i}-é.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var bytes = Enumerable.Range(0, i % 11 == 0 ? 0 : (i % 19 + 1) * 1031).Select(value => (byte)((value + i) % 251)).ToArray();
            File.WriteAllBytes(path, bytes);
        }
    }

    internal Dictionary<string, byte[]> ModuleContents() => Directory.EnumerateFiles(Path.Combine(Project, "node_modules"), "*", SearchOption.AllDirectories)
        .ToDictionary(file => Path.GetRelativePath(Project, file), File.ReadAllBytes);

    internal void AssertModuleContents(Dictionary<string, byte[]> expected)
    {
        var actual = ModuleContents();
        if (actual.Count != expected.Count || expected.Any(pair => !actual.TryGetValue(pair.Key, out var bytes) || !pair.Value.SequenceEqual(bytes)))
            throw new Exception("Restored module paths or bytes differ from the source.");
    }

    internal void SaveAndClear()
    {
        Cache.Save();
        Directory.Delete(Path.Combine(Project, "node_modules"), recursive: true);
        File.Delete(Path.Combine(Project, "package-lock.json"));
    }

    internal void ReplaceEntry(string name, string contents)
    {
        using var archive = ZipFile.Open(ArchivePath, ZipArchiveMode.Update);
        archive.GetEntry(name)?.Delete();
        using var writer = new StreamWriter(archive.CreateEntry(name).Open(), Encoding.UTF8);
        writer.Write(contents);
    }

    internal void AssertUninstalled()
    {
        if (Directory.Exists(Path.Combine(Project, "node_modules")) || File.Exists(Path.Combine(Project, "package-lock.json")))
            throw new Exception("Failed restore exposed a partial installation.");
    }

    internal void AssertNoStaging()
    {
        if (Directory.EnumerateDirectories(Root, ".fluent-dependencies-*", SearchOption.AllDirectories).Any())
            throw new Exception("Restore left a staging directory.");
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
