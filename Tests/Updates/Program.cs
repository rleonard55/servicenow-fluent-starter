using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

internal static class Program
{
    internal static readonly Assembly App = Assembly.Load("ServiceNowFluent");
    internal const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    [STAThread]
    private static int Main()
    {
        var failures = 0;
        using var pump = new Control();
        _ = pump.Handle;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        pump.BeginInvoke((Action)(async () =>
        {
            foreach (var (name, run) in new (string, Func<Task>)[]
            {
                ("manual availability check does not download or change cached files", CheckOnly),
                ("manual check reports up to date without downloading", UpToDate),
                ("manual check rejects invalid release metadata", InvalidMetadata),
                ("automatic staging still downloads and applies on exit without restart", Automatic),
                ("manual check alone never schedules apply or restart", ManualDoesNotApply),
                ("confirmed preparation requires verified download and explicit restart selection", Confirmed),
                ("declining a manual check leaves automatic staging intact", DeclineDuringAutomatic),
                ("failed automatic staging can recover through a confirmed manual download", AutomaticFailure),
                ("manual download cancellation leaves no installer or apply selection", CancelDownload),
                ("manual cancellation during transfer removes the partial installer", CancelActiveDownload),
                ("manual download rejects checksum mismatch", WrongDigest),
                ("a newer manually selected release is not replaced by an older automatic result", NewerManual),
                ("a replaced asset at the same version is verified against fresh metadata", ReplacedAsset),
                ("manual dialog asks before download and defaults to not now", OfferDialog),
                ("dialog reports no update and failures without offering apply", NoUpdateDialog),
                ("download dialog closes successfully only after verification", DownloadDialog)
            })
            {
                try { await run().WaitAsync(TimeSpan.FromSeconds(15)); Console.WriteLine("PASS " + name); }
                catch (Exception error) { failures++; Console.Error.WriteLine("FAIL " + name + ": " + error.GetBaseException().Message); }
            }
            Application.ExitThread();
        }));
        Application.Run();
        return failures == 0 ? 0 : 1;
    }

    private static async Task CheckOnly()
    {
        using var f = new Fixture();
        Directory.CreateDirectory(f.Cache);
        var saved = Path.Combine(f.Cache, "Install-ServiceNowFluent-0.0.0.exe");
        File.WriteAllText(saved, "existing cache");
        var available = await f.Check();
        Check(available is not null && Get<Version>(available, "Version") == f.Version, "Availability missing.");
        Check(f.Downloads == 0 && File.ReadAllText(saved) == "existing cache" && Directory.GetFiles(f.Cache).Length == 1,
            "Checking downloaded or modified cache files.");
    }
    private static async Task UpToDate()
    {
        using var f = new Fixture();
        Check(await f.Check(f.Version) is null && f.Downloads == 0 && !Directory.Exists(f.Cache), "No-update check had side effects.");
    }
    private static async Task InvalidMetadata()
    {
        foreach (var invalid in new[] { "draft", "prerelease", "digest", "url", "size" })
        {
            using var f = new Fixture { Invalid = invalid };
            try { await f.Check(); throw new Exception("Invalid metadata accepted: " + invalid); }
            catch (InvalidDataException) { }
            Check(f.Downloads == 0 && !Directory.Exists(f.Cache), "Invalid metadata initiated a download.");
        }
    }
    private static async Task Automatic()
    {
        using var f = new Fixture();
        var session = f.Session();
        Directory.CreateDirectory(f.Cache);
        var obsolete = Path.Combine(f.Cache, "Install-ServiceNowFluent-0.0.0.exe");
        File.WriteAllText(obsolete, "obsolete update");
        var staged = await Await(Call(session, "StartAutomatic"));
        Check(staged is not null && f.Downloads == 1 && File.Exists(Get<string>(staged, "Installer")), "Automatic staging changed.");
        Check(!File.Exists(obsolete), "Automatic staging no longer cleans applied installers.");
        Check(Get<object?>(session, "ReadyOnExit") == staged && !Get<bool>(session, "Restart"), "Automatic exit/restart policy changed.");
    }
    private static async Task ManualDoesNotApply()
    {
        using var f = new Fixture();
        var session = f.Session();
        Check(await Await(Call(session, "Check", f.Progress, CancellationToken.None)) is not null, "Manual check failed.");
        Check(f.Downloads == 0 && Get<object?>(session, "ReadyOnExit") is null && !Get<bool>(session, "Restart"), "Manual check scheduled application.");
    }
    private static async Task Confirmed()
    {
        using var f = new Fixture();
        var session = f.Session();
        var available = await Await(Call(session, "Check", f.Progress, CancellationToken.None));
        var ready = await Await(Call(session, "Prepare", available, f.Progress, CancellationToken.None));
        Check(ready is not null && f.Downloads == 1 && Get<object?>(session, "ReadyOnExit") is null, "Preparation applied an update.");
        Call(session, "ConfirmRestart", ready);
        Check(Get<object?>(session, "ReadyOnExit") == ready && Get<bool>(session, "Restart"), "Confirmed update is not selected for restart.");
    }
    private static async Task DeclineDuringAutomatic()
    {
        using var f = new Fixture { BlockDownload = true };
        var session = f.Session();
        var automatic = Await(Call(session, "StartAutomatic"));
        await f.DownloadEntered.Task;
        var available = await Await(Call(session, "Check", f.Progress, CancellationToken.None));
        using var cancel = new CancellationTokenSource();
        var manual = Await(Call(session, "Prepare", available, f.Progress, cancel.Token));
        cancel.Cancel();
        await Cancelled(manual);
        Check(!automatic.IsCompleted && f.Downloads == 1, "Manual cancellation cancelled or duplicated the automatic download.");
        f.DownloadGate.TrySetResult();
        var ready = await automatic;
        Check(Get<object?>(session, "ReadyOnExit") == ready && !Get<bool>(session, "Restart"), "Manual decline changed automatic exit policy.");
        await Await(Call(session, "Prepare", available, f.Progress, CancellationToken.None));
        Check(f.Downloads == 1, "Verified automatic installer was downloaded twice.");
    }
    private static async Task AutomaticFailure()
    {
        using var f = new Fixture { FailDownload = true };
        var session = f.Session();
        try { await Await(Call(session, "StartAutomatic")); throw new Exception("Automatic fixture unexpectedly succeeded."); }
        catch (HttpRequestException) { }
        f.FailDownload = false;
        var available = await Await(Call(session, "Check", f.Progress, CancellationToken.None));
        Check(await Await(Call(session, "Prepare", available, f.Progress, CancellationToken.None)) is not null, "Manual recovery failed.");
    }
    private static async Task CancelDownload()
    {
        using var f = new Fixture { BlockDownload = true };
        var session = f.Session();
        var available = await Await(Call(session, "Check", f.Progress, CancellationToken.None));
        using var cancel = new CancellationTokenSource();
        var download = Await(Call(session, "Prepare", available, f.Progress, cancel.Token));
        await f.DownloadEntered.Task;
        cancel.Cancel();
        await Cancelled(download);
        Check(Get<object?>(session, "ReadyOnExit") is null && !Get<bool>(session, "Restart"), "Cancelled download scheduled apply.");
        Check(!Directory.Exists(f.Cache) || !Directory.GetFiles(f.Cache).Any(), "Cancelled download left files.");
    }
    private static async Task WrongDigest()
    {
        using var f = new Fixture { WrongBody = true };
        var session = f.Session();
        var available = await Await(Call(session, "Check", f.Progress, CancellationToken.None));
        try { await Await(Call(session, "Prepare", available, f.Progress, CancellationToken.None)); throw new Exception("Wrong digest accepted."); }
        catch (InvalidDataException) { }
        Check(Get<object?>(session, "ReadyOnExit") is null && !Directory.GetFiles(f.Cache).Any(), "Invalid installer was published.");
    }
    private static async Task CancelActiveDownload()
    {
        using var f = new Fixture();
        var session = f.Session();
        var available = await f.Check();
        using var cancel = new CancellationTokenSource();
        var interrupted = false;
        var progress = Activator.CreateInstance(typeof(DirectProgress<>).MakeGenericType(App.GetType("ServiceNowFluent.UpdateProgress", true)!),
            (Action<object>)(value =>
            {
                if (Get<int?>(value, "Percent") is > 0)
                {
                    Check(Directory.GetFiles(f.Cache, "*.download").Length == 1, "Cancellation did not intersect the partial file.");
                    interrupted = true;
                    cancel.Cancel();
                }
            }))!;
        await Cancelled(Await(Call(session, "Prepare", available, progress, cancel.Token)));
        Check(interrupted && !Directory.GetFiles(f.Cache).Any() && Get<object?>(session, "ReadyOnExit") is null,
            "Cancellation left a partial installer or selected an update.");
    }
    private static async Task NewerManual()
    {
        using var f = new Fixture();
        var newerBody = f.Body;
        f.Body = File.ReadAllBytes(App.Location);
        var session = f.Session();
        var older = await Await(Call(session, "StartAutomatic"));
        f.Body = newerBody;
        var available = await Await(Call(session, "Check", f.Progress, CancellationToken.None));
        var ready = await Await(Call(session, "Prepare", available, f.Progress, CancellationToken.None));
        Check(ready is not null && Get<Version>(ready, "Version") == f.Version && ready != older, "Manual selection silently changed version.");
    }
    private static async Task ReplacedAsset()
    {
        using var f = new Fixture();
        var session = f.Session();
        var originalVersion = f.Version;
        await Await(Call(session, "StartAutomatic"));
        f.Body = (byte[])f.Body.Clone();
        f.Body[^1] ^= 1;
        Check(f.Version == originalVersion, "Replacement fixture changed the release version.");
        var available = await Await(Call(session, "Check", f.Progress, CancellationToken.None));
        var ready = await Await(Call(session, "Prepare", available, f.Progress, CancellationToken.None));
        Check(f.Downloads == 2 && SHA256.HashData(File.ReadAllBytes(Get<string>(ready!, "Installer"))).SequenceEqual(SHA256.HashData(f.Body)),
            "Automatic installer was reused against a different manual checksum.");
    }

    private static Form Dialog()
    {
        var form = (Form)Activator.CreateInstance(App.GetType("ServiceNowFluent.UpdateDialog", true)!, Fields, null, [new Version(1, 0, 0), false], null)!;
        form.ShowInTaskbar = false;
        form.Opacity = 0; // Logical visibility for button assertions; no visible test window.
        form.Show();
        return form;
    }
    private static T Control<T>(object form, string name) => (T)form.GetType().GetField(name, Fields)!.GetValue(form)!;
    private static async Task OfferDialog()
    {
        using var f = new Fixture();
        using var dialog = Dialog();
        var available = await f.Check();
        Call(dialog, "FinishCheck", available);
        var apply = Control<Button>(dialog, "restart");
        var close = Control<Button>(dialog, "close");
        Check(Control<Label>(dialog, "status").Text.Contains("available") && Control<Label>(dialog, "status").Text.Contains("restart"), "Availability question missing.");
        Check(apply.Visible && apply.Text == "Apply update and restart" && close.Text == "Not now", "Consent choices are missing.");
        Check(dialog.AcceptButton == close && dialog.CancelButton == close && f.Downloads == 0, "Dialog defaults to applying or downloads before consent.");
        close.PerformClick();
        Check(dialog.DialogResult == DialogResult.Cancel, "Not now consent result changed.");
    }
    private static Task NoUpdateDialog()
    {
        using var dialog = Dialog();
        Call(dialog, "FinishCheck", new object?[] { null });
        Check(Control<Label>(dialog, "status").Text == "You're up to date." && !Control<Button>(dialog, "restart").Visible, "No-update result offers apply.");
        Call(dialog, "Fail", new IOException("Synthetic check failure"));
        Check(!Control<Button>(dialog, "restart").Visible && Control<Button>(dialog, "details").Visible, "Failed check offers apply or hides diagnostics.");
        return Task.CompletedTask;
    }
    private static Task DownloadDialog()
    {
        using var dialog = Dialog();
        Call(dialog, "BeginDownload", new Version(2, 0, 0));
        Check(Control<ProgressBar>(dialog, "bar").Visible && Control<Button>(dialog, "close").Text == "Cancel"
            && !Control<Button>(dialog, "restart").Visible && dialog.DialogResult != DialogResult.OK, "Download skipped verification state.");
        Call(dialog, "FinishDownload");
        Check(dialog.DialogResult == DialogResult.OK, "Verified download did not finish the manual flow.");
        return Task.CompletedTask;
    }

    internal static object? Call(object target, string method, params object?[] values)
    {
        var member = target.GetType().GetMethod(method, Fields);
        Check(member is not null, "Missing separated update operation: " + method);
        return member!.Invoke(target, values);
    }
    internal static async Task<object?> Await(object? value)
    {
        var task = (Task)value!;
        await task;
        return task.GetType().GetProperty("Result")?.GetValue(task);
    }
    internal static T Get<T>(object target, string property) => (T)target.GetType().GetProperty(property, Fields)!.GetValue(target)!;
    internal static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static async Task Cancelled(Task task) { try { await task; throw new Exception("Cancellation ignored."); } catch (OperationCanceledException) { } }
}

internal sealed class DirectProgress<T>(Action<object> report) : IProgress<T>
{
    public void Report(T value) => report(value!);
}

internal sealed class Fixture : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "fluent-updates-" + Guid.NewGuid().ToString("N"));
    private readonly HttpClient http;
    internal readonly object Updater;
    internal readonly object Progress = Activator.CreateInstance(typeof(Progress<>).MakeGenericType(Program.App.GetType("ServiceNowFluent.UpdateProgress", true)!))!;
    internal byte[] Body = File.ReadAllBytes(Environment.ProcessPath!);
    internal string? Invalid;
    internal bool BlockDownload, FailDownload, WrongBody;
    internal int Downloads;
    internal readonly TaskCompletionSource DownloadEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal readonly TaskCompletionSource DownloadGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal string Cache => Path.Combine(root, "updates");
    internal Version Version
    {
        get
        {
            var binary = Path.Combine(root, "version-fixture.exe");
            File.WriteAllBytes(binary, Body);
            return (Version)Program.App.GetType("ServiceNowFluent.ReleaseUpdater", true)!.GetMethod("ReadVersion", Program.Fields)!.Invoke(null, [binary])!;
        }
    }
    internal Fixture()
    {
        Directory.CreateDirectory(root);
        http = new HttpClient(new Handler(Respond));
        Updater = Activator.CreateInstance(Program.App.GetType("ServiceNowFluent.ReleaseUpdater", true)!, Program.Fields, null, [http, Cache], null)!;
    }
    internal Task<object?> Check(Version? installed = null) => Program.Await(Program.Call(Updater, "Check", installed ?? new Version(0, 0, 0), Progress, CancellationToken.None));
    internal object Session()
    {
        var type = Program.App.GetType("ServiceNowFluent.UpdateSession");
        Program.Check(type is not null, "Missing separate automatic/manual update session.");
        return Activator.CreateInstance(type!, Program.Fields, null, [Updater, new Version(0, 0, 0), Progress, CancellationToken.None], null)!;
    }
    private async Task<HttpResponseMessage> Respond(HttpRequestMessage request, CancellationToken token)
    {
        if (request.RequestUri!.Host == "api.github.com")
        {
            var version = Version;
            var url = $"https://github.com/rleonard55/servicenow-fluent-starter/releases/download/v{version}/Install-ServiceNowFluent.exe";
            var metadata = new { tag_name = "v" + version, draft = Invalid == "draft", prerelease = Invalid == "prerelease",
                assets = new[] { new { name = "Install-ServiceNowFluent.exe", state = "uploaded", size = Invalid == "size" ? -1 : Body.Length,
                    digest = Invalid == "digest" ? "bad" : "sha256:" + Convert.ToHexString(SHA256.HashData(Body)),
                    browser_download_url = Invalid == "url" ? "https://example.invalid/install.exe" : url } } };
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(metadata)) };
        }
        Interlocked.Increment(ref Downloads);
        DownloadEntered.TrySetResult();
        if (BlockDownload) await DownloadGate.Task.WaitAsync(token);
        if (FailDownload) return new(HttpStatusCode.ServiceUnavailable);
        var bytes = (byte[])Body.Clone();
        if (WrongBody) bytes[^1] ^= 1;
        return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    }
    public void Dispose() { http.Dispose(); Directory.Delete(root, recursive: true); }
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => respond(request, token);
    }
}
