namespace ServiceNowFluent;

internal sealed record UpdateProgress(string Message, int? Percent = null);

internal sealed class UpdateDialog : Form
{
    private readonly Label status = new() { Dock = DockStyle.Top, Height = 54, Text = "Checking GitHub for updates…" };
    private readonly ProgressBar bar = new()
    {
        Dock = DockStyle.Top, Height = 10, Maximum = 100, Style = ProgressBarStyle.Marquee, AccessibleName = "Update progress"
    };
    private readonly Button close = new() { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly Button restart = new() { Text = "Apply update and restart", AutoSize = true, DialogResult = DialogResult.OK, Visible = false };
    private readonly Button details = new() { Text = "Error details", AutoSize = true, Visible = false };
    private bool complete;
    private bool downloading;

    internal UpdateDialog(Version installedVersion, bool applying = false)
    {
        Text = applying ? $"Installing ServiceNow Fluent Starter v{installedVersion}" : $"ServiceNow Fluent Starter v{installedVersion} updates";
        StartPosition = applying ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        ClientSize = applying ? new Size(468, 102) : new Size(500, 188);
        if (!applying) status.Height = 96;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ControlBox = !applying;
        Padding = new Padding(16);
        Font = new Font("Segoe UI", 10);
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 34, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Visible = !applying
        };
        footer.Controls.AddRange([close, restart, details]);
        Controls.AddRange([bar, status, footer]);
        if (!applying)
        {
            CancelButton = close;
            AcceptButton = close;
        }
    }

    internal void Report(UpdateProgress update)
    {
        if (complete || IsDisposed)
            return;
        status.Text = update.Message;
        bar.Style = update.Percent.HasValue ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
        if (update.Percent is int percent)
            bar.Value = percent;
    }

    internal void FinishCheck(ReleaseUpdater.AvailableUpdate? update)
    {
        complete = true;
        bar.Hide();
        status.Text = update is null
            ? "You're up to date."
            : $"Version {update.Version} is available. Apply the update and restart the app now?\n\nAutomatic updates can still install when you close the app.";
        if (update is not null)
        {
            restart.Show();
            close.Text = "Not now";
        }
    }

    internal void BeginDownload(Version version)
    {
        complete = false;
        downloading = true;
        restart.Hide();
        close.Text = "Cancel";
        status.Text = $"Preparing the v{version} update…";
        bar.Style = ProgressBarStyle.Marquee;
        bar.Show();
    }

    internal void FinishDownload()
    {
        complete = true;
        DialogResult = DialogResult.OK;
        Close();
    }

    internal void Fail(Exception error)
    {
        complete = true;
        bar.Hide();
        restart.Hide();
        close.Text = "Close";
        var report = new FailureReport(downloading ? "Download update" : "Check for updates", status.Text, error);
        status.Text = downloading ? "The update download could not finish. Close this window and try again."
            : "The update check could not finish. Close this window and try again.";
        details.Click += (_, _) => FailureDialog.Show(this, report);
        details.Show();
    }
}
