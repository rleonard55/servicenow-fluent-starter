namespace ServiceNowFluent;

internal static class AppTemplate
{
    internal static async Task CopyTo(string project, CancellationToken cancellationToken)
    {
        const string prefix = "AppTemplate/";
        var assembly = typeof(AppTemplate).Assembly;
        var resources = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal));

        foreach (var resource in resources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.Combine(project, resource[prefix.Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var source = assembly.GetManifestResourceStream(resource)!;
            await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            await source.CopyToAsync(target, cancellationToken);
        }
    }
}
