using System.ComponentModel;
using System.Diagnostics;

namespace ServiceNowFluent;

internal sealed partial class Wizard
{
    private async Task<string?> RequestServiceNowCode(Uri? authorizationUrl, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var dialog = new Form
        {
            Text = "Sign in to ServiceNow",
            ClientSize = new Size(510, 178),
            Font = Font,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            AutoScaleMode = AutoScaleMode.Dpi,
            ShowInTaskbar = false,
            MinimizeBox = false,
            MaximizeBox = false,
            Icon = Icon
        };
        var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        dialog.Controls.Add(host);
        var layout = BuildLayout(host, 4);
        layout.Padding = new Padding(16, 12, 16, 12);
        var instructions = new Label
        {
            Text = "Sign in in your browser. Copy the code from the ServiceNow page and paste it here.",
            AutoSize = true,
            MaximumSize = new Size(470, 0),
            Margin = new Padding(0, 0, 0, 6)
        };
        layout.Controls.Add(instructions);
        var code = new TextBox { UseSystemPasswordChar = true };
        layout.Controls.Add(Field("Authorization code", code));
        var submit = Button("Verify", primary: true);
        var cancel = Button("Cancel");
        var actions = Actions(submit, cancel);
        if (authorizationUrl is not null)
        {
            var reopen = Button("Open sign-in page");
            reopen.Click += (_, _) =>
            {
                try
                {
                    using var browser = Process.Start(new ProcessStartInfo(authorizationUrl.AbsoluteUri) { UseShellExecute = true });
                }
                catch (Win32Exception)
                {
                    instructions.Text = "Could not open the browser. Open the sign-in tab or cancel and start again.";
                }
            };
            actions.Controls.Add(reopen);
        }
        layout.Controls.Add(actions);
        dialog.AcceptButton = submit;
        dialog.CancelButton = cancel;
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? value = null;
        submit.Enabled = false;
        code.TextChanged += (_, _) =>
        {
            var text = code.Text.Trim();
            submit.Enabled = text.Length > 0 && text.All(character => character is >= '!' and <= '~')
                && !text.Contains("://", StringComparison.Ordinal);
        };
        submit.Click += (_, _) =>
        {
            value = code.Text.Trim();
            code.Clear();
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        dialog.FormClosed += (_, _) => completion.TrySetResult(value);
        dialog.Shown += (_, _) => code.Focus();
        dialog.Show(this);
        using var registration = token.Register(() =>
        {
            try { dialog.BeginInvoke((Action)dialog.Close); }
            catch (InvalidOperationException) { }
        });
        var enteredCode = await completion.Task;
        if (enteredCode is null && !token.IsCancellationRequested)
            RequestCancellation();
        return enteredCode;
    }
}
