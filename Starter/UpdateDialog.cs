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
    private readonly Button restart = new() { Text = "Update and Restart App", AutoSize = true, DialogResult = DialogResult.OK, Visible = false };
    private readonly Button details = new() { Text = "Error details", AutoSize = true, Visible = false };
    private bool complete;

    internal UpdateDialog(Version installedVersion, bool applying = false)
    {
        Text = applying ? $"Installing ServiceNow Fluent Starter v{installedVersion}" : $"ServiceNow Fluent Starter v{installedVersion} updates";
        StartPosition = applying ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        ClientSize = new Size(468, applying ? 102 : 140);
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
            CancelButton = close;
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

    internal void Finish(ReleaseUpdater.Update? update)
    {
        complete = true;
        bar.Hide();
        status.Text = update is null
            ? "You're up to date."
            : $"Version {update.Version} is ready. Update and restart the app now, or close the starter to update later.";
        if (update is not null)
        {
            restart.Show();
            AcceptButton = restart;
        }
    }

    internal void Fail(Exception error)
    {
        complete = true;
        bar.Hide();
        var report = new FailureReport("Check for updates", status.Text, error);
        status.Text = "The update check could not finish. Close this window and try again.";
        details.Click += (_, _) => FailureDialog.Show(this, report);
        details.Show();
    }
}
