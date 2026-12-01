using System.Diagnostics;
using System.Text.Json;
using ServiceNowFluent;

if (args is ["--eval", _, "--", "--worker", var scenario, _])
{
    await File.AppendAllTextAsync("starts.txt", Environment.ProcessId + "\n");
    if (scenario == "hang-start") await Task.Delay(Timeout.Infinite);
    Console.WriteLine("{\"ready\":true}");
    while (Console.ReadLine() is { } line)
    {
        using var request = JsonDocument.Parse(line);
        if (scenario == "hang-create") await Task.Delay(Timeout.Infinite);
        var id = request.RootElement.GetProperty("id").GetString();
        if (scenario == "wrong-id") id = "unrelated";
        else await File.WriteAllTextAsync(Path.Combine(request.RootElement.GetProperty("project").GetString()!, "identity.txt"), Guid.NewGuid().ToString("N"));
        Console.WriteLine(JsonSerializer.Serialize(new { id, success = true }));
    }
    return 0;
}

var cases = new (string Name, Func<string, Task> Run)[]
{
    ("warm process is reused without reusing app identity", async root =>
    {
        await using var worker = Make(root);
        await worker.Warm(CancellationToken.None);
        var pid = worker.ProcessId;
        foreach (var name in new[] { "one", "two" })
        {
            var project = Path.Combine(root, name);
            Directory.CreateDirectory(project);
            await worker.Create(project, "Fixture", "fixture", "x_fixture_app", CancellationToken.None);
        }
        Check(worker.ProcessId == pid && File.ReadAllLines(Path.Combine(root, "starts.txt")).Length == 1, "Worker was not reused.");
        Check(File.ReadAllText(Path.Combine(root, "one", "identity.txt")) != File.ReadAllText(Path.Combine(root, "two", "identity.txt")), "Identity reused.");
    }),
    ("reset stops an idle helper and permits a fresh warmup", async root =>
    {
        await using var worker = Make(root);
        await worker.Warm(CancellationToken.None);
        var pid = worker.ProcessId!.Value;
        await worker.Reset();
        Check(!worker.IsReady, "Reset left the helper ready.");
        Exited(pid);
        await worker.Warm(CancellationToken.None);
        Check(worker.IsReady && worker.ProcessId != pid, "Warmup did not restart after reset.");
    }),
    ("request cancellation stops child and permits a fresh warmup", async root =>
    {
        await using var worker = Make(root, "hang-create");
        await worker.Warm(CancellationToken.None);
        var pid = worker.ProcessId!.Value;
        using var cancel = new CancellationTokenSource();
        var pending = worker.Create(root, "Fixture", "fixture", "x_fixture_app", cancel.Token);
        cancel.Cancel();
        try { await pending; throw new Exception("Cancellation was swallowed."); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        Exited(pid);
        await worker.Warm(CancellationToken.None);
        Check(worker.ProcessId != pid, "Cancelled helper was reused.");
    }),
    ("dispose cancels warmup and waits for child exit", async root =>
    {
        var worker = Make(root, "hang-start");
        var pending = worker.Warm(CancellationToken.None);
        while (worker.ProcessId is null) await Task.Yield();
        var pid = worker.ProcessId!.Value;
        await worker.DisposeAsync();
        try { await pending; throw new Exception("Stopped warmup succeeded."); }
        catch (OperationCanceledException) { }
        Exited(pid);
    }),
    ("mismatched replies fail without retrying a project", async root =>
    {
        await using var worker = Make(root, "wrong-id");
        await worker.Warm(CancellationToken.None);
        var pid = worker.ProcessId!.Value;
        try { await worker.Create(root, "Fixture", "fixture", "x_fixture_app", CancellationToken.None); throw new Exception("Wrong response accepted."); }
        catch (InvalidDataException) { }
        Exited(pid);
        Check(File.ReadAllLines(Path.Combine(root, "starts.txt")).Length == 1, "Creation was silently retried.");
    })
};
var failures = 0;
foreach (var (name, run) in cases)
{
    var root = Path.Combine(Path.GetTempPath(), "fluent-worker-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try { await run(root).WaitAsync(TimeSpan.FromSeconds(15)); Console.WriteLine("PASS " + name); }
    catch (Exception error) { failures++; Console.Error.WriteLine("FAIL " + name + ": " + error); }
    finally { Directory.Delete(root, recursive: true); }
}
return failures == 0 ? 0 : 1;

static ScaffoldWorker Make(string root, string mode = "normal") => new(Environment.ProcessPath!, mode, "4.14.3", root, "fixture");
static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
static void Exited(int pid)
{
    try { using var process = Process.GetProcessById(pid); Check(process.HasExited, "Child remained running."); }
    catch (ArgumentException) { }
}
