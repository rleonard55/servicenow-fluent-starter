using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ServiceNowFluent;

internal static class Program
{
    private const string Name = "ServiceNow Fluent Starter";
    private static readonly string InstallDirectory = Path.Combine(Workstation.LocalData, "Programs", Name);

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System);
        try
        {
            var executable = Environment.ProcessPath!;
            if (args.Contains("--install") || Path.GetFileName(executable).StartsWith("Install-", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Contains("--quiet") || MessageBox.Show(
                    "Install ServiceNow Fluent Starter for this Windows user?", Name,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK)
                {
                    Install(executable);
                    if (!args.Contains("--quiet"))
                        Process.Start(new ProcessStartInfo(Path.Combine(InstallDirectory, "ServiceNowFluent.exe")) { UseShellExecute = true });
                }
                return;
            }
            Application.Run(new Wizard());
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Environment.ExitCode = 1;
        }
    }

    private static void Install(string executable)
    {
        Directory.CreateDirectory(InstallDirectory);
        var target = Path.Combine(InstallDirectory, "ServiceNowFluent.exe");
        if (!string.Equals(executable, target, StringComparison.OrdinalIgnoreCase))
            File.Copy(executable, target, overwrite: true);

        var shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"));
        try
        {
            shortcut.TargetPath = target;
            shortcut.Arguments = "";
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
