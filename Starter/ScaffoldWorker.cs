using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ServiceNowFluent;

// One serialized SDK loader per wizard. It never retries a submitted creation:
// a failed request may have written files and must remain available for inspection.
internal sealed class ScaffoldWorker(string node, string sdkEntry, string sdkVersion,
    string directory, string script, string? toolPath = null) : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource stopping = new();
    private readonly StringBuilder diagnostics = new();
    private Process? child;
    private Task drain = Task.CompletedTask;
    private bool ready;
    private long sequence;
    private Task? disposal;
    internal event Action<bool>? AvailabilityChanged;
    internal bool IsReady
    {
        get { try { return ready && child is { HasExited: false }; } catch (InvalidOperationException) { return false; } }
    }

    internal int? ProcessId => child?.Id;
    internal long WorkingSetBytes
    {
        get { try { child?.Refresh(); return child is { HasExited: false } process ? process.WorkingSet64 : 0; } catch (InvalidOperationException) { return 0; } }
    }

    internal Task Warm(CancellationToken token) => Run(async active => await EnsureStarted(active), token);

    internal async Task Reset()
    {
        await gate.WaitAsync();
        try { await Stop(); }
        finally { gate.Release(); }
    }

    internal Task Create(string project, string name, string packageName, string scope, CancellationToken token) => Run(async active =>
    {
        await EnsureStarted(active);
        var id = (++sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var request = JsonSerializer.Serialize(new { id, project, name, packageName, scope });
        await child!.StandardInput.WriteLineAsync(request.AsMemory(), active);
        await child.StandardInput.FlushAsync(active);
        using var response = await Read(active);
        var value = response.RootElement;
        if (!value.TryGetProperty("id", out var responseId) || responseId.ValueKind != JsonValueKind.String || responseId.GetString() != id
            || !value.TryGetProperty("success", out var success) || success.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException("The SDK helper returned an unrelated or invalid response.");
        if (!success.GetBoolean())
        {
            var message = value.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                ? error.GetString() : "The SDK helper could not scaffold the project.";
            throw new InvalidOperationException(message);
        }
    }, token);

    private async Task Run(Func<CancellationToken, Task> operation, CancellationToken token)
    {
        using var active = CancellationTokenSource.CreateLinkedTokenSource(token, stopping.Token);
        active.CancelAfter(TimeSpan.FromSeconds(45));
        await gate.WaitAsync(active.Token);
        try { await operation(active.Token); }
        catch (Exception error)
        {
            await Stop();
            if (error is OperationCanceledException && !token.IsCancellationRequested && !stopping.IsCancellationRequested)
                throw new TimeoutException("Preparing or using the local SDK helper timed out. Try creating the project again in a new folder.", error);
            throw;
        }
        finally { gate.Release(); }
    }

    private async Task EnsureStarted(CancellationToken token)
    {
        if (child is { HasExited: false } && ready) return;
        await Stop();
        var start = new ProcessStartInfo(node)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "--eval", script, "--", "--worker", sdkEntry, sdkVersion }) start.ArgumentList.Add(argument);
        if (toolPath is not null) start.Environment["PATH"] = toolPath + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        start.Environment["NO_TELEMETRY"] = "1";
        lock (diagnostics) diagnostics.Clear();
        child = Process.Start(start) ?? throw new InvalidOperationException("The local SDK helper could not start.");
        var launched = child;
        child.EnableRaisingEvents = true;
        child.Exited += (_, _) => { if (ReferenceEquals(child, launched)) AvailabilityChanged?.Invoke(false); };
        drain = Drain(child.StandardError);
        using var response = await Read(token);
        if (!response.RootElement.TryGetProperty("ready", out var initialized) || initialized.ValueKind != JsonValueKind.True)
            throw new InvalidDataException("The local SDK helper did not finish initialization.");
        ready = true;
        AvailabilityChanged?.Invoke(true);
    }

    private async Task<JsonDocument> Read(CancellationToken token)
    {
        var line = await child!.StandardOutput.ReadLineAsync(token);
        if (line is null)
        {
            await drain.WaitAsync(token);
            string detail;
            lock (diagnostics) detail = diagnostics.ToString();
            throw new InvalidOperationException("The local SDK helper exited before replying.", new InvalidOperationException(detail));
        }
        if (line.Length > 65536) throw new InvalidDataException("The local SDK helper response was too large.");
        return JsonDocument.Parse(line);
    }

    private async Task Drain(StreamReader error)
    {
        var buffer = new char[1024];
        int count;
        while ((count = await error.ReadAsync(buffer)) > 0)
        {
            lock (diagnostics)
            {
                diagnostics.Append(buffer, 0, count);
                if (diagnostics.Length > 4096) diagnostics.Remove(0, diagnostics.Length - 4096);
            }
        }
    }

    private async Task Stop()
    {
        var process = child;
        child = null;
        ready = false;
        if (process is null) return;
        AvailabilityChanged?.Invoke(false);
        try
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
            }
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await drain.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { process.Dispose(); }
    }

    public ValueTask DisposeAsync()
    {
        lock (gate) return new(disposal ??= DisposeCore());
    }

    private async Task DisposeCore()
    {
        stopping.Cancel();
        await gate.WaitAsync();
        try { await Stop(); }
        finally { gate.Release(); stopping.Dispose(); gate.Dispose(); }
    }
}
