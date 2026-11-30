namespace ServiceNowFluent;

internal sealed partial class Wizard
{
    private static readonly string[] DesignComponents =
    [
        "Catalog items", "Record producers", "Workspace", "Dashboard",
        "Flows and subflows", "Playbook", "Guided tours", "Context-sensitive help"
    ];

    private DesignBrief designDraft = new("", []);

    private bool EditDesignBrief()
    {
        using var dialog = new Form
        {
            Text = "App design brief",
            Icon = Icon,
            ClientSize = new Size(510, 268),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            AutoScaleMode = AutoScaleMode.Dpi,
            Font = Font,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false
        };
        var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        dialog.Controls.Add(host);
        var layout = BuildLayout(host, 6);
        layout.Padding = new Padding(16, 13, 16, 14);
        const string promptLabel = "What should this app do? (optional)";
        layout.Controls.Add(new Label
        {
            Text = promptLabel,
            Font = new Font(Font.FontFamily, 13, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        });
        var prompt = new TextBox
        {
            Name = "DesignPrompt",
            AccessibleName = promptLabel,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Height = 106,
            Margin = new Padding(0, 0, 0, 8),
            Dock = DockStyle.Top,
            Text = designDraft.Prompt
        };
        layout.Controls.Add(prompt);
        var toggle = Button("Choose components (optional)");
        toggle.Anchor = AnchorStyles.Left;
        toggle.Margin = new Padding(0, 0, 0, 3);
        layout.Controls.Add(toggle);
        var components = new TableLayoutPanel
        {
            ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, Visible = false,
            Margin = new Padding(0, 2, 0, 3)
        };
        components.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        components.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var choices = DesignComponents.Select(label => new CheckBox
        {
            Text = label,
            Checked = designDraft.Components.Contains(label),
            AutoSize = true,
            Margin = new Padding(0, 2, 6, 2)
        }).ToArray();
        for (var i = 0; i < choices.Length; i++)
            components.Controls.Add(choices[i], i % 2, i / 2);
        layout.Controls.Add(components);
        layout.Controls.Add(new Label
        {
            Text = "Design details go to Codex in Plan mode and stay out of Git.",
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 8)
        });
        var submit = Button("Create project", primary: true);
        submit.DialogResult = DialogResult.OK;
        var goBack = Button("Back");
        goBack.DialogResult = DialogResult.Cancel;
        var actions = Actions(submit, goBack);
        actions.Height = 40;
        layout.Controls.Add(actions);
        dialog.AcceptButton = submit;
        dialog.CancelButton = goBack;
        DesignBrief ReadBrief() => new(prompt.Text, choices.Where(choice => choice.Checked).Select(choice => choice.Text).ToArray());
        void UpdateSubmit() => submit.Text = ReadBrief().HasContent ? "Create and plan" : "Create project";
        prompt.TextChanged += (_, _) => UpdateSubmit();
        foreach (var choice in choices)
            choice.CheckedChanged += (_, _) => UpdateSubmit();
        UpdateSubmit();

        void ResizeBrief()
        {
            layout.PerformLayout();
            var screen = Screen.FromControl(dialog).WorkingArea;
            var maxHeight = screen.Height - (dialog.Height - dialog.ClientSize.Height) - 20;
            dialog.ClientSize = new Size(dialog.ClientSize.Width, Math.Min(maxHeight, layout.PreferredSize.Height));
            dialog.Top = Math.Clamp(dialog.Top, screen.Top, Math.Max(screen.Top, screen.Bottom - dialog.Height));
        }

        toggle.Click += (_, _) =>
        {
            components.Visible = !components.Visible;
            toggle.Text = components.Visible ? "Hide components" : "Choose components (optional)";
            ResizeBrief();
        };
        dialog.Shown += (_, _) =>
        {
            components.Visible = choices.Any(choice => choice.Checked);
            toggle.Text = components.Visible ? "Hide components" : "Choose components (optional)";
            ResizeBrief();
            prompt.Focus();
        };
        var answer = dialog.ShowDialog(this);
        designDraft = ReadBrief();
        return answer == DialogResult.OK;
    }

    private async Task<string> PlanProject(string folder)
    {
        const string recovery = "Open the project in Codex, select Plan mode, and ask it to use " + DesignBrief.FileName + ".";
        Guid thread = default;
        var planned = await Run("Start Codex planning", async (progress, token) =>
        {
            var executable = CodexPlan.FindExecutable()
                ?? throw new InvalidOperationException("Install Codex and sign in to start planning.");
            thread = await CodexPlan.Start(executable, folder, progress, token);
        }, cancelLabel: "Cancel planning");

        if (!planned)
            return "The design brief is saved locally. " + recovery;
        return CodexPlan.TryOpenConversation(thread)
            ? "Opened the design conversation in Codex."
            : $"The design conversation is saved in Codex. Resume it with codex resume {thread:D}.";
    }
}
