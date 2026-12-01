using System.Diagnostics;
using System.Text.Json;
using ServiceNowFluent;

const string threadId = "00000000-0000-4000-8000-000000000001";
const string turnId = "planning-turn";
static void Send(object value) => Console.WriteLine(JsonSerializer.Serialize(value));
if (args is ["--bridge", var project])
    return await CodexPlan.RunEditorHandoff(project, Environment.ProcessPath!);
if (args is ["app-server"])
{
    var scenario = Environment.GetEnvironmentVariable("FLUENT_PLAN_TEST_CASE");
    var requestId = scenario == "numeric-id" ? JsonSerializer.SerializeToElement(77) : JsonSerializer.SerializeToElement("question-request");
    void Question() => Send(new
    {
        id = requestId,
        method = scenario == "legacy-method" ? "tool/requestUserInput" : scenario == "permission" ? "item/commandExecution/requestApproval" : "item/tool/requestUserInput",
        @params = new { threadId, turnId, itemId = "question-item", isBlocking = true, questions = new[] { new { id = "approver", header = "Approval", question = "Who approves requests?", options = new[] { new { label = "Manager", description = "Route to the requester's manager." }, new { label = "Custodian", description = "Route to the custodian." } } } } }
    });
    while (Console.ReadLine() is { } line)
    {
        using var doc = JsonDocument.Parse(line);
        var message = doc.RootElement;
        if (!message.TryGetProperty("method", out var method))
        {
            var valid = message.TryGetProperty("result", out var result)
                && message.GetProperty("id").GetRawText() == requestId.GetRawText()
                && result.GetProperty("answers").GetProperty("approver").GetProperty("answers")[0].GetString() == "Manager";
            Send(new { method = "turn/completed", @params = new { threadId, turn = new { id = turnId, status = valid ? "completed" : "failed" } } });
            continue;
        }
        var id = message.TryGetProperty("id", out var value) ? value.GetInt32() : 0;
        switch (method.GetString())
        {
            case "initialize": Send(new { id, result = new { } }); break;
            case "account/read": Send(new { id, result = new { requiresOpenaiAuth = false } }); break;
            case "collaborationMode/list": Send(new { id, result = new { data = new[] { new { mode = "plan", model = "fixture-model", reasoning_effort = "medium" } } } }); break;
            case "thread/start": Send(new { id, result = new { thread = new { id = threadId }, model = "fixture-model", sandbox = new { type = "workspaceWrite" }, approvalPolicy = "on-request" } }); break;
            case "turn/start":
                if (message.GetProperty("params").GetProperty("collaborationMode").GetProperty("mode").GetString() != "plan") return 2;
                if (scenario == "early-question") Question();
                Send(new { id, result = new { turn = new { id = turnId } } });
                if (scenario != "early-question") Question();
                if (scenario == "server-exit") return 0;
                break;
        }
    }
    return 0;
}

var failures = 0;
foreach (var scenario in new[] { "answered", "numeric-id", "legacy-method", "early-question", "cancel", "invalid-answer", "permission", "malformed-input", "server-exit" })
{
    var directory = Path.Combine(AppContext.BaseDirectory, "cases", scenario + "-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    File.WriteAllText(Path.Combine(directory, "DESIGN-BRIEF.md"), "Plan a synthetic equipment checkout app. Approval routing is unresolved. Do not implement.");
    var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
    start.ArgumentList.Add("--bridge");
    start.ArgumentList.Add(directory);
    start.Environment["FLUENT_PLAN_TEST_CASE"] = scenario;
    using var child = Process.Start(start)!;
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var sawQuestion = false;
    var sawThread = false;
    try
    {
        while (await child.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
        {
            using var doc = JsonDocument.Parse(line);
            var message = doc.RootElement;
            sawThread |= message.TryGetProperty("thread", out _);
            if (!message.TryGetProperty("inputRequest", out var request)) continue;
            sawQuestion = request.GetProperty("params").GetProperty("questions")[0].GetProperty("question").GetString() == "Who approves requests?";
            if (scenario == "cancel") await child.StandardInput.WriteLineAsync("cancel");
            else if (scenario == "malformed-input") await child.StandardInput.WriteLineAsync("[]");
            else if (scenario == "server-exit") continue;
            else
            {
                // A stale response must not be forwarded or mistaken for the current answer.
                await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { inputResponse = new { id = "stale", result = new { answers = new { } } } }));
                var answers = scenario == "invalid-answer" ? Array.Empty<string>() : new[] { "Manager" };
                await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { inputResponse = new { id = request.GetProperty("id"), result = new { answers = new { approver = new { answers } } } } }));
            }
            await child.StandardInput.FlushAsync();
        }
        await child.WaitForExitAsync(timeout.Token);
        var expectSuccess = scenario is not ("cancel" or "permission" or "invalid-answer" or "malformed-input" or "server-exit");
        if ((child.ExitCode == 0) != expectSuccess || sawThread != expectSuccess || sawQuestion != (scenario != "permission"))
            throw new Exception($"question={sawQuestion}, completed={sawThread}, exit={child.ExitCode}");
        Console.WriteLine($"PASS {scenario}");
    }
    catch (Exception error) { Console.WriteLine($"FAIL {scenario}: {error.Message}"); failures++; }
    finally { if (!child.HasExited) child.Kill(entireProcessTree: true); }
}
return failures == 0 ? 0 : 1;
