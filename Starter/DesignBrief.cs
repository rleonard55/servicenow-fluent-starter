namespace ServiceNowFluent;

internal sealed record DesignBrief(string Prompt, IReadOnlyList<string> Components)
{
    internal const string FileName = "DESIGN-BRIEF.md";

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
