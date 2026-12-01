using ServiceNowFluent;

var cases = new (string Name, Func<Task> Run)[]
{
    ("three installers overlap", Overlap),
    ("failure cancels siblings and awaits cleanup", Failure),
    ("caller cancellation awaits cleanup", Cancellation),
    ("pre-cancelled setup starts no installers", PreCancelled),
    ("synchronous failure is preserved", SynchronousFailure),
    ("empty setup succeeds", () => ToolSetup.Run(CancellationToken.None)),
    ("more than three installers are rejected", Bound)
};
var failures = 0;
foreach (var (name, run) in cases)
{
    try
    {
        // A watchdog reports deadlocks; synchronization assertions use explicit barriers, never elapsed delays.
        await run().WaitAsync(TimeSpan.FromSeconds(10));
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception error)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {name}: {error}");
    }
}
return failures == 0 ? 0 : 1;

static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static async Task Overlap()
{
    var entered = Signal();
    var release = Signal();
    var started = 0;
    var finished = 0;
    async Task Install(CancellationToken token)
    {
        if (Interlocked.Increment(ref started) == 3) entered.SetResult();
        await release.Task.WaitAsync(token);
        Interlocked.Increment(ref finished);
    }
    var setup = ToolSetup.Run(CancellationToken.None, Install, Install, Install);
    await entered.Task;
    Check(started == 3 && finished == 0 && !setup.IsCompleted, "Installers did not overlap.");
    release.SetResult();
    await setup;
    Check(finished == 3, "Setup returned before all installers completed.");
}

static async Task Failure()
{
    var entered = Signal();
    var fail = Signal();
    var cancelled = Signal();
    var cleanup = Signal();
    var finished = 0;
    var started = 0;
    var observedCancellation = 0;
    var siblingCount = 0;
    var primary = new IOException("Primary installation failure.");
    void Start() { if (Interlocked.Increment(ref started) == 3) entered.SetResult(); }
    async Task Failing(CancellationToken token)
    {
        Start();
        await fail.Task;
        throw primary;
    }
    async Task Sibling(CancellationToken token)
    {
        var sibling = Interlocked.Increment(ref siblingCount);
        Start();
        var stop = Signal();
        using var registration = token.Register(() => stop.TrySetResult());
        await stop.Task;
        if (Interlocked.Increment(ref observedCancellation) == 2) cancelled.SetResult();
        await cleanup.Task;
        Interlocked.Increment(ref finished);
        if (sibling == 2) throw new IOException("Secondary cleanup failure.");
        token.ThrowIfCancellationRequested();
    }
    var setup = ToolSetup.Run(CancellationToken.None, Failing, Sibling, Sibling);
    await entered.Task;
    fail.SetResult();
    await cancelled.Task;
    Check(!setup.IsCompleted && finished == 0, "Setup returned before sibling cancellation cleanup.");
    cleanup.SetResult();
    try { await setup; throw new InvalidOperationException("Setup unexpectedly succeeded."); }
    catch (IOException error) when (ReferenceEquals(error, primary)) { }
    Check(finished == 2, "Setup did not await both siblings.");
}

static async Task Cancellation()
{
    using var caller = new CancellationTokenSource();
    var entered = Signal();
    var cancelled = Signal();
    var cleanup = Signal();
    var started = 0;
    var stopped = 0;
    var finished = 0;
    async Task Install(CancellationToken token)
    {
        if (Interlocked.Increment(ref started) == 3) entered.SetResult();
        var stop = Signal();
        using var registration = token.Register(() => stop.TrySetResult());
        await stop.Task;
        if (Interlocked.Increment(ref stopped) == 3) cancelled.SetResult();
        await cleanup.Task;
        Interlocked.Increment(ref finished);
        token.ThrowIfCancellationRequested();
    }
    var setup = ToolSetup.Run(caller.Token, Install, Install, Install);
    await entered.Task;
    caller.Cancel();
    await cancelled.Task;
    Check(!setup.IsCompleted && finished == 0, "Caller cancellation returned before cleanup.");
    cleanup.SetResult();
    try { await setup; throw new InvalidOperationException("Cancellation was ignored."); }
    catch (OperationCanceledException error) when (error.CancellationToken == caller.Token) { }
    Check(finished == 3, "Cancellation did not await every installer.");
}

static async Task PreCancelled()
{
    using var caller = new CancellationTokenSource();
    caller.Cancel();
    var started = false;
    try
    {
        await ToolSetup.Run(caller.Token, _ => { started = true; return Task.CompletedTask; });
        throw new InvalidOperationException("Cancellation was ignored.");
    }
    catch (OperationCanceledException error) when (error.CancellationToken == caller.Token) { }
    Check(!started, "An installer started after caller cancellation.");
}

static async Task SynchronousFailure()
{
    var primary = new IOException("Synchronous installer failure.");
    var siblingStarted = false;
    try
    {
        await ToolSetup.Run(CancellationToken.None, _ => throw primary,
            _ => { siblingStarted = true; return Task.CompletedTask; });
        throw new InvalidOperationException("Setup unexpectedly succeeded.");
    }
    catch (IOException error) when (ReferenceEquals(error, primary)) { }
    Check(!siblingStarted, "An installer started after failure cancelled setup.");
}

static async Task Bound()
{
    var started = false;
    Task Install(CancellationToken _) { started = true; return Task.CompletedTask; }
    try
    {
        await ToolSetup.Run(CancellationToken.None, Install, Install, Install, Install);
        throw new InvalidOperationException("Unbounded setup was accepted.");
    }
    catch (ArgumentException error) when (error.ParamName == "installers") { }
    Check(!started, "An installer started before enforcing the concurrency bound.");
}
