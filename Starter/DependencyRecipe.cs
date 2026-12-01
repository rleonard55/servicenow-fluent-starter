using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ServiceNowFluent;

internal static class DependencyRecipe
{
    internal const string NodeVersion = "24.22.3";
    internal const string SdkVersion = "4.14.3";
    internal const string NpmVersion = "11.19.1";
    private const string Toolchain = "win-x64|node-" + NodeVersion + "|npm-" + NpmVersion;
    private static readonly string ManifestText = ReadResource("Dependencies.base.package.json");
    private static readonly string LockText = ReadResource("Dependencies.base.package-lock.json");
    private static readonly string ManifestIdentity = CanonicalManifest(Manifest);
    private static readonly string LockIdentity = NormalizeLock(JsonNode.Parse(LockText)!.AsObject());
    internal static readonly string Identity = Hash(Toolchain + "|" + ManifestIdentity + "|" + LockIdentity);
    internal static string SdkDirectoryName => $"sdk-{SdkVersion}-{Identity.ToLowerInvariant()}";

    internal static JsonObject Manifest => JsonNode.Parse(ManifestText)!.AsObject();
    internal static bool Matches(JsonObject manifest) => CanonicalManifest(manifest) == ManifestIdentity;
    internal static bool MatchesLock(JsonObject npmLock) => NormalizeLock(npmLock) == LockIdentity;

    internal static void ApplyReviewedOverrides(JsonObject manifest)
    {
        var baseline = Manifest;
        var overrides = baseline["overrides"]?.DeepClone();
        baseline.Remove("overrides");
        // Only the unchanged SDK base scaffold receives the reviewed patch graph.
        // Custom manifests and user-supplied overrides retain their own contract.
        if (overrides is not null && CanonicalManifest(manifest) == CanonicalManifest(baseline))
            manifest["overrides"] = overrides;
    }

    internal static string CanonicalManifest(JsonObject manifest)
    {
        var copy = manifest.DeepClone().AsObject();
        copy.Remove("name");
        if (copy["scripts"] is JsonObject scripts) scripts.Remove("deploy:dev");
        return CanonicalJson(copy);
    }

    internal static string CanonicalJson(JsonNode node) => Sort(node)!.ToJsonString();
    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    internal static async Task<bool> WriteLock(string project, CancellationToken cancellationToken)
    {
        var path = Path.Combine(project, "package-lock.json");
        if (Path.Exists(path) || Path.Exists(Path.Combine(project, ".npmrc"))
            || Path.Exists(Path.Combine(project, "npm-shrinkwrap.json"))) return false;
        if (JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(project, "package.json"), cancellationToken)) is not JsonObject manifest
            || !Matches(manifest) || manifest["name"] is not JsonValue name || !name.TryGetValue<string>(out var packageName))
            return false;
        var npmLock = JsonNode.Parse(LockText)!.AsObject();
        npmLock["name"] = packageName;
        npmLock["packages"]![""]!["name"] = packageName;
        // Never replace a lockfile supplied by an imported project or another operation.
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await using var writer = new StreamWriter(output);
        await writer.WriteAsync((npmLock.ToJsonString() + "\n").AsMemory(), cancellationToken);
        return true;
    }

    private static string NormalizeLock(JsonObject npmLock)
    {
        var copy = npmLock.DeepClone().AsObject();
        copy.Remove("name");
        if (copy["packages"] is JsonObject packages && packages[""] is JsonObject root) root.Remove("name");
        return CanonicalJson(copy);
    }

    private static JsonNode? Sort(JsonNode? node) => node switch
    {
        JsonObject value => new JsonObject(value.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => KeyValuePair.Create(pair.Key, Sort(pair.Value)))),
        JsonArray value => new JsonArray(value.Select(Sort).ToArray()),
        _ => node?.DeepClone()
    };

    private static string ReadResource(string name)
    {
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("The bundled dependency recipe is missing.");
        using var reader = new StreamReader(resource);
        return reader.ReadToEnd();
    }
}
