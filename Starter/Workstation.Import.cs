using System.Text.Json;

namespace ServiceNowFluent;

internal static partial class Workstation
{
    internal sealed record InstanceApp(string Id, string Name, string Scope)
    {
        public override string ToString() => $"{Name} ({Scope})";
    }

    internal static async Task<List<InstanceApp>> ListApplications(Connection connection,
        IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        var steps = new ProgressSteps(progress, 2);
        steps.Next("Checking the ServiceNow SDK…");
        await EnsureTools(steps.Update, project: false, cancellationToken: cancellationToken);
        await EnsureSdk(steps.Update, cancellationToken);
        steps.Next("Reading scoped apps from ServiceNow…");

        var offset = 0;
        var applications = new List<InstanceApp>();
        while (true)
        {
            var result = await Sdk(["query", "sys_app", "--query", "scopeSTARTSWITHx_^ORDERBYname^ORDERBYsys_id",
                "--fields", "sys_id,name,scope", "--limit", "100", "--offset",
                offset.ToString(System.Globalization.CultureInfo.InvariantCulture), "--no-count", "--output", "json",
                "--auth", connection.Alias], cancellationToken: cancellationToken);
            if (NeedsServiceNowSignIn(result))
                throw new InvalidOperationException("Open the instance picker and sign in to ServiceNow again.",
                    new ToolProcess.ToolFailure("Reading applications", result));

            using var payload = JsonDocument.Parse(result.RequireSuccess("Reading applications"));
            var records = payload.RootElement.GetProperty("records");
            foreach (var record in records.EnumerateArray())
            {
                var id = record.GetProperty("sys_id").GetString();
                var name = record.GetProperty("name").GetString();
                var scope = record.GetProperty("scope").GetString();
                if (Guid.TryParseExact(id, "N", out _) && !string.IsNullOrWhiteSpace(name) && scope?.StartsWith("x_", StringComparison.Ordinal) == true)
                    applications.Add(new(id!, name, scope));
            }

            var next = payload.RootElement.GetProperty("nextOffset");
            if (next.ValueKind == JsonValueKind.Null)
                return applications;
            var nextOffset = next.GetInt32();
            if (nextOffset <= offset)
                throw new InvalidDataException("ServiceNow returned an invalid page offset for the app list.");
            offset = nextOffset;
        }
    }

    private static async Task ImportProject(string project, string package, InstanceApp app, string alias,
        CancellationToken cancellationToken)
    {
        (await Sdk(["init", "--from", app.Id, "--package-name", package, "--template", "base", "--auth", alias],
            project, cancellationToken: cancellationToken)).RequireSuccess("Downloading the scoped app");

        using var config = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(project, "now.config.json"), cancellationToken));
        if (!app.Scope.Equals(config.RootElement.GetProperty("scope").GetString(), StringComparison.Ordinal)
            || !app.Id.Equals(config.RootElement.GetProperty("scopeId").GetString(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The downloaded project does not match the selected ServiceNow application.");
        await PinProjectDependencies(project, alias, cancellationToken);
    }

    private static async Task ConvertImportedMetadata(string project, CancellationToken cancellationToken)
    {
        var updates = Path.Combine(project, "metadata", "update");
        if (Directory.Exists(updates) && Directory.EnumerateFiles(updates, "*.xml").Any())
            (await Sdk(["transform", "--from", updates], project,
                cancellationToken: cancellationToken)).RequireSuccess("Converting local app metadata to Fluent");
    }
}
