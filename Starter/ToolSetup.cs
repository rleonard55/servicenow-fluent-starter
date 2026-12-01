using System.Runtime.ExceptionServices;

namespace ServiceNowFluent;

internal static class ToolSetup
{
    internal static async Task Run(CancellationToken cancellationToken, params Func<CancellationToken, Task>[] installers)
    {
        if (installers.Length > 3)
            throw new ArgumentException("Tool setup supports at most three independent installers.", nameof(installers));
        cancellationToken.ThrowIfCancellationRequested();
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ExceptionDispatchInfo? failure = null;

        async Task Install(Func<CancellationToken, Task> installer)
        {
            try
            {
                pending.Token.ThrowIfCancellationRequested();
                await installer(pending.Token);
            }
            catch (Exception error)
            {
                if (error is not OperationCanceledException)
                    Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(error), null);
                // Stop sibling downloads, but retain the original failure even if cancellation cleanup fails.
                try { pending.Cancel(); }
                catch (AggregateException cancellationError)
                {
                    Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(cancellationError), null);
                }
                throw;
            }
        }

        try { await Task.WhenAll(installers.Select(Install)); }
        catch
        {
            // WhenAll has observed every installer, including asynchronous cleanup, before returning.
            cancellationToken.ThrowIfCancellationRequested();
            failure?.Throw();
            throw;
        }
        cancellationToken.ThrowIfCancellationRequested();
    }
}
