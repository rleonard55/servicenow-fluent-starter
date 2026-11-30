namespace ServiceNowFluent;

internal sealed partial class Wizard
{
    private static readonly string[] DesignComponents =
    [
        "Catalog items", "Record producers", "Workspace", "Dashboard",
        "Flows and subflows", "Playbook", "Guided tours", "Context-sensitive help"
    ];

    private DesignBrief designDraft = new("", []);
    private PlanningChoice planningChoice = new(Planner.SaveBrief, "Save brief only");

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
        var layout = BuildLayout(host, 7);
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
        var planner = Choices();
        var available = PlanningChoice.Available(openAfterCreation.Items.OfType<OpenChoice>()
            .Select(choice => choice.Destination).ToArray()).ToArray();
        planner.Items.AddRange(available);
        var defaultPlanner = OpenDestination == ProjectDestination.Antigravity ? Planner.Antigravity : Planner.Codex;
        planner.SelectedItem = available.FirstOrDefault(choice => choice.Planner == (preferences.Planning ?? defaultPlanner))
            ?? available[^1];
        layout.Controls.Add(Field("Plan with", planner));
        var hint = new Label { AutoSize = true, Margin = new Padding(0, 4, 0, 8) };
        layout.Controls.Add(hint);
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
        var publishToGitHub = RepositoryName is not null;
        void UpdateSubmit()
        {
            var selected = (PlanningChoice)planner.SelectedItem!;
            var hasBrief = ReadBrief().HasContent;
            planner.Enabled = hasBrief;
            hint.Text = hasBrief && selected.CanLaunch ? $"Plan with {selected.Name}. The brief stays out of Git."
                : "The brief stays out of Git.";
            submit.Text = (hasBrief, selected.CanLaunch, selected.Planner == Planner.SaveBrief, publishToGitHub) switch
            {
                (true, true, _, true) => "Publish and plan",
                (true, true, _, false) => "Create and plan",
                (true, false, false, true) => "Publish and copy prompt",
                (true, false, false, false) => "Create and copy prompt",
                (_, _, _, true) => "Create and publish",
                _ => "Create project"
            };
        }
        planner.SelectedIndexChanged += (_, _) => UpdateSubmit();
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
        if (answer == DialogResult.OK)
            planningChoice = (PlanningChoice)planner.SelectedItem!;
        return answer == DialogResult.OK;
    }

    private async Task<string> FinishDesign(string folder, ProjectDestination destination, CodexPlanPreview? preview)
    {
        if (planningChoice.Planner == Planner.SaveBrief)
            return "Saved the design brief locally.";
        if (!planningChoice.CanLaunch)
            return planningChoice.CopyEditorPrompt();
        if (planningChoice.Planner == Planner.Codex)
            return await PlanProjectInCodex(planningChoice.Executable!, folder, destination, preview);

        var launched = await Run($"Start planning in {planningChoice.Name}", async (progress, token) =>
        {
            progress.Report(new(1, 1, $"Opening {planningChoice.Name} in Plan mode…"));
            await planningChoice.LaunchCli(folder, token);
        }, cancelLabel: "Cancel planning");
        return launched ? $"Started a {planningChoice.Name} planning session."
            : $"Saved the design brief locally. In {planningChoice.Name}, run /plan and ask it to read {DesignBrief.FileName}.";
    }

    private async Task<string> PlanProjectInCodex(string executable, string folder, ProjectDestination destination, CodexPlanPreview? preview)
    {
        const string recovery = "Open the project in Codex, select Plan mode, and ask it to use " + DesignBrief.FileName + ".";
        Guid thread = default;
        var planned = await Run("Start Codex planning", async (progress, token) =>
        {
            try
            {
                thread = await CodexPlan.Start(executable, folder, progress, token, preview);
            }
            finally
            {
                if (preview is not null)
                {
                    var status = thread != Guid.Empty ? "Planning finished. Continue in Codex chat history."
                        : token.IsCancellationRequested ? "Planning cancelled." : "Planning stopped. Check the wizard for details.";
                    try { await preview.Publish(status); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                }
            }
        }, cancelLabel: "Cancel planning");

        if (!planned)
            return "The design brief is saved locally. " + recovery;
        return CodexPlan.Handoff(thread, destination);
    }
}
