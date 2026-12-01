using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace ServiceNowFluent;

internal static partial class CodexPlan
{
    private const string DesktopPackage = "OpenAI.Codex_2p2nqsd0c76g0";
    private const int InsufficientBuffer = 122;
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan TurnTimeout = TimeSpan.FromMinutes(10);

    private static string? FindExecutable()
    {
        // Store installations do not necessarily put their bundled CLI on PATH.
        if (FindDesktopExecutable() is { } desktop)
            return desktop;

        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var path = directory.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(path))
                continue;
            var executable = Path.Combine(path, "codex.exe");
            if (File.Exists(executable))
                return executable;
        }
        return null;
    }

    internal static async Task<int> RunEditorHandoff(string project, string bundledExecutable)
    {
        using var cancellation = new CancellationTokenSource();
        var replies = Channel.CreateBounded<JsonElement>(4);
        _ = Task.Run(async () =>
        {
            try
            {
                while (await Console.In.ReadLineAsync(cancellation.Token) is { } line)
                {
                    if (line == "cancel")
                        break;
                    using var document = JsonDocument.Parse(line);
                    if (document.RootElement.ValueKind != JsonValueKind.Object
                        || !document.RootElement.TryGetProperty("inputResponse", out var response)
                        || response.ValueKind != JsonValueKind.Object
                        || !replies.Writer.TryWrite(response.Clone()))
                        throw new InvalidDataException();
                }
                await cancellation.CancelAsync();
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) when (error is IOException or InvalidDataException or ObjectDisposedException or JsonException)
            {
                replies.Writer.TryComplete(new InvalidDataException("The editor sent an invalid planning response."));
            }
        });
        void Send(object message) => Console.WriteLine(JsonSerializer.Serialize(message));
        async Task<JsonElement> RequestInput(JsonElement request, CancellationToken token)
        {
            Send(new { inputRequest = request });
            while (true)
            {
                JsonElement response;
                try { response = await replies.Reader.ReadAsync(token); }
                catch (ChannelClosedException) { throw new InvalidDataException("The editor sent an invalid planning response."); }
                if (!response.TryGetProperty("id", out var responseId)
                    || responseId.GetRawText() != request.GetProperty("id").GetRawText())
                    continue;
                var questions = request.GetProperty("params").GetProperty("questions");
                if (!response.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object
                    || !result.TryGetProperty("answers", out var answers) || answers.ValueKind != JsonValueKind.Object
                    || answers.EnumerateObject().Count() != questions.GetArrayLength())
                    throw new InvalidDataException("The editor returned an incomplete planning answer.");
                foreach (var question in questions.EnumerateArray())
                {
                    if (!answers.TryGetProperty(question.GetProperty("id").GetString()!, out var answer)
                        || answer.ValueKind != JsonValueKind.Object || !answer.TryGetProperty("answers", out var values) || values.ValueKind != JsonValueKind.Array
                        || values.GetArrayLength() == 0
                        || values.EnumerateArray().Any(value => value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString())))
                        throw new InvalidDataException("The editor returned an incomplete planning answer.");
                }
                return result;
            }
        }
        try
        {
            var executable = File.Exists(bundledExecutable) ? bundledExecutable : FindExecutable();
            if (executable is null)
                throw new InvalidOperationException("Install the Codex extension or Codex Desktop to start a planning conversation.");
            var id = await Start(executable, project, message => Send(new { progress = message }),
                fragment => Send(new { delta = fragment }), cancellation.Token, RequestInput);
            Send(new { thread = id });
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 1;
        }
        catch (Exception error)
        {
            Send(new { error = error.Message });
            return 1;
        }
        finally
        {
            await cancellation.CancelAsync();
        }
    }

    internal static async Task<Guid> Start(string executable, string project,
        Action<string> progress, Action<string> delta, CancellationToken cancellationToken,
        Func<JsonElement, CancellationToken, Task<JsonElement>>? requestUserInput = null)
    {
        progress("Connecting to Codex…");
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = project,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("app-server");

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Codex.");
        // Drain diagnostics without copying account or prompt data into the starter's error report.
        var drain = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        using var inputLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        EventHandler processExited = (_, _) =>
        {
            // An exit notification can already be queued when cleanup detaches the handler.
            try { inputLifetime.Cancel(); }
            catch (ObjectDisposedException) { }
        };
        process.Exited += processExited;
        process.EnableRaisingEvents = true;
        if (process.HasExited)
            inputLifetime.Cancel();
        CancellationTokenSource? activeTimeout = null;
        var timeoutLimit = StartupTimeout;
        var rpc = new AppServer(process.StandardInput, process.StandardOutput, requestUserInput is null ? null : async (request, _) =>
        {
            // Waiting for a person's answer must not consume the model's response timeout.
            activeTimeout?.CancelAfter(Timeout.InfiniteTimeSpan);
            try { return await requestUserInput(request, inputLifetime.Token); }
            finally { activeTimeout?.CancelAfter(timeoutLimit); }
        });
        var turnCompleted = false;

        try
        {
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            activeTimeout = startup;
            startup.CancelAfter(StartupTimeout);
            var token = startup.Token;
            await rpc.Call("initialize", new
            {
                clientInfo = new { name = "fluent_starter", title = "ServiceNow Fluent Starter",
                    version = typeof(CodexPlan).Assembly.GetName().Version?.ToString(3) ?? "0.0.0" },
                capabilities = new { experimentalApi = true, explicitGatewayOauth = true }
            }, token);
            await rpc.Send(new { method = "initialized" }, token);

            var account = await rpc.Call("account/read", new { refreshToken = false }, token);
            if (account.TryGetProperty("requiresOpenaiAuth", out var authRequired) && authRequired.ValueKind == JsonValueKind.True
                && (!account.TryGetProperty("account", out var signedIn) || signedIn.ValueKind == JsonValueKind.Null))
                throw new InvalidOperationException("Sign in to Codex to start planning.");

            var presets = await rpc.Call("collaborationMode/list", new { }, token);
            var plan = presets.GetProperty("data").EnumerateArray().FirstOrDefault(preset => ReadString(preset, "mode") == "plan");
            if (plan.ValueKind == JsonValueKind.Undefined)
                throw new InvalidOperationException("This Codex installation did not offer Plan mode. Update Codex and try again.");

            progress("Preparing a Plan mode conversation…");
            var thread = await rpc.Call("thread/start", new
            {
                cwd = project,
                sandbox = "workspace-write",
                approvalPolicy = "on-request",
                ephemeral = false
            }, token);
            if (ReadString(thread.GetProperty("sandbox"), "type") != "workspaceWrite"
                || ReadString(thread, "approvalPolicy") != "on-request")
                throw new InvalidOperationException("Codex could not enable workspace write access with on-request approvals. Check the workspace permissions in Codex.");

            var threadId = ReadString(thread.GetProperty("thread"), "id");
            var model = ReadString(plan, "model") ?? ReadString(thread, "model");
            if (!Guid.TryParse(threadId, out var id) || string.IsNullOrWhiteSpace(model))
                throw new InvalidOperationException("Codex returned an incomplete conversation.");

            var brief = await File.ReadAllTextAsync(Path.Combine(project, DesignBrief.FileName), token);
            var text = "Plan this ServiceNow Fluent app. " + DesignBrief.PlanningInstructions +
                " Address each selected component. Use the interactive question tool for unresolved design decisions so the user can answer directly in the editor. Resolve these decisions before finalizing the plan; do not substitute a list of unanswered questions for interactive prompts.\n\n" + brief;
            // Notifications may arrive before the start acknowledgement.
            var pending = new Queue<JsonElement>();
            var turn = await rpc.Call("turn/start", new
            {
                threadId,
                input = new[] { new { type = "text", text, text_elements = Array.Empty<object>() } },
                collaborationMode = new
                {
                    mode = "plan",
                    settings = new { model, reasoning_effort = ReadString(plan, "reasoning_effort"), developer_instructions = (string?)null }
                }
            }, token, pending.Enqueue);
            var turnId = ReadString(turn.GetProperty("turn"), "id");
            if (string.IsNullOrWhiteSpace(turnId))
                throw new InvalidOperationException("Codex did not return a planning turn.");

            progress("Codex is planning…");
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            activeTimeout = wait;
            timeoutLimit = TurnTimeout;
            startup.CancelAfter(Timeout.InfiniteTimeSpan);
            wait.CancelAfter(TurnTimeout);
            while (true)
            {
                var message = pending.TryDequeue(out var queued) ? queued : await rpc.Receive(wait.Token);
                var method = ReadString(message, "method");
                if (method is "item/agentMessage/delta" or "item/plan/delta"
                    && message.TryGetProperty("params", out var updateDelta)
                    && ReadString(updateDelta, "threadId") == threadId
                    && ReadString(updateDelta, "turnId") == turnId
                    && ReadString(updateDelta, "delta") is { } fragment)
                    delta(fragment);
                if (ReadString(message, "method") != "turn/completed")
                    continue;
                var update = message.GetProperty("params");
                var completed = update.GetProperty("turn");
                if (ReadString(update, "threadId") != threadId || ReadString(completed, "id") != turnId)
                    continue;
                if (ReadString(completed, "status") != "completed")
                    throw new InvalidOperationException("The Codex planning turn ended before producing a response. Check your Codex connection.");
                turnCompleted = true;
                return id;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && process.HasExited)
        {
            throw new IOException("Codex closed its App Server connection while waiting for an answer.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Codex took too long to respond. Open the project in Codex to continue planning.");
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException)
        {
            // JSON parse errors can contain fragments of server output.
            throw new InvalidOperationException("Codex returned an unexpected App Server response. Check that Codex is up to date.");
        }
        finally
        {
            process.Exited -= processExited;
            var remainingOutput = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            if (turnCompleted)
            {
                // EOF lets the dedicated server flush the transcript and release the chat.
                try
                {
                    process.StandardInput.Close();
                    await WaitForServerExit(process);
                }
                catch (IOException) { }
            }

            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await WaitForServerExit(process);
                }
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }

            try { await Task.WhenAll(drain, remainingOutput).WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (Exception error) when (error is IOException or TimeoutException) { }
            if (turnCompleted && !process.HasExited)
                throw new InvalidOperationException("Codex saved the planning response, but its server has not released the conversation.");
        }
    }

    private static async Task WaitForServerExit(Process process)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
    }

    private static string? ReadString(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;

    private sealed class AppServer(StreamWriter input, StreamReader output,
        Func<JsonElement, CancellationToken, Task<JsonElement>>? requestUserInput)
    {
        private int requestId;

        internal async Task Send(object message, CancellationToken token)
        {
            await input.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), token);
            await input.FlushAsync(token);
        }

        internal async Task<JsonElement> Call(string method, object parameters, CancellationToken token, Action<JsonElement>? notification = null)
        {
            var id = ++requestId;
            await Send(new { id, method, @params = parameters }, token);
            while (true)
            {
                var message = await Receive(token);
                if (ReadString(message, "method") is not null)
                {
                    notification?.Invoke(message);
                    continue;
                }
                if (!message.TryGetProperty("id", out var replyId) || replyId.ValueKind != JsonValueKind.Number
                    || replyId.GetInt32() != id)
                    continue;
                if (message.TryGetProperty("error", out var error))
                {
                    var code = error.TryGetProperty("code", out var number) && number.TryGetInt32(out var value) ? $" (code {value})" : "";
                    throw new InvalidOperationException($"Codex could not complete {method}{code}. Check that Codex is current and signed in.");
                }
                return message.GetProperty("result");
            }
        }

        internal async Task<JsonElement> Receive(CancellationToken token)
        {
            var line = await output.ReadLineAsync(token)
                ?? throw new IOException("Codex closed its App Server connection. Check that Codex is current and signed in.");
            using var document = JsonDocument.Parse(line);
            var message = document.RootElement;
            if (ReadString(message, "method") is not null && message.TryGetProperty("id", out var id))
            {
                if (ReadString(message, "method") is "item/tool/requestUserInput" or "tool/requestUserInput" && requestUserInput is not null)
                {
                    var result = await requestUserInput(message.Clone(), token);
                    await Send(new { id, result }, token);
                }
                else
                {
                    // Question answers do not grant tool, filesystem, or deployment permissions.
                    await Send(new { id, error = new { code = -32601, message = "This client does not handle this server request." } }, token);
                }
            }
            return message.Clone();
        }
    }

    private static unsafe string? FindDesktopExecutable()
    {
        uint count = 0, length = 0;
        if (GetPackagesByPackageFamily(DesktopPackage, ref count, null, ref length, null) != InsufficientBuffer)
            return null;
        var names = new nint[count];
        var buffer = new char[length];
        fixed (nint* namePointer = names)
        fixed (char* bufferPointer = buffer)
        {
            if (GetPackagesByPackageFamily(DesktopPackage, ref count, namePointer, ref length, bufferPointer) != 0)
                return null;
            foreach (var name in names.Take((int)count))
            {
                var fullName = Marshal.PtrToStringUni(name)!;
                uint pathLength = 0;
                if (GetPackagePathByFullName(fullName, ref pathLength, null) != InsufficientBuffer)
                    continue;
                var path = new char[pathLength];
                fixed (char* pathPointer = path)
                {
                    if (GetPackagePathByFullName(fullName, ref pathLength, pathPointer) != 0)
                        continue;
                }
                var executable = Path.Combine(new string(path, 0, (int)pathLength - 1), "app", "resources", "codex.exe");
                if (File.Exists(executable))
                    return executable;
            }
        }
        return null;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagesByPackageFamily(string packageFamilyName, ref uint count,
        nint* packageFullNames, ref uint bufferLength, char* buffer);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagePathByFullName(string packageFullName, ref uint pathLength, char* path);
}
