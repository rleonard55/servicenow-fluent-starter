using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

var template = Assembly.Load("ServiceNowFluent").GetType("ServiceNowFluent.AppTemplate", throwOnError: true)!;
var copy = template.GetMethod("CopyTo", BindingFlags.Static | BindingFlags.NonPublic)!;
var root = Directory.CreateTempSubdirectory("fluent-template-").FullName;
try
{
    var project = Directory.CreateDirectory(Path.Combine(root, "fixture app")).FullName;
    var script = Path.Combine(project, "scripts", "preflight.mjs");
    await (Task)copy.Invoke(null, [project, CancellationToken.None])!;

    var router = File.ReadAllText(Path.Combine(project, "AGENTS.md"));
    foreach (Match link in Regex.Matches(router, @"\]\(([^)]+)\)"))
        Check(File.Exists(Path.Combine(project, link.Groups[1].Value)), $"Missing linked file: {link.Groups[1].Value}");
    foreach (var templateName in new[] { "CHANGELOG", "DECISIONS", "DESIGN", "PROJECT", "ROADMAP", "VALIDATION", "deployment-plan" })
        Check(File.Exists(Path.Combine(project, "templates", templateName + ".md")), $"Missing template: {templateName}");

    using var tasks = JsonDocument.Parse(File.ReadAllText(Path.Combine(project, ".vscode", "tasks.json")));
    var task = tasks.RootElement.GetProperty("tasks")[0];
    Check(task.GetProperty("options").GetProperty("cwd").GetString() == "${workspaceFolder}", "Wrong task working directory");
    Check(task.GetProperty("command").GetString() == "node" &&
        Path.GetFullPath(Path.Combine(project, task.GetProperty("args")[0].GetString()!)) == script, "Wrong preflight command");
    Console.WriteLine("PASS: Embedded framework, instruction links, templates, and VS Code task");

    await File.WriteAllTextAsync(Path.Combine(project, "now.config.json"), "{}");
    await File.WriteAllTextAsync(Path.Combine(project, "package.json"), """{"devDependencies":{"@servicenow/sdk":"4.14.3"}}""");
    await File.WriteAllTextAsync(Path.Combine(project, "package-lock.json"), "{}");
    await File.WriteAllTextAsync(Path.Combine(project, ".gitignore"), "node_modules/\n");
    var sdk = Directory.CreateDirectory(Path.Combine(project, "node_modules", "@servicenow", "sdk")).FullName;
    await File.WriteAllTextAsync(Path.Combine(sdk, "package.json"), """{"version":"4.14.3"}""");
    Git(project, "init", "--initial-branch=main");
    Git(project, "config", "core.autocrlf", "false");
    Git(project, "add", "--all");
    Git(project, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.test", "commit", "-m", "Fixture");
    var head = Git(project, "rev-parse", "HEAD");

    using (var result = Preflight(root, 0, "PASS_WITH_WARNINGS", script))
    {
        Check(Find(result, "revision").GetProperty("evidence").GetString() == head, "Preflight used the wrong repository");
        HasStatus(result, "router", "PASS");
        HasStatus(result, "sdk", "PASS");
        HasStatus(result, "cached-upstream", "WARN");
        HasStatus(result, "remote-freshness", "WARN");
    }
    Console.WriteLine("PASS: Default project detection from outside the project and local-only Git warnings");

    var cachedHead = Git(project, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.test",
        "commit-tree", "HEAD^{tree}", "-p", "HEAD", "-m", "Cached upstream commit");
    Git(project, "remote", "add", "origin", "https://example.invalid/fluent-app.git");
    Git(project, "update-ref", "refs/remotes/origin/main", cachedHead);
    Git(project, "branch", "--set-upstream-to=origin/main");
    var changedFile = Path.Combine(project, "notes.txt");
    await File.WriteAllTextAsync(changedFile, "Keep these local edits");
    await File.WriteAllTextAsync(Path.Combine(sdk, "package.json"), """{"version":"4.14.2"}""");
    using (var result = Preflight(root, 0, "PASS_WITH_WARNINGS", script, Path.GetFileName(project)))
    {
        HasStatus(result, "working-tree", "WARN");
        HasStatus(result, "sdk", "WARN");
        HasStatus(result, "cached-upstream", "WARN");
        Check(Find(result, "cached-upstream").GetProperty("evidence").GetProperty("behind").GetInt32() == 1,
            "Preflight missed the cached upstream divergence");
    }
    using (var result = Preflight(root, 1, "FAIL", script, "."))
        HasStatus(result, "git", "FAIL");
    Check(File.ReadAllText(changedFile) == "Keep these local edits" && Git(project, "rev-parse", "HEAD") == head &&
        Git(project, "rev-parse", "origin/main") == cachedHead,
        "Preflight changed local files or refs");
    Console.WriteLine("PASS: Explicit project path, cached upstream divergence, local changes preserved, and pinned SDK mismatch warning");

    File.Delete(Path.Combine(project, "docs", "application-design.md"));
    using (var result = Preflight(project, 1, "FAIL", script))
        HasStatus(result, "router", "FAIL");
    Console.WriteLine("PASS: Missing linked standard fails preflight");
}
finally
{
    // Git marks loose objects read-only on Windows.
    foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
    }
    Directory.Delete(root, recursive: true);
}

static string Git(string cwd, params string[] args) => Run(cwd, "git", 0, args).Trim();

static JsonDocument Preflight(string cwd, int exitCode, string status, params string[] args)
{
    var result = JsonDocument.Parse(Run(cwd, "node", exitCode, args));
    Check(result.RootElement.GetProperty("status").GetString() == status, $"Expected preflight status {status}");
    return result;
}

static JsonElement Find(JsonDocument result, string id) =>
    result.RootElement.GetProperty("checks").EnumerateArray().Single(check => check.GetProperty("id").GetString() == id);

static void HasStatus(JsonDocument result, string id, string status) =>
    Check(Find(result, id).GetProperty("status").GetString() == status, $"Expected {id} check status {status}");

static string Run(string cwd, string executable, int exitCode, params string[] args)
{
    var start = new ProcessStartInfo(executable) { WorkingDirectory = cwd, RedirectStandardOutput = true, UseShellExecute = false };
    foreach (var arg in args)
        start.ArgumentList.Add(arg);
    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    Check(process.ExitCode == exitCode, $"{executable} exited {process.ExitCode}, expected {exitCode}: {output}");
    return output;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
