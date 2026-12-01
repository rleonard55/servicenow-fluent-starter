using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;

namespace ServiceNowFluent;

// Automatic staging and manual checking have separate lifetimes and intent.
// Only a completed manual confirmation selects an immediate restart.
internal sealed class UpdateSession(ReleaseUpdater updater, Version installedVersion,
    IProgress<UpdateProgress> automaticProgress, CancellationToken lifetime)
{
    private Task<ReleaseUpdater.Update?>? automatic;
    private ReleaseUpdater.Update? confirmed;

    internal bool Restart => confirmed is not null;
    internal ReleaseUpdater.Update? ReadyOnExit => confirmed
        ?? (automatic is { IsCompletedSuccessfully: true } ? automatic.Result : null);

    internal Task<ReleaseUpdater.Update?> StartAutomatic() => automatic ??=
        Task.Run(() => updater.Stage(installedVersion, automaticProgress, lifetime), lifetime);

    internal Task<ReleaseUpdater.AvailableUpdate?> Check(IProgress<UpdateProgress> progress, CancellationToken token) =>
        Task.Run(() => updater.Check(installedVersion, progress, token), token);

    internal async Task<ReleaseUpdater.Update> Prepare(ReleaseUpdater.AvailableUpdate available,
        IProgress<UpdateProgress> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (automatic is not null)
        {
            try
            {
                await automatic.WaitAsync(token).ConfigureAwait(false);
            }
            catch (Exception error) when (!token.IsCancellationRequested && error is
                HttpRequestException or OperationCanceledException or IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
            {
                // A manual retry can recover a failed automatic transfer. Do not
                // turn cancellation of this manual wait into a second download.
                Trace.TraceWarning("Automatic update staging failed; downloading the manually selected release.");
            }
        }
        // Download also verifies a cached installer against this manual check's
        // current digest and version before reusing it, without another transfer.
        return await Task.Run(() => updater.Download(available, progress, token), token).ConfigureAwait(false);
    }

    internal void ConfirmRestart(ReleaseUpdater.Update update) => confirmed = update;
}
