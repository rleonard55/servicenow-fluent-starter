using System.Text;
using System.Text.Json;

namespace ServiceNowFluent;

internal sealed class CodexPlanPreview(string folder)
{
    internal const string FileName = "CODEX-PLAN.md";
    internal string FilePath { get; } = Path.Combine(folder, FileName);
    private readonly Dictionary<string, (bool IsPlan, StringBuilder Text)> items = new(StringComparer.Ordinal);

    internal Task Publish(string status, CancellationToken token = default)
    {
        var markdown = new StringBuilder("# Codex planning\n\n").Append(status).Append("\n\n");
        foreach (var item in items.Values)
        {
            if (item.IsPlan)
                markdown.Append("\n## Proposed plan\n\n");
            markdown.Append(item.Text).Append("\n\n");
        }
        return File.WriteAllTextAsync(FilePath, markdown.ToString(), token);
    }

    internal async Task Show(JsonElement message, string threadId, string turnId, CancellationToken token)
    {
        var method = CodexPlan.ReadString(message, "method");
        if (method is not ("item/agentMessage/delta" or "item/plan/delta" or "item/completed")
            || !message.TryGetProperty("params", out var parameters)
            || CodexPlan.ReadString(parameters, "threadId") != threadId
            || CodexPlan.ReadString(parameters, "turnId") != turnId)
            return;

        var itemId = CodexPlan.ReadString(parameters, "itemId");
        var isPlan = method == "item/plan/delta";
        var text = CodexPlan.ReadString(parameters, "delta");
        var completed = method == "item/completed";
        if (completed)
        {
            var item = parameters.GetProperty("item");
            var type = CodexPlan.ReadString(item, "type");
            if (type is not ("agentMessage" or "plan"))
                return;
            itemId = CodexPlan.ReadString(item, "id");
            isPlan = type == "plan";
            text = CodexPlan.ReadString(item, "text");
        }
        if (string.IsNullOrEmpty(itemId) || string.IsNullOrEmpty(text))
            return;

        if (!items.TryGetValue(itemId, out var entry))
            items[itemId] = entry = (isPlan, new StringBuilder());
        if (completed)
            entry.Text.Clear();
        entry.Text.Append(text);
        await Publish("Codex is planning…", token);
    }
}
