using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ServiceNowFluent;

internal static class Program
{
    private const string Name = "ServiceNow Fluent Starter";
    private static readonly string InstallDirectory = Path.Combine(Workstation.LocalData, "Programs", Name);
    private static readonly string InstalledExecutable = Path.Combine(InstallDirectory, "ServiceNowFluent.exe");

    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--start-codex-plan", var project, var bundledCodex])
        {
            Environment.ExitCode = CodexPlan.RunEditorHandoff(project, bundledCodex).GetAwaiter().GetResult();
            return;
        }

        var operation = "Start the wizard";
        var step = "Initialize the Windows interface";
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            ApplicationConfiguration.Initialize();
            Application.SetColorMode(SystemColorMode.System);
            var executable = Environment.ProcessPath!;
            if (args is ["--apply-update", var parent, .. var options] && int.TryParse(parent, out var parentId)
                && parentId > 0 && (options.Length == 0 || options is ["--restart"]))
            {
                ApplyUpdate(executable, parentId, restart: options.Length > 0);
                return;
            }
            if (args.Contains("--install") || Path.GetFileName(executable).StartsWith("Install-", StringComparison.OrdinalIgnoreCase))
            {
                operation = "Install the wizard";
                step = "Install the executable and create the Start menu shortcut";
                var quiet = args.Contains("--quiet");
                if (quiet || MessageBox.Show(
                    "Install ServiceNow Fluent Starter for this Windows user?", Name,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK)
                {
                    Install(executable);
                    var editorIssue = Task.Run(TryRegisterEditorCommands).GetAwaiter().GetResult();
                    ReportEditorIssue(editorIssue, null, quiet);
                    InstallPreparation.Run(quiet);
                    if (!quiet)
                        Process.Start(new ProcessStartInfo(InstalledExecutable) { UseShellExecute = true });
                }
                return;
            }
            step = "Open the main window";
            var handoff = args is ["--editor-result", var editor, var resultFile] ? editor switch
            {
                "vscode" => new EditorHandoff(ProjectDestination.VsCode, Path.GetFullPath(resultFile)),
                "antigravity" => new EditorHandoff(ProjectDestination.Antigravity, Path.GetFullPath(resultFile)),
                _ => throw new ArgumentException("Unknown editor command host.")
            } : null;
            RunWizard(executable, handoff);
        }
        catch (Exception error)
        {
            var report = new FailureReport(operation, step, error);
            try { FailureDialog.Show(null, report); }
            catch (Exception) { MessageBox.Show(report.Details, Name, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            Environment.ExitCode = 1;
        }
    }

    private static void RunWizard(string executable, EditorHandoff? handoff)
    {
        using var icon = Icon.ExtractAssociatedIcon(executable);
        using var wizard = new Wizard(handoff);
        if (icon is not null)
            wizard.Icon = icon;
        if (!string.Equals(executable, InstalledExecutable, StringComparison.OrdinalIgnoreCase))
        {
            Application.Run(wizard);
            return;
        }

        var version = ReleaseUpdater.ReadVersion(executable);
        using var http = ReleaseUpdater.CreateClient(version);
        using var closing = new CancellationTokenSource();
        var updater = new ReleaseUpdater(http, Path.Combine(Workstation.Tools, "updates"));
        UpdateDialog? openCheck = null;
        var lastProgress = new UpdateProgress("Checking GitHub for updates…");
        var updates = new Progress<UpdateProgress>(update =>
        {
            lastProgress = update;
            openCheck?.Report(update);
        });
        var session = new UpdateSession(updater, version, updates, closing.Token);
        Task<ReleaseUpdater.Update?>? automatic = null;

        wizard.EnableUpdateChecks(() =>
        {
            using var manual = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            using var dialog = new UpdateDialog(version) { Icon = icon };
            ReleaseUpdater.AvailableUpdate? available = null;
            var checkProgress = new Progress<UpdateProgress>(dialog.Report);
            dialog.Shown += async (_, _) =>
            {
                try
                {
                    available = await session.Check(checkProgress, manual.Token);
                    if (!dialog.IsDisposed && dialog.Visible)
                        dialog.FinishCheck(available);
                }
                catch (Exception error) when (IsUpdateCheckFailure(error))
                {
                    if (!dialog.IsDisposed && dialog.Visible)
                        dialog.Fail(error);
                }
            };
            try
            {
                if (dialog.ShowDialog(wizard) != DialogResult.OK || available is null)
                    return;

                using var download = new UpdateDialog(version) { Icon = icon };
                download.BeginDownload(available.Version);
                ReleaseUpdater.Update? ready = null;
                openCheck = download;
                var downloadProgress = new Progress<UpdateProgress>(download.Report);
                download.Shown += async (_, _) =>
                {
                    try
                    {
                        // Reuse an automatic transfer if one is running. Closing
                        // this dialog cancels only the manual wait or transfer.
                        if (automatic is { IsCompleted: false }) download.Report(lastProgress);
                        ready = await session.Prepare(available, downloadProgress, manual.Token);
                        if (!download.IsDisposed && download.Visible)
                            download.FinishDownload();
                    }
                    catch (Exception error) when (IsUpdateCheckFailure(error))
                    {
                        if (!download.IsDisposed && download.Visible)
                            download.Fail(error);
                    }
                };
                if (download.ShowDialog(wizard) == DialogResult.OK && ready is not null)
                {
                    session.ConfirmRestart(ready);
                    wizard.Close();
                }
            }
            finally
            {
                openCheck = null;
                manual.Cancel();
            }
        });
        wizard.Shown += async (_, _) =>
        {
            try
            {
                automatic = session.StartAutomatic();
                if (await automatic is { } update && !wizard.IsDisposed)
                    wizard.ShowUpdateReady(update.Version);
            }
            catch (Exception error) when (IsUpdateCheckFailure(error)) { }
        };
        Application.Run(wizard);

        var selected = session.ReadyOnExit;
        closing.Cancel();
        if (selected is not null)
        {
            var installer = new ProcessStartInfo(selected.Installer) { UseShellExecute = false };
            installer.ArgumentList.Add("--apply-update");
            installer.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (session.Restart)
                installer.ArgumentList.Add("--restart");
            Process.Start(installer)?.Dispose();
        }
        else
        {
            if (automatic is not null)
                Task.WhenAny(automatic, Task.Delay(750)).GetAwaiter().GetResult();
        }
    }

    private static bool IsUpdateCheckFailure(Exception error) =>
        error is System.Net.Http.HttpRequestException or OperationCanceledException or IOException or System.Text.Json.JsonException
            or UnauthorizedAccessException or InvalidOperationException or InvalidDataException;

    private static void ApplyUpdate(string executable, int parentId, bool restart)
    {
        var version = ReleaseUpdater.ReadVersion(executable);
        using var icon = Icon.ExtractAssociatedIcon(executable);
        using var dialog = new UpdateDialog(version, applying: true) { Icon = icon };
        var step = "Waiting for the starter to close…";
        var installed = false;
        var finished = false;
        dialog.FormClosing += (_, args) =>
        {
            if (!finished && args.CloseReason == CloseReason.UserClosing)
                args.Cancel = true;
        };
        dialog.Shown += async (_, _) =>
        {
            dialog.Report(new($"Step 1 of 4 · {step}", 0));
            try
            {
                if (!await Task.Run(() => WaitForExit(parentId)))
                    throw new TimeoutException("The starter took too long to close. Open it and try the update again.");
                if (!File.Exists(InstalledExecutable))
                    throw new FileNotFoundException("The current starter installation could not be found.");
                if (version > ReleaseUpdater.ReadVersion(InstalledExecutable))
                {
                    step = $"Installing version {version}…";
                    dialog.Report(new($"Step 2 of 4 · {step}", 25));
                    await Task.Run(() => ReplaceExecutable(executable));
                    step = "Registering editor commands…";
                    dialog.Report(new($"Step 3 of 4 · {step}", 50));
                    ReportEditorIssue(await Task.Run(TryRegisterEditorCommands), dialog, quiet: false);
                    step = "Preparing project dependencies…";
                    dialog.Report(new($"Step 4 of 4 · {step}", 75));
                    var updates = new Progress<OperationProgress>(update =>
                        dialog.Report(new($"Step 4 of 4 · {update.Message}", 75)));
                    await InstallPreparation.PrepareQuietly(updates);
                }
                installed = true;
            }
            catch (Exception error)
            {
                FailureDialog.Show(dialog, new FailureReport("Install starter update", step, error));
                Environment.ExitCode = 1;
            }
            finally
            {
                finished = true;
                dialog.Close();
            }
        };
        dialog.ShowDialog();
        if (installed && restart)
            Process.Start(new ProcessStartInfo(InstalledExecutable) { UseShellExecute = true })?.Dispose();
    }


    private static async Task<Exception?> TryRegisterEditorCommands()
    {
        try
        {
            await EditorCommands.Install();
            return null;
        }
        catch (Exception error)
        {
            return error;
        }
    }

    private static void ReportEditorIssue(Exception? error, IWin32Window? owner, bool quiet)
    {
        if (error is null)
            return;
        var report = new FailureReport("Register editor commands", "Install the bundled editor extension",
            new InvalidOperationException("The starter was installed. The editor command could not be registered.", error));
        if (quiet)
            Trace.TraceWarning(report.Summary);
        else
            FailureDialog.Show(owner, report);
    }

    private static bool WaitForExit(int parentId)
    {
        try
        {
            using var parent = Process.GetProcessById(parentId);
            return parent.WaitForExit(15000);
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static void ReplaceExecutable(string source)
    {
        Directory.CreateDirectory(InstallDirectory);
        if (string.Equals(source, InstalledExecutable, StringComparison.OrdinalIgnoreCase))
            return;
        var staging = Path.Combine(InstallDirectory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.Copy(source, staging);
            File.Move(staging, InstalledExecutable, overwrite: true);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    private static void Install(string executable)
    {
        ReplaceExecutable(executable);
        var shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"));
        try
        {
            shortcut.TargetPath = InstalledExecutable;
            shortcut.Arguments = "";
            shortcut.IconLocation = InstalledExecutable + ",0";
            shortcut.WorkingDirectory = InstallDirectory;
            shortcut.Description = "Connect accounts and create ServiceNow Fluent projects";
            shortcut.Save();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
