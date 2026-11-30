using System.Runtime.InteropServices;

namespace ServiceNowFluent;

internal static class FailureDialog
{
    internal static void Show(IWin32Window? owner, FailureReport report)
    {
        using var dialog = new Form
        {
            Text = "ServiceNow Fluent Starter — Error details",
            StartPosition = owner is null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent,
            ClientSize = new Size(665, 420),
            MinimumSize = new Size(490, 270),
            AutoScaleMode = AutoScaleMode.Dpi,
            Font = new Font("Segoe UI", 10),
            MaximizeBox = false,
            MinimizeBox = false
        };
        var summary = new Label { Text = report.Summary, Dock = DockStyle.Top, AutoSize = true, MaximumSize = new Size(630, 0) };
        var output = new TextBox
        {
            AccessibleName = "Diagnostic report",
            Text = report.Details,
            Multiline = true,
            ReadOnly = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 9)
        };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel, Height = 30 };
        var copy = new Button { Text = "Copy report", AutoSize = true, Height = 30 };
        var hint = new Label { Text = "Review the report before sharing.", AutoSize = true, Margin = new Padding(4, 8, 8, 0) };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(report.Details);
                hint.Text = "Report copied.";
            }
            catch (ExternalException)
            {
                output.Focus();
                output.SelectAll();
                hint.Text = "Clipboard busy. Press Ctrl+C to copy.";
            }
        };
        footer.Controls.AddRange([close, copy, hint]);
        dialog.Padding = new Padding(14);
        dialog.Controls.AddRange([output, footer, summary]);
        dialog.CancelButton = close;
        dialog.ActiveControl = copy;
        if (owner is null)
            dialog.ShowDialog();
        else
            dialog.ShowDialog(owner);
    }
}
