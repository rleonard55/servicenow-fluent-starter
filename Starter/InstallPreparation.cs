namespace ServiceNowFluent;

internal static class InstallPreparation
{
    internal static async Task PrepareQuietly(IProgress<OperationProgress>? progress = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try { await Workstation.PrepareProjectDependencies(progress, timeout.Token); }
        catch (Exception error)
        {
            var report = new FailureReport("Prepare project dependencies during installation", "Prepare dependency cache", error);
            System.Diagnostics.Trace.TraceWarning(report.Summary);
        }
    }

    internal static void Run(bool quiet)
    {
        if (quiet)
        {
            Task.Run(() => PrepareQuietly()).GetAwaiter().GetResult();
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        using var icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        using var dialog = new Form
        {
            Text = "ServiceNow Fluent Starter Setup",
            StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(488, 132),
            AutoScaleMode = AutoScaleMode.Dpi,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            Padding = new Padding(16),
            Font = new Font("Segoe UI", 10)
        };
        if (icon is not null)
            dialog.Icon = icon;
        var status = new Label { Text = "Preparing project dependencies…", Dock = DockStyle.Top, Height = 42 };
        var progress = new ProgressBar { Dock = DockStyle.Top, Height = 9, Maximum = 3, AccessibleName = "Completed dependency setup steps" };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 36, FlowDirection = FlowDirection.RightToLeft };
        var skip = new Button { Text = "Skip for now", AutoSize = true, Height = 29 };
        footer.Controls.Add(skip);
        dialog.Controls.AddRange([progress, status, footer]);
        dialog.CancelButton = skip;
        skip.DialogResult = DialogResult.None;

        using var skipped = new CancellationTokenSource();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, skipped.Token);
        var completed = false;
        void Skip()
        {
            skip.Enabled = false;
            status.Text = "Skipping dependency setup…";
            skipped.Cancel();
        }
        skip.Click += (_, _) => Skip();
        dialog.FormClosing += (_, eventArgs) =>
        {
            if (completed)
                return;
            eventArgs.Cancel = true;
            Skip();
        };
        dialog.Shown += async (_, _) =>
        {
            var lastStep = status.Text;
            var updates = new Progress<OperationProgress>(update =>
            {
                lastStep = update.Message;
                if (completed || skipped.IsCancellationRequested)
                    return;
                status.Text = update.Message;
                progress.Maximum = update.Total;
                progress.Value = update.Step - 1;
            });
            try
            {
                await Workstation.PrepareProjectDependencies(updates, cancellation.Token);
            }
            catch (OperationCanceledException) when (skipped.IsCancellationRequested) { }
            catch (Exception error)
            {
                var explanation = timeout.IsCancellationRequested ? "Dependency setup timed out." : "Dependency setup could not finish.";
                var report = new FailureReport("Prepare project dependencies during installation", lastStep,
                    new InvalidOperationException($"{explanation} The starter is installed and will retry when you create a project.", error));
                FailureDialog.Show(dialog, report);
            }
            finally
            {
                completed = true;
                dialog.Close();
            }
        };
        dialog.ShowDialog();
    }
}
