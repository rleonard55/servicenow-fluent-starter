using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ServiceNowFluent;

internal static partial class ToolProcess
{
    internal record Result(int ExitCode, string Output, string Error, string Executable, string[] Arguments, bool Interactive)
    {
        internal string RequireSuccess(string operation)
        {
            if (ExitCode != 0)
                throw new ToolFailure(operation, this);
            return Output.Trim();
        }
    }

    internal sealed class ToolFailure(string operation, Result result) : InvalidOperationException($"{operation} failed.")
    {
        internal Result Result { get; } = result;
    }

    internal static async Task<Result> Run(string executable, IEnumerable<string> arguments,
        string? directory = null, string? toolPath = null, bool interactive = false, CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, string>? environment = null,
        Func<Process, CancellationToken, Task<(string Output, string Error)>>? redirectInteraction = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = !interactive,
            RedirectStandardInput = !interactive,
            RedirectStandardOutput = !interactive,
            RedirectStandardError = !interactive,
            StandardInputEncoding = redirectInteraction is null ? null : new System.Text.UTF8Encoding(false),
            WorkingDirectory = directory ?? Workstation.Tools
        };
        if (toolPath is not null)
            start.Environment["PATH"] = toolPath + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        if (environment is not null)
            foreach (var entry in environment)
                start.Environment[entry.Key] = entry.Value;
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        var command = start.ArgumentList.ToArray();
        var tool = Path.GetFileName(executable);

        var ownsConsole = interactive && AllocConsole();
        try
        {
            if (interactive)
                SetConsoleTitle("ServiceNow Fluent Starter - Account setup");
            using var child = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {Path.GetFileName(executable)}.");
            void StopChild()
            {
                try { child.Kill(entireProcessTree: true); }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }

            using var cancellation = cancellationToken.Register(StopChild);
            if (redirectInteraction is not null)
            {
                try
                {
                    var captured = await redirectInteraction(child, cancellationToken);
                    return new Result(child.ExitCode, captured.Output, captured.Error, tool, command, false);
                }
                catch
                {
                    StopChild();
                    throw;
                }
            }
            if (interactive)
            {
                await child.WaitForExitAsync(cancellationToken);
                return new Result(child.ExitCode, "", "", tool, command, true);
            }
            // A console used for sign-in may have closed, leaving its stdin handle unusable.
            // Give background tools a real pipe and send EOF without prompting.
            child.StandardInput.Close();
            var output = child.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = child.StandardError.ReadToEndAsync(cancellationToken);
            await child.WaitForExitAsync(cancellationToken);
            return new Result(child.ExitCode, await output, await error, tool, command, false);
        }
        finally
        {
            if (ownsConsole)
                FreeConsole();
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllocConsole();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeConsole();

    [LibraryImport("kernel32.dll", EntryPoint = "SetConsoleTitleW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleTitle(string title);
}
