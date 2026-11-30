using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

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
    private const string NodeVersion = "24.22.3";
    private const string SdkVersion = "4.14.3";
    internal static string LocalData { get; } = Environment.GetEnvironmentVariable("LOCALAPPDATA")
        ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Tools { get; } = Path.Combine(LocalData, "ServiceNowFluentTools");
    private static readonly string ConnectionFile = Path.Combine(Tools, "connection.json");
    private static readonly string NodeDirectory = Path.Combine(Tools, $"node-v{NodeVersion}-win-x64");
    private static readonly string Node = Path.Combine(NodeDirectory, "node.exe");
    private static readonly string Npm = Path.Combine(NodeDirectory, "node_modules", "npm", "bin", "npm-cli.js");
    private static readonly string SdkDirectory = Path.Combine(Tools, $"sdk-{SdkVersion}");
    private static readonly string SdkEntry = SdkEntryIn(SdkDirectory);
    private static readonly string MinGit = Path.Combine(Tools, "MinGit-2.56.1");
    private static readonly string GitHubDirectory = Path.Combine(Tools, "gh_2.106.0_windows_amd64");
    private static readonly string UserCode = Path.Combine(LocalData, "Programs", "Microsoft VS Code", "Code.exe");
    private static string? Git => Find(Path.Combine(MinGit, "cmd", "git.exe"),
        Path.Combine(LocalData, "Programs", "Git", "cmd", "git.exe"), SystemProgram("Git", "cmd", "git.exe"));
    private static string? Gh => Find(Path.Combine(GitHubDirectory, "bin", "gh.exe"), SystemProgram("GitHub CLI", "gh.exe"));
    private static string? Code => Find(UserCode, SystemProgram("Microsoft VS Code", "Code.exe"));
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
        var aliases = result.RequireSuccess("Reading saved ServiceNow accounts");
        return AliasListing().Matches(aliases)
            .Select(match => (Instance: NormalizeInstance(match.Groups["host"].Value), Alias: match.Groups["alias"].Value))
            .Where(match => match.Instance is not null)
            .Select(match => new SavedInstance(match.Instance!, match.Alias))
            .ToArray();
    }

    internal static async Task<Connection> Configure(string instance, string? preferredAlias, IProgress<string> status,
        Func<string[], Task<string?>> chooseKey)
    {
        await EnsureTools(status, project: false);
        await EnsureSdk(status);
        var host = $"https://{instance}{InstanceSuffix}";
        status.Report("Reading saved ServiceNow accounts...");
        SavedInstance[] aliases;
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
        {
            try { aliases = await ListInstances(timeout.Token); }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                throw new TimeoutException("Reading the saved ServiceNow accounts timed out. Try again.");
            }
        }
        var saved = aliases.FirstOrDefault(match => match.Instance == instance &&
            (preferredAlias is null || match.Alias.Equals(preferredAlias, StringComparison.OrdinalIgnoreCase)));
        var alias = saved?.Alias ?? $"fluent-{instance}";
        if (saved is null && aliases.Any(match => match.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase)))
            alias += "-" + Guid.NewGuid().ToString("N")[..8];

        status.Report("Checking ServiceNow access and looking up your scope prefix...");
        string[] query = ["query", "sys_properties", "--auth", alias, "--query", "name=sn_appauthor.all_company_keys",
            "--fields", "value", "--limit", "1", "--output", "json"];
        var result = saved is null ? null : await Sdk(query);
        if (result is null || result.ExitCode != 0)
        {
            status.Report("Sign in to ServiceNow in your browser. Paste the authorization code in the setup console.");
            (await Sdk(["auth", "--add", host, "--alias", alias, "--type", "oauth"], interactive: true))
                .RequireSuccess("ServiceNow sign-in");
            result = await Sdk(query);
        }
        using var response = JsonDocument.Parse(result.RequireSuccess("Reading the ServiceNow company key"));
        var value = response.RootElement.GetProperty("records").EnumerateArray().FirstOrDefault();
        var keys = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("value", out var raw)
            ? Regex.Split(raw.GetString() ?? "", @"[,;\s]+").Where(key => KeyPattern().IsMatch(key)).Distinct().ToArray()
            : [];
        var key = keys.Length == 1 ? keys[0] : await chooseKey(keys);
        if (key is null || !KeyPattern().IsMatch(key) || (keys.Length > 0 && !keys.Contains(key)))
            throw new InvalidOperationException("Choose a valid ServiceNow company key to continue.");

        var connection = new Connection(instance, alias, $"x_{key}_");
        await File.WriteAllTextAsync(ConnectionFile, JsonSerializer.Serialize(connection));
        return connection;
    }

    internal static async Task CreateProject(string name, string package, string scope, string parent,
        Connection connection, string? repoName, IProgress<string> status)
    {
        var project = Path.Combine(parent, package);
        if (Path.Exists(project))
            throw new IOException("The project folder already exists. Choose a new name or location.");
        await EnsureTools(status, project: true, github: repoName is not null);
        await EnsureSdk(status);
        var account = repoName is null ? null : await ConnectGitHub(status);
        var repository = account is not null ? $"{account.Login}/{repoName}" : null;
        if (repository is not null)
        {
            status.Report($"Checking whether {repository} is available...");
            await CheckRepositoryAvailability(repository);
        }
        CreateProjectDirectory(parent, project);
        try
        {
            status.Report("Scaffolding the Fluent project...");
            (await Sdk(["init", "--app-name", name, "--package-name", package, "--scope-name", scope, "--template", "base"], project))
                .RequireSuccess("Scaffolding the app");
            (await RunNpm(["pkg", "set", $"devDependencies.@servicenow/sdk={SdkVersion}", $"engines.node={NodeVersion}",
                $"scripts.deploy:dev=now-sdk install --auth {connection.Alias}"], project)).RequireSuccess("Configuring the project");
            await using var instructions = Assembly.GetExecutingAssembly().GetManifestResourceStream("App-AGENTS.md")!;
            await using (var file = File.Create(Path.Combine(project, "AGENTS.md")))
                await instructions.CopyToAsync(file);

            status.Report("Installing dependencies and building the app...");
            (await RunNpm(["install", "--prefer-online", "--no-fund"], project)).RequireSuccess("Installing dependencies");
            (await RunNpm(["run", "build"], project)).RequireSuccess("Building the app");

            status.Report("Committing the project...");
            await RunGit(["init", "--initial-branch=main"], project);
            if ((await ToolProcess.Run(Git!, ["config", "--get", "user.name"], project, ToolPath)).ExitCode != 0)
                await RunGit(["config", "--local", "user.name", account?.Login ?? "ServiceNow Fluent Starter"], project);
            if ((await ToolProcess.Run(Git!, ["config", "--get", "user.email"], project, ToolPath)).ExitCode != 0)
                await RunGit(["config", "--local", "user.email", account is null ? "starter@localhost" :
                    $"{account.Id}+{account.Login}@users.noreply.github.com"], project);
            await RunGit(["add", "--all"], project);
            await RunGit(["commit", "-m", "Scaffold ServiceNow Fluent app"], project);

            if (repository is not null)
            {
                status.Report($"Creating private GitHub repo {repository}...");
                (await ToolProcess.Run(Gh!, ["repo", "create", repository, "--private", "--source=.", "--remote=origin", "--push"],
                    project, ToolPath)).RequireSuccess("Publishing the private repository");
            }
        }
        catch (Exception error)
        {
            throw new InvalidOperationException($"{error.Message}\n\nLocal project: {project}", error);
        }

        status.Report("Opening the project in VS Code...");
        var editor = new System.Diagnostics.ProcessStartInfo(Code!) { UseShellExecute = false };
        editor.ArgumentList.Add(project);
        editor.Environment["PATH"] = ToolPath + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        System.Diagnostics.Process.Start(editor)?.Dispose();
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

    private static async Task CheckRepositoryAvailability(string repository)
    {
        // The authenticated owner's repository is visible to the same CLI that will publish it.
        var result = await ToolProcess.Run(Gh!, ["api", "--hostname", "github.com", "--include", $"repos/{repository}"], toolPath: ToolPath);
        if (result.ExitCode == 0)
            throw new InvalidOperationException($"The GitHub repo {repository} is already in use. Choose another name.");
        var responseLine = result.Output.Split('\n', 2)[0].TrimEnd('\r');
        if (!MissingRepository().IsMatch(responseLine))
            result.RequireSuccess($"Checking whether {repository} is available");
    }

    private static async Task<GitHubAccount> ConnectGitHub(IProgress<string> status)
    {
        string[] account = ["api", "--hostname", "github.com", "user", "--jq", "{login,id}"];
        var result = await ToolProcess.Run(Gh!, account, toolPath: ToolPath);
        if (result.ExitCode != 0)
        {
            status.Report("Follow the GitHub sign-in instructions in the setup console and your browser.");
            (await ToolProcess.Run(Gh!, ["auth", "login", "--hostname", "github.com", "--git-protocol", "https", "--web"],
                toolPath: ToolPath, interactive: true)).RequireSuccess("GitHub sign-in");
            result = await ToolProcess.Run(Gh!, account, toolPath: ToolPath);
        }
        var user = JsonSerializer.Deserialize<GitHubAccount>(result.RequireSuccess("Verifying the GitHub account"), Json)
            ?? throw new InvalidOperationException("GitHub returned no account.");
        (await ToolProcess.Run(Gh!, ["auth", "setup-git", "--hostname", "github.com"], toolPath: ToolPath))
            .RequireSuccess("Configuring GitHub credentials for Git");
        return user;
    }

    private static async Task EnsureTools(IProgress<string> status, bool project, bool github = false)
    {
        Directory.CreateDirectory(Tools);
        if (!NodePresent)
        {
            status.Report($"Installing Node.js {NodeVersion}...");
            var name = $"node-v{NodeVersion}-win-x64.zip";
            var release = $"https://nodejs.org/dist/v{NodeVersion}";
            var checksums = await Http.GetStringAsync(release + "/SHASUMS256.txt");
            var checksum = checksums.Split('\n').Select(line => line.Trim().Split("  ", 2)).Single(entry => entry.Length == 2 && entry[1] == name)[0];
            await DownloadZip(release + "/" + name, checksum, Tools);
        }
        if (project && Git is null)
        {
            status.Report("Installing Git...");
            await DownloadZip("https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.1/MinGit-2.56.1-64-bit.zip",
                "4a92850b6e917da4fd010669b614b55dccf5b0ec333a534cc4be4700dfefdafd", MinGit);
        }
        if (github && Gh is null)
        {
            status.Report("Installing GitHub CLI...");
            await DownloadZip("https://github.com/cli/cli/releases/download/v2.106.0/gh_2.106.0_windows_amd64.zip",
                "d406f442ca0baa3d3e9c695e9cded1aa48e67dad3294b8947e5ab84f980b4844", GitHubDirectory);
        }
        if (project && Code is null)
        {
            status.Report("Installing VS Code...");
            var winget = Path.Combine(LocalData, "Microsoft", "WindowsApps", "winget.exe");
            (await ToolProcess.Run(File.Exists(winget) ? winget : "winget.exe",
                ["install", "--id", "Microsoft.VisualStudioCode", "--exact", "--scope", "user", "--silent",
                    "--accept-package-agreements", "--accept-source-agreements"])).RequireSuccess("Installing VS Code");
        }
        if (!NodePresent || (project && (Git is null || Code is null)) || (github && Gh is null))
            throw new InvalidOperationException("Some tools could not be found after installation.");
    }

    private static async Task DownloadZip(string url, string sha256, string destination)
    {
        var download = Path.Combine(Tools, Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await using (var remote = await Http.GetStreamAsync(url))
            await using (var local = File.Create(download))
                await remote.CopyToAsync(local);
            await using (var local = File.OpenRead(download))
            {
                if (!Convert.ToHexString(await SHA256.HashDataAsync(local)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The download checksum did not match for {Path.GetFileName(url)}.");
            }
            await Task.Run(() => ZipFile.ExtractToDirectory(download, destination, overwriteFiles: true));
        }
        finally
        {
            File.Delete(download);
        }
    }

    private static async Task EnsureSdk(IProgress<string> status)
    {
        if (File.Exists(SdkEntry))
            return;

        status.Report($"Installing ServiceNow SDK {SdkVersion}. This may take a minute on first use.");
        var staging = Path.Combine(Tools, $".sdk-install-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try
        {
            var manifest = new
            {
                name = "fluent-starter-toolchain",
                @private = true,
                dependencies = new Dictionary<string, string> { ["@servicenow/sdk"] = SdkVersion }
            };
            await File.WriteAllTextAsync(Path.Combine(staging, "package.json"), JsonSerializer.Serialize(manifest), timeout.Token);
            var result = await RunNpm(["install", "--prefer-online", "--no-fund"], staging, cancellationToken: timeout.Token);
            if (result.ExitCode != 0 && result.Error.Contains("ETARGET", StringComparison.Ordinal))
                throw new InvalidOperationException($"The configured npm registry could not find ServiceNow SDK {SdkVersion}. Check that the registry has this version, then try again.");
            result.RequireSuccess("Installing the ServiceNow SDK");
            (await ToolProcess.Run(Node, [SdkEntryIn(staging), "--version"], staging, ToolPath, cancellationToken: timeout.Token))
                .RequireSuccess("Verifying the installed ServiceNow SDK");

            try { Directory.Move(staging, SdkDirectory); }
            catch (IOException) when (File.Exists(SdkEntry)) { } // Another wizard finished setup first.
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException("ServiceNow SDK installation timed out. Check your npm registry connection, then try again.");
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
}
