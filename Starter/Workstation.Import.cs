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

    private static async Task<FailureReport?> BuildWithOptionalConversion(string project, ProgressSteps steps,
        CancellationToken cancellationToken)
    {
        project = Path.GetFullPath(project);
        steps.Next("Converting supported metadata to Fluent…");
        var updates = Path.Combine(project, "metadata", "update");
        if (!Directory.Exists(updates) || !Directory.EnumerateFiles(updates, "*.xml", SearchOption.AllDirectories).Any())
        {
            steps.Next("Building the imported app…");
            (await RunNpm(["run", "build"], project, cancellationToken: cancellationToken)).RequireSuccess("Building the app");
            return null;
        }

        // The SDK can remove converted XML, create source and key files, and leave build output.
        string[] directories = ["metadata", "src", "dist"];
        var backup = Path.Combine(Path.GetDirectoryName(project)!, $".fluent-conversion-{Guid.NewGuid():N}");
        Directory.CreateDirectory(backup);
        var restore = false;
        var building = false;
        ToolProcess.ToolFailure? conversionFailure = null;
        try
        {
            await Task.Run(() =>
            {
                foreach (var name in directories)
                {
                    var original = Path.Combine(project, name);
                    if (Directory.Exists(original))
                        CopyImportDirectory(original, Path.Combine(backup, name), cancellationToken);
                }
            }, cancellationToken);

            restore = true;
            try
            {
                (await Sdk(["transform", "--from", updates], project,
                    cancellationToken: cancellationToken)).RequireSuccess("Converting local app metadata to Fluent");
                steps.Next("Building the converted app…");
                building = true;
                (await RunNpm(["run", "build"], project, cancellationToken: cancellationToken)).RequireSuccess("Building the converted app");
                restore = false;
            }
            catch (ToolProcess.ToolFailure error)
            {
                conversionFailure = error;
            }
        }
        finally
        {
            await Task.Run(() =>
            {
                if (restore)
                    RestoreImportedDirectories(project, backup, directories);
                try { Directory.Delete(backup, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            });
        }

        if (conversionFailure is null)
            return null;

        const string fallback = "Fluent conversion failed. Building with the original XML…";
        if (building)
            steps.Update(fallback);
        else
            steps.Next(fallback);
        (await RunNpm(["run", "build"], project, cancellationToken: cancellationToken)).RequireSuccess("Building the app with its original XML");
        return new FailureReport("Import ServiceNow app", building ? "Build converted Fluent" : "Convert XML to Fluent",
            conversionFailure, [project, Path.GetFileName(project)]);
    }

    private static void CopyImportDirectory(string source, string destination, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }
        foreach (var child in Directory.EnumerateDirectories(source))
            CopyImportDirectory(child, Path.Combine(destination, Path.GetFileName(child)), cancellationToken);
    }

    private static void RestoreImportedDirectories(string project, string backup, string[] directories)
    {
        // Move the failed output aside while restoring the backup. Leave the backup in place if a restore fails.
        var failed = Directory.CreateDirectory(Path.Combine(backup, "failed")).FullName;
        try
        {
            foreach (var name in directories)
            {
                var current = Path.Combine(project, name);
                var original = Path.Combine(backup, name);
                if (Directory.Exists(current))
                    Directory.Move(current, Path.Combine(failed, name));
                if (Directory.Exists(original))
                    Directory.Move(original, current);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Could not restore the imported files. The conversion backup is at {backup}.", error);
        }
    }
}
