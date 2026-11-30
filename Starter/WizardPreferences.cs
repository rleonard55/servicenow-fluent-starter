using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServiceNowFluent;

internal enum RepositoryMode
{
    Local,
    GitHubProjectName,
    GitHubCustomName
}

internal sealed record WizardPreferences(
    string? ParentFolder = null,
    RepositoryMode Repository = RepositoryMode.Local,
    ProjectDestination? Editor = null,
    Planner? Planning = null)
{
    private static string FilePath => Path.Combine(Workstation.Tools, "wizard-preferences.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static WizardPreferences Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<WizardPreferences>(File.ReadAllText(FilePath), Json) ?? new()
                : new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    internal bool TrySave()
    {
        var temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Workstation.Tools);
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, Json));
            File.Move(temporary, FilePath, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
