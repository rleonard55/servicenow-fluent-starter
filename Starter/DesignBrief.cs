namespace ServiceNowFluent;

internal sealed record DesignBrief(string Prompt, IReadOnlyList<string> Components)
{
    internal const string FileName = "DESIGN-BRIEF.md";
    internal const string VsCodeHandoffFileName = "fluent-starter-codex-plan";
    internal const string PlanningInstructions =
        "Read AGENTS.md and propose an implementation and verification plan for review. " +
        "Include SDK compatibility and target-instance prerequisites, actor permissions and workflow transitions, " +
        "and the local build and focused ATF checks for the first DEV deployment. " +
        "Identify activation or browser checks and use interactive question prompts, where supported, to resolve open design decisions before finalizing the plan. " +
        "Leave implementation pending until the user approves the plan in this conversation. If the SDK credential store is inaccessible, " +
        "mark the alias as unverified and check it from a normal local terminal before recommending sign-in.";

    internal bool HasContent => !string.IsNullOrWhiteSpace(Prompt) || Components.Count > 0;

    internal async Task Save(string project, CancellationToken cancellationToken)
    {
        if (!HasContent)
            return;

        var description = string.IsNullOrWhiteSpace(Prompt)
            ? "Ask what the app should do before assuming requirements."
            : Prompt.Trim();
        var components = Components.Count == 0
            ? "Choose components based on the app requirements."
            : string.Join(Environment.NewLine, Components.Select(component => "- " + component));
        var markdown = $"# App design brief\n\n## What the app should do\n\n{description}\n\n## Components to include in the design\n\n{components}\n";
        // Ignore the brief before writing it so the first commit cannot publish it.
        await File.AppendAllTextAsync(Path.Combine(project, ".gitignore"), $"\n/{FileName}\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(project, FileName), markdown, cancellationToken);
    }
}
