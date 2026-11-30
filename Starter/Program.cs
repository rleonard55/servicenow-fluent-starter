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
        var operation = "Start the wizard";
        var step = "Initialize the Windows interface";
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            ApplicationConfiguration.Initialize();
            Application.SetColorMode(SystemColorMode.System);
            var executable = Environment.ProcessPath!;
            if (args is ["--apply-update", var parent] && int.TryParse(parent, out var parentId) && parentId > 0)
            {
                operation = "Apply automatic update";
                step = "Wait for the running wizard to close";
                if (!WaitForExit(parentId))
                    return;
                step = "Replace the installed executable";
                if (File.Exists(InstalledExecutable) && ReleaseUpdater.ReadVersion(executable) > ReleaseUpdater.ReadVersion(InstalledExecutable))
                {
                    ReplaceExecutable(executable);
                    InstallPreparation.Run(quiet: true);
                }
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
                    InstallPreparation.Run(quiet);
                    if (!quiet)
                        Process.Start(new ProcessStartInfo(InstalledExecutable) { UseShellExecute = true });
                }
                return;
            }
            step = "Open the main window";
            RunWizard(executable);
        }
        catch (Exception error)
        {
            var report = new FailureReport(operation, step, error);
            try { FailureDialog.Show(null, report); }
            catch (Exception) { MessageBox.Show(report.Details, Name, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            Environment.ExitCode = 1;
        }
    }

    private static void RunWizard(string executable)
    {
        using var icon = Icon.ExtractAssociatedIcon(executable);
        using var wizard = new Wizard();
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
        Task<ReleaseUpdater.Update?>? staged = null;
        wizard.Shown += async (_, _) =>
        {
            staged = Task.Run(() => updater.Stage(version, closing.Token));
            if (await staged is { } update && !wizard.IsDisposed)
                wizard.ShowUpdateReady(update.Version);
        };
        Application.Run(wizard);

        if (staged is { IsCompletedSuccessfully: true, Result: { } ready })
        {
            var installer = new ProcessStartInfo(ready.Installer) { UseShellExecute = false };
            installer.ArgumentList.Add("--apply-update");
            installer.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Process.Start(installer)?.Dispose();
        }
        else
        {
            closing.Cancel();
            if (staged is not null)
                Task.WhenAny(staged, Task.Delay(750)).GetAwaiter().GetResult();
        }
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
