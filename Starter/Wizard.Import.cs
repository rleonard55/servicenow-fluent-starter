namespace ServiceNowFluent;

internal sealed partial class Wizard
{
    private sealed record ImportSelection(Workstation.InstanceApp App, bool ConvertMetadata);
    private ImportSelection? importSelection;

    private async Task ChooseExistingApp()
    {
        if (connection is not { } selected)
            return;

        List<Workstation.InstanceApp> apps = [];
        if (!await Run("Find existing ServiceNow apps", async (progress, token) =>
            {
                apps = await Workstation.ListApplications(selected, progress, token);
            }))
            return;

        if (apps.Count == 0)
        {
            UpdateStatus("No custom scoped apps were found on this instance.");
            return;
        }

        using var picker = new Form
        {
            Text = $"Import from {selected.Instance}{Workstation.InstanceSuffix}",
            ClientSize = new Size(500, 355),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            AutoScaleMode = AutoScaleMode.Dpi,
            Font = Font,
            Icon = Icon,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(16) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var search = new TextBox { PlaceholderText = "Search by app name or scope", AccessibleName = "Search apps", Dock = DockStyle.Top };
        var choices = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = "Scoped applications" };
        var convert = new CheckBox { Text = "Convert supported metadata to Fluent", AutoSize = true };
        var confirm = Button("Select app", primary: true);
        confirm.DialogResult = DialogResult.OK;
        var cancel = Button("Cancel");
        cancel.DialogResult = DialogResult.Cancel;

        void FilterApps()
        {
            var term = search.Text.Trim();
            choices.BeginUpdate();
            choices.Items.Clear();
            choices.Items.AddRange(apps.Where(app => app.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || app.Scope.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray());
            choices.EndUpdate();
            if (choices.Items.Count == 1)
                choices.SelectedIndex = 0;
            confirm.Enabled = choices.SelectedItem is not null;
        }

        search.TextChanged += (_, _) => FilterApps();
        choices.SelectedIndexChanged += (_, _) => confirm.Enabled = choices.SelectedItem is not null;
        layout.Controls.Add(search);
        layout.Controls.Add(choices);
        layout.Controls.Add(convert);
        layout.Controls.Add(Actions(confirm, cancel));
        picker.Controls.Add(layout);
        picker.AcceptButton = confirm;
        picker.CancelButton = cancel;
        FilterApps();
        if (picker.ShowDialog(this) == DialogResult.OK && choices.SelectedItem is Workstation.InstanceApp app)
            SelectImport(new(app, convert.Checked));
    }

    private void SelectImport(ImportSelection? selection)
    {
        importSelection = selection;
        appName.ReadOnly = selection is not null;
        appName.Text = selection?.App.Name ?? "";
        package.Text = priorPackage;
        import.Text = selection is null ? "Import from ServiceNow…" : "Create new app";
        publishing.SelectedIndex = (int)(selection is null ? preferences.Repository : RepositoryMode.Local);
        ValidateProject();
        ResizeToStep(project);
    }
}
