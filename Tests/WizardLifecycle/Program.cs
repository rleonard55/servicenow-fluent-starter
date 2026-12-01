using System.Reflection;

internal static class Program
{
    private static readonly Type Wizard = Assembly.Load("ServiceNowFluent").GetType("ServiceNowFluent.Wizard", throwOnError: true)!;
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    [STAThread]
    private static int Main()
    {
        var failures = 0;
        using var pump = new Control();
        _ = pump.Handle;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        pump.BeginInvoke((Action)(async () =>
        {
            foreach (var (name, test) in new (string, Func<Task>)[]
            {
                ("closing waits for preparation cleanup", CloseWaits),
                ("cancel setup waits for preparation cleanup", CancelWaits),
                ("preparation status distinguishes progress, ready, missing, failure and cancellation", PreparationStatus)
            })
            {
                try { await test().WaitAsync(TimeSpan.FromSeconds(15)); Console.WriteLine("PASS " + name); }
                catch (Exception error) { failures++; Console.Error.WriteLine("FAIL " + name + ": " + error); }
            }
            Application.ExitThread();
        }));
        // Only invisible window handles are created. Shown never fires, so no real background setup starts.
        Application.Run();
        return failures == 0 ? 0 : 1;
    }

    private static Form Create()
    {
        var form = (Form)Activator.CreateInstance(Wizard, Fields, null, [null], null)!;
        form.ShowInTaskbar = false;
        _ = form.Handle;
        return form;
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static void Set(Form form, string name, object value) => Wizard.GetField(name, Fields)!.SetValue(form, value);
    private static object Get(Form form, string name) => Wizard.GetField(name, Fields)!.GetValue(form)!;
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    private static async Task CloseWaits()
    {
        using var form = Create();
        var preparing = Signal();
        var closed = Signal();
        Set(form, "dependencyPreparation", preparing.Task);
        var cancellation = (CancellationTokenSource)Get(form, "dependencyPreparationCancellation");
        form.FormClosed += (_, _) => closed.TrySetResult();
        var args = new FormClosingEventArgs(CloseReason.UserClosing, cancel: false);
        typeof(Form).GetMethod("OnFormClosing", Fields)!.Invoke(form, [args]);
        Check(args.Cancel && cancellation.IsCancellationRequested && !closed.Task.IsCompleted,
            "The window closed before preparation cleanup.");
        preparing.SetResult();
        await closed.Task;
        Check(form.IsDisposed, "The deferred close did not dispose the window.");
    }

    private static async Task CancelWaits()
    {
        using var form = Create();
        var preparing = Signal();
        var entered = Signal();
        Set(form, "dependencyPreparation", preparing.Task);
        var cancellation = (CancellationTokenSource)Get(form, "dependencyPreparationCancellation");
        // Construct the operation delegate with the actual private progress payload type.
        var run = Wizard.GetMethod("Run", Fields)!;
        var operationType = run.GetParameters()[1].ParameterType;
        var parameterType = operationType.GenericTypeArguments[0];
        var operationMethod = typeof(Program).GetMethod(nameof(CancelledOperation), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(parameterType);
        PendingEntered = entered;
        var operation = operationMethod.CreateDelegate(operationType);
        var running = (Task<bool>)run.Invoke(form, ["Synthetic operation", operation, "Cancel setup"])!;
        await entered.Task;
        Wizard.GetMethod("RequestCancellation", Fields)!.Invoke(form, null);
        Check(cancellation.IsCancellationRequested, "Cancel setup left background preparation running.");
        await Task.Yield();
        Check(!running.IsCompleted, "The operation returned before preparation cleanup.");
        preparing.SetResult();
        Check(!await running, "Cancelled setup was reported as successful.");
        cancellation.Dispose();
    }

    private static TaskCompletionSource? PendingEntered;
    private static Task PreparationStatus()
    {
        using var form = Create();
        var method = Wizard.GetMethod("SetPreparationStatus", Fields)!;
        var state = method.GetParameters()[0].ParameterType;
        var label = (Label)Get(form, "preparationStatus");
        Check(label.Parent is TableLayoutPanel, "Preparation status is not on the project screen.");
        void Show(string value, int? percent = null) => method.Invoke(form, [Enum.Parse(state, value), percent]);
        Show("Preparing", 50);
        Check(label.Text.Contains("50%"), "Preparation progress is missing.");
        Show("Missing");
        Check(label.Text.Contains("needs dependency setup"), "Missing cache is presented as ready.");
        Set(form, "scaffoldWarm", true);
        Show("Ready");
        Check(label.Text == "Dependencies and project tools are ready.", "Ready state is missing.");
        Show("Failed");
        Check(label.Text.Contains("could not finish") && label.Text.Contains("retry"), "Failure lacks a recovery path.");
        Show("Cancelled");
        Check(label.Text.Contains("cancelled"), "Cancelled preparation is presented as ready.");
        return Task.CompletedTask;
    }

    private static async Task CancelledOperation<T>(T progress, CancellationToken token)
    {
        PendingEntered!.TrySetResult();
        await Task.Delay(Timeout.Infinite, token);
    }
}
