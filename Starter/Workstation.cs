using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ServiceNowFluent;

internal static partial class Workstation
{
    internal const string InstanceSuffix = ".service-now.com";
    internal record Connection(string Instance, string Alias, string ScopePrefix);
    internal record SavedInstance(string Instance, string Alias)
    {
        public override string ToString() => $"{Instance}{InstanceSuffix} ({Alias})";
    }
    private record GitHubAccount(string Login, long Id);
    private const string NodeVersion = DependencyRecipe.NodeVersion;
    private const string SdkVersion = DependencyRecipe.SdkVersion;
    internal static string LocalData { get; } = Environment.GetEnvironmentVariable("LOCALAPPDATA")
        ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Tools { get; } = Path.Combine(LocalData, "ServiceNowFluentTools");
    private static readonly string ConnectionFile = Path.Combine(Tools, "connection.json");
    private static readonly string NodeDirectory = Path.Combine(Tools, $"node-v{NodeVersion}-win-x64");
    private static readonly string Node = Path.Combine(NodeDirectory, "node.exe");
    private static readonly string Npm = Path.Combine(NodeDirectory, "node_modules", "npm", "bin", "npm-cli.js");
    private static readonly string SdkDirectory = Path.Combine(Tools, DependencyRecipe.SdkDirectoryName);
    private static readonly string SdkEntry = SdkEntryIn(SdkDirectory);
    private static readonly string MinGit = Path.Combine(Tools, "MinGit-2.56.1");
    private static readonly string GitHubDirectory = Path.Combine(Tools, "gh_2.106.0_windows_amd64");
    private static readonly string UserCode = Path.Combine(LocalData, "Programs", "Microsoft VS Code", "Code.exe");
    private static string? Git => Find(Path.Combine(MinGit, "cmd", "git.exe"),
        Path.Combine(LocalData, "Programs", "Git", "cmd", "git.exe"), SystemProgram("Git", "cmd", "git.exe"));
    private static string? Gh => Find(Path.Combine(GitHubDirectory, "bin", "gh.exe"), SystemProgram("GitHub CLI", "gh.exe"));
    private static string? Code => Find(UserCode, SystemProgram("Microsoft VS Code", "Code.exe")) ?? FindRegisteredApplication("Code.exe");
    private static string ToolPath => string.Join(Path.PathSeparator, NodeDirectory, Path.GetDirectoryName(Git));
    private static readonly HttpClient Http = new();
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static bool NodePresent => File.Exists(Node) && File.Exists(Npm);

    internal static Connection? ReadConnection()
    {
        try
        {
            if (!File.Exists(ConnectionFile))
                return null;
            var connection = JsonSerializer.Deserialize<Connection>(File.ReadAllText(ConnectionFile), Json);
            return connection is not null && InstancePattern().IsMatch(connection.Instance) &&
                AliasPattern().IsMatch(connection.Alias) && PrefixPattern().IsMatch(connection.ScopePrefix) ? connection : null;
        }
        catch (Exception error) when (error is IOException or JsonException or ArgumentNullException)
        {
            return null;
        }
    }

    internal static string? NormalizeInstance(string input)
    {
        var name = input.Trim();
        var host = name.TrimEnd('/');
        if (host.EndsWith(InstanceSuffix, StringComparison.OrdinalIgnoreCase))
        {
            name = host[..^InstanceSuffix.Length];
            if (name.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                name = name["https://".Length..];
        }
        return InstancePattern().IsMatch(name) ? name.ToLowerInvariant() : null;
    }

    internal static async Task<SavedInstance[]> ListInstances(CancellationToken cancellationToken)
    {
        if (!NodePresent || !File.Exists(SdkEntry))
            return [];
        var result = await Sdk(["auth", "--list"], cancellationToken: cancellationToken);
        var aliases = ServiceNowOAuth.TerminalCodes().Replace(result.RequireSuccess("Reading saved ServiceNow accounts"), "");
        return AliasListing().Matches(aliases)
            .Select(match => (Instance: NormalizeInstance(match.Groups["host"].Value), Alias: match.Groups["alias"].Value))
            .Where(match => match.Instance is not null)
            .Select(match => new SavedInstance(match.Instance!, match.Alias))
            .ToArray();
    }

    internal static async Task<Connection> Configure(string instance, string? preferredAlias, IProgress<OperationProgress> progress,
        Func<string[], Task<string?>> chooseKey, Func<Uri?, CancellationToken, Task<string?>> requestCode, CancellationToken cancellationToken)
    {
        var steps = new ProgressSteps(progress, 4);
        steps.Next("Checking the ServiceNow tools…");
        await EnsureTools(steps.Update, project: false, cancellationToken: cancellationToken);
        await EnsureSdk(steps.Update, cancellationToken);
        var host = $"https://{instance}{InstanceSuffix}";
        steps.Next("Reading saved ServiceNow accounts…");
        SavedInstance[] aliases;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            try { aliases = await ListInstances(timeout.Token); }
            catch (OperationCanceledException error) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("Reading the saved ServiceNow accounts timed out. Try again.", error);
            }
        }
        var saved = aliases.FirstOrDefault(match => match.Instance == instance &&
            (preferredAlias is null || match.Alias.Equals(preferredAlias, StringComparison.OrdinalIgnoreCase)));
        var alias = saved?.Alias ?? $"fluent-{instance}";
        if (saved is null && aliases.Any(match => match.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase)))
            alias += "-" + Guid.NewGuid().ToString("N")[..8];

        steps.Next("Checking ServiceNow access and looking up your scope prefix…");
        string[] query = ["query", "sys_properties", "--auth", alias, "--query", "name=sn_appauthor.all_company_keys",
            "--fields", "value", "--limit", "1", "--output", "json"];
        var result = saved is null ? null : await Sdk(query, cancellationToken: cancellationToken);
        if (result is null || NeedsServiceNowSignIn(result))
        {
            steps.Update("Starting ServiceNow sign-in in your browser…");
            var login = await ToolProcess.Run(Node, [SdkEntry, "auth", "--add", host, "--alias", alias, "--type", "oauth"],
                toolPath: ToolPath, cancellationToken: cancellationToken,
                environment: new Dictionary<string, string> { ["LOG_LEVEL"] = "info" },
                redirectInteraction: (child, token) => ServiceNowOAuth.Complete(child, host, async (uri, promptToken) =>
                {
                    steps.Update("Paste the browser’s authorization code into the wizard.");
                    var code = await requestCode(uri, promptToken);
                    if (code is not null)
                        steps.Update("Verifying the authorization code with ServiceNow…");
                    return code;
                }, token));
            if (login.ExitCode != 0 || login.Error.Length > 0)
                throw new InvalidOperationException(login.Error, new ToolProcess.ToolFailure("ServiceNow sign-in", login));
            steps.Update("Verifying the saved ServiceNow sign-in…");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var updated = await ListInstances(timeout.Token);
            if (!updated.Any(item => item.Instance == instance && item.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException(
                    "The SDK reported saving credentials, but the expected ServiceNow connection was missing. Try signing in again.",
                    new ToolProcess.ToolFailure("Saving the ServiceNow sign-in", login));
            result = await Sdk(query, cancellationToken: cancellationToken);
        }
        if (NeedsServiceNowSignIn(result))
            throw new InvalidOperationException("ServiceNow did not accept the saved sign-in. Start a new sign-in and use the latest authorization code.",
                new ToolProcess.ToolFailure("Verifying the ServiceNow sign-in", result));

        var lookupDenied = ReadQueryFailure(result).Status == 403;
        string[] keys = [];
        if (lookupDenied)
            steps.Update("ServiceNow denied access to the company-key lookup. Enter the key provided by your administrator.");
        else
        {
            using var response = JsonDocument.Parse(result.RequireSuccess("Reading the ServiceNow company key"));
            var value = response.RootElement.GetProperty("records").EnumerateArray().FirstOrDefault();
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("value", out var raw))
                keys = Regex.Split(raw.GetString() ?? "", @"[,;\s]+").Where(key => KeyPattern().IsMatch(key)).Distinct().ToArray();
        }
        var key = keys.Length == 1 ? keys[0] : await chooseKey(keys);
        cancellationToken.ThrowIfCancellationRequested();
        if (key is null || !KeyPattern().IsMatch(key) || (keys.Length > 0 && !keys.Contains(key)))
            throw new InvalidOperationException("Choose a valid ServiceNow company key to continue.",
                lookupDenied ? new ToolProcess.ToolFailure("Reading the ServiceNow company key", result) : null);

        var connection = new Connection(instance, alias, $"x_{key}_");
        steps.Next("Saving the ServiceNow connection…");
        await File.WriteAllTextAsync(ConnectionFile, JsonSerializer.Serialize(connection));
        return connection;
    }

    private static bool NeedsServiceNowSignIn(ToolProcess.Result result)
    {
        var failure = ReadQueryFailure(result);
        return failure.Status == 401 ||
            failure.Message.StartsWith("Error refreshing token.", StringComparison.OrdinalIgnoreCase) ||
            failure.Message.StartsWith("No credentials found for alias ", StringComparison.OrdinalIgnoreCase);
    }

    private static (int? Status, string Message) ReadQueryFailure(ToolProcess.Result result)
    {
        if (result.ExitCode == 0)
            return (null, "");
        try
        {
            using var response = JsonDocument.Parse(result.Output);
            if (response.RootElement.ValueKind == JsonValueKind.Object &&
                response.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                var message = error.TryGetProperty("message", out var info) && info.ValueKind == JsonValueKind.String
                    ? info.GetString() ?? "" : "";
                if (error.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.Number && status.TryGetInt32(out var code))
                    return (code, message);
                var match = TableApiStatus().Match(message);
                return (match.Success && int.TryParse(match.Groups[1].Value, out code) ? code : null, message);
            }
        }
        catch (JsonException) { }
        return (null, "");
    }

    internal static async Task<string> CreateProject(string name, string package, string scope, string parent,
        Connection connection, string? repoName, ProjectDestination destination, DesignBrief brief, IProgress<OperationProgress> progress,
        CancellationToken cancellationToken, EditorHandoff? editorHandoff = null, bool deferEditorOpen = false,
        InstanceApp? existingApp = null, bool convertMetadata = false, ScaffoldWorker? scaffoldWorker = null)
    {
        var project = Path.Combine(parent, package);
        if (Path.Exists(project))
            throw new IOException("The project folder already exists. Choose a new name or location.");
        var steps = new ProgressSteps(progress, (repoName is null ? 6 : 8) - (deferEditorOpen ? 1 : 0)
            - (existingApp is null ? 1 : 0) + (convertMetadata ? 1 : 0));
        steps.Next("Checking the project tools…");
        await EnsureTools(steps.Update, project: true, github: repoName is not null, cancellationToken: cancellationToken);
        await EnsureSdk(steps.Update, cancellationToken);
        GitHubAccount? account = null;
        if (repoName is not null)
        {
            steps.Next("Verifying your GitHub account…");
            account = await ConnectGitHub(steps.Update, cancellationToken);
        }
        var repository = account is not null ? $"{account.Login}/{repoName}" : null;
        if (repository is not null)
        {
            steps.Update($"Checking whether {repository} is available…");
            await CheckRepositoryAvailability(repository, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        CreateProjectDirectory(parent, project);
        FailureReport? conversionReport = null;
        try
        {
            if (existingApp is null)
            {
                steps.Next("Scaffolding the Fluent project…");
                if (scaffoldWorker is null)
                    await ScaffoldProject(project, name, package, scope, connection.Alias, cancellationToken);
                else
                    await ScaffoldProjectUsingWorker(project, name, package, scope, connection.Alias, scaffoldWorker, cancellationToken);
            }
            else
            {
                steps.Next("Downloading the app from ServiceNow…");
                await ImportProject(project, package, existingApp, connection.Alias, cancellationToken);
            }
            await using var instructions = Assembly.GetExecutingAssembly().GetManifestResourceStream("App-AGENTS.md")!;
            await using (var file = File.Create(Path.Combine(project, "AGENTS.md")))
                await instructions.CopyToAsync(file, cancellationToken);

            await brief.Save(project, cancellationToken);
            await InstallProjectDependencies(project, steps, cancellationToken, useRecipe: existingApp is null);
            // Deploy scripts are added after restoring dependencies so existing cache keys still match.
            await AddDeploymentCheck(project, connection.Alias, cancellationToken);
            // New base scaffolds have no app implementation to compile. Imported metadata still needs validation.
            if (existingApp is not null && convertMetadata)
                conversionReport = await BuildWithOptionalConversion(project, steps, cancellationToken);
            else if (existingApp is not null)
            {
                steps.Next("Building the imported app…");
                (await RunNpm(["run", "build"], project, cancellationToken: cancellationToken)).RequireSuccess("Building the app");
            }

            cancellationToken.ThrowIfCancellationRequested();
            steps.Next("Committing the project…");
            await RunGit(["init", "--initial-branch=main"], project);
            if (conversionReport is not null)
                await File.WriteAllTextAsync(Path.Combine(project, ".git", "fluent-import-report.txt"), conversionReport.Details, cancellationToken);
            if ((await ToolProcess.Run(Git!, ["config", "--get", "user.name"], project, ToolPath)).ExitCode != 0)
                await RunGit(["config", "--local", "user.name", account?.Login ?? "ServiceNow Fluent Starter"], project);
            if ((await ToolProcess.Run(Git!, ["config", "--get", "user.email"], project, ToolPath)).ExitCode != 0)
                await RunGit(["config", "--local", "user.email", account is null ? "starter@localhost" :
                    $"{account.Id}+{account.Login}@users.noreply.github.com"], project);
            await RunGit(["add", "--all"], project);
            await RunGit(["commit", "-m", existingApp is null ? "Scaffold ServiceNow Fluent app" : "Import existing ServiceNow app"], project);

            if (repository is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                steps.Next($"Creating private GitHub repo {repository}…");
                (await ToolProcess.Run(Gh!, ["repo", "create", repository, "--private", "--source=.", "--remote=origin", "--push"],
                    project, ToolPath, cancellationToken: cancellationToken)).RequireSuccess("Publishing the private repository");
            }
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException($"{error.Message}\n\nLocal project: {project}", error);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (deferEditorOpen)
            return $"Created {package}.";
        var result = OpenProject(project, package, destination, editorHandoff, steps.Next, imported: existingApp is not null);
        return conversionReport is null ? result : result +
            "\n\nFluent conversion failed. The SDK built the app using the original XML. See .git/fluent-import-report.txt for details.";
    }

    internal static async Task PrepareProjectDependencies(IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        var steps = new ProgressSteps(progress, 3);
        steps.Next("Checking Node.js and the ServiceNow SDK…");
        await EnsureTools(steps.Update, project: false, cancellationToken: cancellationToken);
        await EnsureSdk(steps.Update, cancellationToken);

        var staging = Path.Combine(Tools, $".dependency-setup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            steps.Next("Checking the pinned project dependency recipe…");
            await File.WriteAllTextAsync(Path.Combine(staging, "package.json"), DependencyRecipe.Manifest.ToJsonString(), cancellationToken);
            var cache = ProjectDependencyCache.ForProject(staging, Tools)
                ?? throw new InvalidOperationException("The bundled base manifest does not support dependency caching.");
            if (!cache.HasRequiredEntries())
            {
                await DownloadDependencies(steps.Update, cancellationToken);
            }
            if (!cache.HasRequiredEntries())
            {
                steps.Update("Installing locked dependencies for new projects…");
                if (!await DependencyRecipe.WriteLock(staging, cancellationToken))
                    throw new InvalidDataException("The bundled dependency recipe could not be applied.");
                await InstallWithNpm(staging, cancellationToken, frozen: true);
                steps.Update("Saving dependencies for new projects…");
                await Task.Run(() => cache.Save(cancellationToken), cancellationToken);
            }
            steps.Next("Preparing dependencies for the next project…");
            if (!await cache.Prepare(cancellationToken))
                throw new InvalidDataException("The dependency cache could not be prepared.");
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static async Task<bool> PrepareAvailableDependencies(CancellationToken cancellationToken, Action<int>? reportProgress = null)
    {
        // Background preparation uses existing local files only: no SDK initialization, npm, or network.
        var cache = ProjectDependencyCache.ForRecipe(Tools);
        return cache.HasRequiredEntries() && await cache.Prepare(cancellationToken, reportProgress);
    }

    internal static ScaffoldWorker CreateScaffoldWorker()
    {
        using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("scaffold-project.cjs")!;
        using var reader = new StreamReader(source);
        return new(Node, SdkEntry, SdkVersion, Tools, reader.ReadToEnd(), ToolPath);
    }

    internal static async Task<bool> WarmAvailableScaffold(ScaffoldWorker worker, CancellationToken cancellationToken)
    {
        if (!NodePresent || !File.Exists(SdkEntry)) return false;
        await worker.Warm(cancellationToken);
        return true;
    }

    private static async Task ScaffoldProjectUsingWorker(string project, string name, string package, string scope,
        string authAlias, ScaffoldWorker worker, CancellationToken cancellationToken)
    {
        await worker.Create(project, name, package, scope, cancellationToken);
        await PinProjectDependencies(project, authAlias, cancellationToken);
    }

    private static async Task<bool> DownloadDependencies(Action<string> report, CancellationToken cancellationToken)
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version!;
        using var client = ReleaseUpdater.CreateClient(version);
        try { return await new DependencyArtifact(client, Tools, version).Stage(report, cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            var failure = new FailureReport("Download pinned project dependencies", "Verify release dependency asset", error);
            System.Diagnostics.Trace.TraceWarning(failure.Summary);
            report("Prebuilt dependencies unavailable. Installing the locked dependency graph…");
            return false;
        }
    }

    private static readonly JsonSerializerOptions ManifestFormat = new() { WriteIndented = true };

    private static async Task ScaffoldProject(string project, string name, string package, string scope,
        string? authAlias = null, CancellationToken cancellationToken = default)
    {
        await using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("scaffold-project.cjs")!;
        using var reader = new StreamReader(source);
        var script = await reader.ReadToEndAsync(cancellationToken);
        (await ToolProcess.Run(Node, ["--eval", script, SdkEntry, name, package, scope, SdkVersion],
            project, ToolPath, cancellationToken: cancellationToken)).RequireSuccess("Scaffolding the app");
        await PinProjectDependencies(project, authAlias, cancellationToken);
    }

    private static async Task PinProjectDependencies(string project, string? authAlias, CancellationToken cancellationToken)
    {
        var manifestPath = Path.Combine(project, "package.json");
        if (JsonNode.Parse(await File.ReadAllTextAsync(manifestPath, cancellationToken)) is not JsonObject manifest)
            throw new InvalidDataException("The ServiceNow SDK did not generate a valid package.json.");

        var dependencies = ManifestSection(manifest, "devDependencies");
        dependencies["@servicenow/sdk"] = SdkVersion;
        // Match npm's dependency ordering so existing dependency archives keep their cache key.
        manifest["devDependencies"] = new JsonObject(dependencies.OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => KeyValuePair.Create(item.Key, item.Value?.DeepClone())));
        ManifestSection(manifest, "engines")["node"] = NodeVersion;
        if (authAlias is not null)
            ManifestSection(manifest, "scripts")["deploy:dev"] = $"npm run build && now-sdk install --auth {authAlias}";
        DependencyRecipe.ApplyReviewedOverrides(manifest);
        await File.WriteAllTextAsync(manifestPath, manifest.ToJsonString(ManifestFormat) + "\n", cancellationToken);
    }

    private static async Task AddDeploymentCheck(string project, string authAlias, CancellationToken cancellationToken)
    {
        const string scriptPath = "scripts/verify-deploy.mjs";
        const string install = "npm run build && node " + scriptPath + " && now-sdk install";
        Directory.CreateDirectory(Path.Combine(project, "scripts"));
        await using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("verify-deploy.mjs")!;
        await using (var target = File.Create(Path.Combine(project, scriptPath)))
            await source.CopyToAsync(target, cancellationToken);

        var manifestPath = Path.Combine(project, "package.json");
        var manifest = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath, cancellationToken))!.AsObject();
        var scripts = ManifestSection(manifest, "scripts");
        scripts["deploy"] = install;
        scripts["deploy:dev"] = $"{install} --auth {authAlias}";
        await File.WriteAllTextAsync(manifestPath, manifest.ToJsonString(ManifestFormat) + "\n", cancellationToken);
    }

    private static JsonObject ManifestSection(JsonObject manifest, string name)
    {
        if (manifest[name] is JsonObject existing)
            return existing;
        var section = new JsonObject();
        manifest[name] = section;
        return section;
    }

    private static async Task InstallProjectDependencies(string project, ProgressSteps steps, CancellationToken cancellationToken,
        bool useRecipe = true)
    {
        steps.Next("Checking for cached project dependencies…");
        await RestoreOrInstallDependencies(project, steps.Update, cancellationToken, useRecipe);
    }

    private static async Task RestoreOrInstallDependencies(string project, Action<string> status, CancellationToken cancellationToken,
        bool useRecipe = true)
    {
        var cache = ProjectDependencyCache.ForProject(project, Tools, useRecipe);
        if (cache is { UsesFrozenRecipe: true, IsAvailable: false })
            await DownloadDependencies(status, cancellationToken);
        if (cache is { IsAvailable: true })
        {
            status("Restoring project dependencies from the local cache…");
            if (await Task.Run(() => cache.TryRestore(cancellationToken,
                percent => status($"Restoring project dependencies from the local cache… {percent}%")), cancellationToken))
                return;
        }

        var frozen = cache?.UsesFrozenRecipe == true && await DependencyRecipe.WriteLock(project, cancellationToken);
        status(frozen ? "Installing locked project dependencies. A fresh install may take a minute."
            : "Installing project dependencies. A fresh install may take a minute.");
        await InstallWithNpm(project, cancellationToken, frozen);
        if (cache is not null)
        {
            status("Caching dependencies for future projects…");
            try { await Task.Run(() => cache.Save(cancellationToken), cancellationToken); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
    }

    private static async Task InstallWithNpm(string project, CancellationToken cancellationToken, bool frozen = false)
    {
        var command = frozen ? "ci" : "install";
        var result = await RunNpm(frozen ? [command, "--prefer-offline", "--no-fund", "--include=dev"]
            : [command, "--prefer-offline", "--no-fund"], project, cancellationToken: cancellationToken);
        if (result.ExitCode != 0 && result.Error.Contains("ETARGET", StringComparison.Ordinal))
            result = await RunNpm(frozen ? [command, "--prefer-online", "--no-fund", "--include=dev"]
                : [command, "--prefer-online", "--no-fund"], project, cancellationToken: cancellationToken);
        result.RequireSuccess("Installing dependencies");
    }


    internal static IEnumerable<ProjectDestination> AvailableDestinations()
    {
        if (FindEditor(ProjectDestination.VsCode) is not null)
            yield return ProjectDestination.VsCode;
        if (FindEditor(ProjectDestination.Antigravity) is not null)
            yield return ProjectDestination.Antigravity;
        yield return ProjectDestination.Folder;
    }

    internal static string DestinationName(ProjectDestination destination) => destination switch
    {
        ProjectDestination.VsCode => "VS Code",
        ProjectDestination.Antigravity => "Antigravity IDE",
        _ => "Project folder"
    };

    internal static string? FindEditor(ProjectDestination destination) => destination switch
    {
        ProjectDestination.VsCode => Code,
        ProjectDestination.Antigravity => FindAntigravity(),
        _ => null
    };

    internal static string OpenProject(string project, string package, ProjectDestination destination,
        EditorHandoff? editorHandoff, Action<string> report, string? fileToOpen = null, bool imported = false)
    {
        var completed = imported ? "Imported" : "Created";
        try
        {
            if (editorHandoff?.Editor == destination)
            {
                report("Preparing to open the project in the current editor window…");
                File.WriteAllText(editorHandoff.ResultFile, project);
                if (fileToOpen is not null)
                {
                    var handoff = editorHandoff.ResultFile + ".preview";
                    var temporary = handoff + ".tmp";
                    File.WriteAllText(temporary, JsonSerializer.Serialize(new { project, preview = fileToOpen }));
                    File.Move(temporary, handoff, overwrite: true);
                    return $"{completed} {package}. Opening the project in this {DestinationName(destination)} window.";
                }
                return $"{completed} {package}. Close the wizard to open it in this {DestinationName(destination)} window.";
            }
            var editor = FindEditor(destination);
            var editorName = DestinationName(destination);
            if (editor is null)
            {
                report("Opening the project folder…");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(project) { UseShellExecute = true })?.Dispose();
                return destination == ProjectDestination.Folder
                    ? $"{completed} {package} and opened its folder."
                    : $"{completed} {package} and opened its folder. {editorName} was unavailable.";
            }

            report($"Opening the project in {editorName}…");
            var start = new System.Diagnostics.ProcessStartInfo(editor) { UseShellExecute = false };
            start.ArgumentList.Add(project);
            if (fileToOpen is not null)
                start.ArgumentList.Add(fileToOpen);
            start.Environment["PATH"] = ToolPath + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
            System.Diagnostics.Process.Start(start)?.Dispose();
            return $"{completed} {package} and opened it in {editorName}.";
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"The project was created, but could not be opened.\n\nLocal project: {project}", error);
        }
    }

    private static void CreateProjectDirectory(string parent, string project)
    {
        // Create the destination exclusively, even if two wizards are using the same name.
        var staging = Path.Combine(parent, ".fluent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            Directory.Move(staging, project);
        }
        catch (IOException) when (Path.Exists(project))
        {
            throw new IOException("The project folder already exists. Choose a new name or location.");
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging);
        }
    }

    private static async Task CheckRepositoryAvailability(string repository, CancellationToken cancellationToken)
    {
        // The authenticated owner's repository is visible to the same CLI that will publish it.
        var result = await ToolProcess.Run(Gh!, ["api", "--hostname", "github.com", "--include", $"repos/{repository}"], toolPath: ToolPath, cancellationToken: cancellationToken);
        if (result.ExitCode == 0)
            throw new InvalidOperationException($"The GitHub repo {repository} is already in use. Choose another name.");
        var responseLine = result.Output.Split('\n', 2)[0].TrimEnd('\r');
        if (!MissingRepository().IsMatch(responseLine))
            result.RequireSuccess($"Checking whether {repository} is available");
    }

    private static async Task<GitHubAccount> ConnectGitHub(Action<string> status, CancellationToken cancellationToken)
    {
        string[] account = ["api", "--hostname", "github.com", "user", "--jq", "{login,id}"];
        var result = await ToolProcess.Run(Gh!, account, toolPath: ToolPath, cancellationToken: cancellationToken);
        if (result.ExitCode != 0)
        {
            status("Follow the GitHub sign-in instructions in the setup console and your browser.");
            (await ToolProcess.Run(Gh!, ["auth", "login", "--hostname", "github.com", "--git-protocol", "https", "--web"],
                toolPath: ToolPath, interactive: true, cancellationToken: cancellationToken)).RequireSuccess("GitHub sign-in");
            result = await ToolProcess.Run(Gh!, account, toolPath: ToolPath, cancellationToken: cancellationToken);
        }
        var user = JsonSerializer.Deserialize<GitHubAccount>(result.RequireSuccess("Verifying the GitHub account"), Json)
            ?? throw new InvalidOperationException("GitHub returned no account.");
        (await ToolProcess.Run(Gh!, ["auth", "setup-git", "--hostname", "github.com"], toolPath: ToolPath, cancellationToken: cancellationToken))
            .RequireSuccess("Configuring GitHub credentials for Git");
        return user;
    }

    private static async Task EnsureTools(Action<string> status, bool project, bool github = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Tools);
        var installers = new List<Func<CancellationToken, Task>>(3);
        if (!NodePresent)
        {
            installers.Add(async token =>
            {
                status($"Installing Node.js {NodeVersion}…");
                var name = $"node-v{NodeVersion}-win-x64.zip";
                var release = $"https://nodejs.org/dist/v{NodeVersion}";
                var checksums = await Http.GetStringAsync(release + "/SHASUMS256.txt", token);
                var checksum = checksums.Split('\n').Select(line => line.Trim().Split("  ", 2)).Single(entry => entry.Length == 2 && entry[1] == name)[0];
                await DownloadZip(release + "/" + name, checksum, Tools, token);
            });
        }
        if (project && Git is null)
        {
            installers.Add(async token =>
            {
                status("Installing Git…");
                await DownloadZip("https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.1/MinGit-2.56.1-64-bit.zip",
                    "4a92850b6e917da4fd010669b614b55dccf5b0ec333a534cc4be4700dfefdafd", MinGit, token);
            });
        }
        if (github && Gh is null)
        {
            installers.Add(async token =>
            {
                status("Installing GitHub CLI…");
                await DownloadZip("https://github.com/cli/cli/releases/download/v2.106.0/gh_2.106.0_windows_amd64.zip",
                    "d406f442ca0baa3d3e9c695e9cded1aa48e67dad3294b8947e5ab84f980b4844", GitHubDirectory, token);
            });
        }
        await ToolSetup.Run(cancellationToken, installers.ToArray());
        if (!NodePresent || (project && Git is null) || (github && Gh is null))
            throw new InvalidOperationException("Some tools could not be found after installation.");
    }

    private static async Task DownloadZip(string url, string sha256, string destination, CancellationToken cancellationToken = default)
    {
        var download = Path.Combine(Tools, Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await using (var remote = await Http.GetStreamAsync(url, cancellationToken))
            await using (var local = File.Create(download))
                await remote.CopyToAsync(local, cancellationToken);
            await using (var local = File.OpenRead(download))
            {
                if (!Convert.ToHexString(await SHA256.HashDataAsync(local, cancellationToken)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The download checksum did not match for {Path.GetFileName(url)}.");
            }
            await Task.Run(() => ZipFile.ExtractToDirectory(download, destination, overwriteFiles: true), cancellationToken);
        }
        finally
        {
            File.Delete(download);
        }
    }

    private static async Task EnsureSdk(Action<string> status, CancellationToken cancellationToken = default)
    {
        if (File.Exists(SdkEntry))
            return;

        status($"Installing ServiceNow SDK {SdkVersion}. This may take a minute on first use.");
        var staging = Path.Combine(Tools, $".sdk-install-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            // Use the same reviewed manifest, overrides, lock and verified cache
            // as new projects. A new recipe gets a new tool directory, so an old
            // vendor graph cannot silently satisfy the patched SDK requirement.
            var manifest = DependencyRecipe.Manifest;
            manifest["name"] = "fluent-starter-toolchain";
            await File.WriteAllTextAsync(Path.Combine(staging, "package.json"), manifest.ToJsonString(), timeout.Token);
            await RestoreOrInstallDependencies(staging, status, timeout.Token);
            var version = (await ToolProcess.Run(Node, [SdkEntryIn(staging), "--version"], staging, ToolPath, cancellationToken: timeout.Token))
                .RequireSuccess("Verifying the installed ServiceNow SDK").Trim();
            if (version != SdkVersion) throw new InvalidDataException("The installed SDK does not match the pinned version.");

            try { Directory.Move(staging, SdkDirectory); }
            catch (IOException) when (File.Exists(SdkEntry)) { } // Another wizard finished setup first.
        }
        catch (OperationCanceledException error) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("ServiceNow SDK installation timed out. Check your npm registry connection, then try again.", error);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                try { Directory.Delete(staging, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static string SdkEntryIn(string folder) =>
        Path.Combine(folder, "node_modules", "@servicenow", "sdk", "bin", "index.js");

    private static Task<ToolProcess.Result> Sdk(string[] arguments, string? directory = null, bool interactive = false,
        CancellationToken cancellationToken = default) =>
        ToolProcess.Run(Node, [SdkEntry, .. arguments], directory, ToolPath, interactive, cancellationToken);

    private static Task<ToolProcess.Result> RunNpm(string[] arguments, string? directory = null, bool interactive = false,
        CancellationToken cancellationToken = default) =>
        ToolProcess.Run(Node, [Npm, .. arguments], directory, ToolPath, interactive, cancellationToken);

    private static async Task RunGit(string[] arguments, string directory) =>
        (await ToolProcess.Run(Git!, arguments, directory, ToolPath)).RequireSuccess($"Git {arguments[0]}");

    private static string? Find(params string[] paths) => paths.FirstOrDefault(File.Exists);

    private static string? FindAntigravity()
    {
        string[] executableNames = ["Antigravity IDE.exe", "Antigravity.exe", "AntigravityIDE.exe"];
        string[] directoryNames = ["Antigravity IDE", "antigravity-ide", "Antigravity", "Google Antigravity IDE", "Google Antigravity"];
        foreach (var executable in executableNames)
        {
            var registered = FindRegisteredApplication(executable);
            if (registered is not null)
                return registered;
            foreach (var directory in directoryNames)
            {
                var candidate = Find(Path.Combine(LocalData, "Programs", directory, executable), SystemProgram(directory, executable));
                if (candidate is not null)
                    return candidate;
            }
        }
        return null;
    }

    private static string? FindRegisteredApplication(string executable)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\App Paths\{executable}");
                if (key?.GetValue(null) is string path && File.Exists(path))
                    return path;
            }
            catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Continue with the other hive or a standard installation directory.
            }
        }
        return null;
    }

    private sealed class ProgressSteps(IProgress<OperationProgress>? progress, int total)
    {
        private int step;

        internal void Next(string message)
        {
            step++;
            Update(message);
        }

        internal void Update(string message) => progress?.Report(new OperationProgress(step, total, message));
    }
    private static string SystemProgram(params string[] parts) =>
        Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), .. parts]);

    [GeneratedRegex(@"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstancePattern();
    [GeneratedRegex(@"(?im)^\s*\*?\[(?<alias>[a-z0-9_-]+)\]\s*\r?\n\s*host\s*=\s*(?<host>\S+)")]
    private static partial Regex AliasListing();
    [GeneratedRegex(@"^[a-zA-Z0-9_-]+$")]
    private static partial Regex AliasPattern();
    [GeneratedRegex(@"^[a-z0-9]{1,13}$")]
    private static partial Regex KeyPattern();
    [GeneratedRegex(@"^x_[a-z0-9]{1,13}_$")]
    private static partial Regex PrefixPattern();
    [GeneratedRegex(@"\AHTTP/\S+ 404(?: |\z)")]
    private static partial Regex MissingRepository();
    [GeneratedRegex(@"\ATable API request failed:\s+([0-9]{3})\b")]
    private static partial Regex TableApiStatus();
}
