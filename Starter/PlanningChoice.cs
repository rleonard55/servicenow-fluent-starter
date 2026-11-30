using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ServiceNowFluent;

internal enum Planner
{
    SaveBrief,
    Codex,
    GitHubCopilot,
    Antigravity,
    ClaudeCode
}

internal sealed record PlanningChoice(Planner Planner, string Name, string? Executable = null, bool CanOpenDesktop = false)
{
    internal const string Prompt = "Read " + DesignBrief.FileName + " in this project. " + DesignBrief.PlanningInstructions;
    private const string EditorPrompt = "/plan " + Prompt;

    internal bool CanLaunch => Executable is not null || CanOpenDesktop;

    public override string ToString() => Planner switch
    {
        Planner.SaveBrief => Name,
        Planner.Codex => Name,
        _ => Name + (CanLaunch ? " (CLI)" : " (copy prompt)")
    };

    internal static IEnumerable<PlanningChoice> Available(IReadOnlyCollection<ProjectDestination> editors)
    {
        var codexDesktop = CodexDesktop.IsInstalled();
        if (codexDesktop || editors.Contains(ProjectDestination.VsCode))
            yield return new(Planner.Codex, "Codex", CanOpenDesktop: codexDesktop);

        var copilot = FindCli("copilot.exe");
        if (copilot is not null || editors.Contains(ProjectDestination.VsCode))
            yield return new(Planner.GitHubCopilot, "GitHub Copilot", copilot);

        var antigravity = FindCli("agy.exe");
        if (antigravity is not null || editors.Contains(ProjectDestination.Antigravity))
            yield return new(Planner.Antigravity, "Antigravity", antigravity);

        var claude = FindCli("claude.exe") ?? LocalClaude();
        if (claude is not null || editors.Contains(ProjectDestination.VsCode))
            yield return new(Planner.ClaudeCode, "Claude Code", claude);

        yield return new(Planner.SaveBrief, "Save brief only");
    }

    internal string OpenCodexDraft(string folder) => CanOpenDesktop && CodexDesktop.TryOpenDraft(folder, Prompt)
        ? "Opened a Codex draft. Select Plan mode and send the draft to start planning."
        : CopyEditorPrompt(nativeCodex: true);

    internal string CopyEditorPrompt(bool nativeCodex = false)
    {
        try
        {
            Clipboard.SetText(nativeCodex ? Prompt : EditorPrompt);
            return nativeCodex ? "In a new Codex chat, select Plan mode, then paste and send the copied prompt."
                : $"Copied a /plan prompt. Paste it into {Name} chat in this project.";
        }
        catch (ExternalException)
        {
            return nativeCodex ? $"In Codex, select Plan mode and ask it to read {DesignBrief.FileName}."
                : $"In {Name} chat, run /plan and ask it to read {DesignBrief.FileName}.";
        }
    }

    internal async Task LaunchCli(string folder, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var arguments = Planner switch
        {
            Planner.GitHubCopilot => new[] { "--plan", "-i", Prompt },
            Planner.Antigravity => new[] { "--mode=plan", "-i", Prompt },
            Planner.ClaudeCode => new[] { "--permission-mode", "plan", Prompt },
            _ => throw new InvalidOperationException("The selected planner does not use a terminal.")
        };
        var start = new ProcessStartInfo(Executable!)
        {
            UseShellExecute = false,
            WorkingDirectory = folder
        };
        // Make the user's explicit Plan selection take precedence over Copilot's inherited autopilot setting.
        start.Environment.Remove("COPILOT_PLAN_THEN_AUTOPILOT");
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        try
        {
            using var child = Process.Start(start) ?? throw new InvalidOperationException($"Could not launch {Name}.");
            using var cancellation = token.Register(() =>
            {
                try { child.Kill(entireProcessTree: true); }
                catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }
            });
            await Task.Delay(TimeSpan.FromMilliseconds(800), token);
            if (child.HasExited && child.ExitCode != 0)
                throw new InvalidOperationException($"{Name} exited with code {child.ExitCode}. Update or sign in to the CLI and try again.");
        }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException($"Could not launch {Name}.", error);
        }
    }

    private static string? FindCli(string filename)
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var path = directory.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(path))
                continue;
            var executable = Path.Combine(path, filename);
            if (File.Exists(executable))
                return executable;
        }
        return null;
    }

    private static string? LocalClaude()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe");
        return File.Exists(path) ? path : null;
    }
}
