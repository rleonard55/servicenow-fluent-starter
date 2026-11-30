using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ServiceNowFluent;

internal sealed partial class Wizard : Form
{
    private static bool Dark => Application.IsDarkModeEnabled;
    private static Color Accent => SystemInformation.HighContrast ? SystemColors.Highlight
        : Dark ? Color.FromArgb(136, 217, 187) : Color.FromArgb(25, 109, 83);
    private readonly Panel accounts = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly Panel project = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly Panel completion = new() { Dock = DockStyle.Fill, AutoScroll = true, Visible = false };
    private readonly Label completionMessage = new() { AutoSize = true, MaximumSize = new Size(480, 0) };
    private readonly Button close = Button("Close", primary: true);
    private readonly TextBox instance = new();
    private readonly ComboBox instances = Choices();
    private readonly TextBox appName = new();
    private readonly TextBox package = new();
    private readonly TextBox parent = new();
    private readonly ComboBox publishing = Choices();
    private readonly ComboBox openAfterCreation = Choices();
    private readonly TextBox repo = new();
    private readonly Label status = new() { Height = 48, Dock = DockStyle.Bottom, Padding = new Padding(16, 3, 16, 4), AutoEllipsis = true };
    private readonly Button next = Button("Continue", primary: true);
    private readonly Button back = Button("Back");
    private readonly Button create = Button("Create app", primary: true);
    private readonly Panel progressFooter = new() { Height = 37, Dock = DockStyle.Bottom, Padding = new Padding(16, 0, 16, 9), Visible = false };
    private readonly ProgressBar progress = new() { Height = 10, Dock = DockStyle.Bottom, Style = ProgressBarStyle.Continuous, AccessibleName = "Completed steps" };
    private readonly Label stepStatus = new() { Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly Panel header = new() { Dock = DockStyle.Top, Height = 59, Padding = new Padding(12, 8, 12, 4) };
    private readonly Label updateNotice = new()
    {
        Dock = DockStyle.Right, Width = 244, TextAlign = ContentAlignment.MiddleRight,
        Padding = new Padding(0, 0, 10, 0), Visible = false
    };
    private TableLayoutPanel instanceField = null!;
    private TableLayoutPanel instancePicker = null!;
    private CancellationTokenSource? instanceLookup;
    private Workstation.Connection? connection = Workstation.ReadConnection();
    private bool busy;
    private string priorPackage = "";

    internal Wizard()
    {
        Text = "ServiceNow Fluent Starter";
        ClientSize = new Size(530, 390);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10);
        var banner = new Panel { Dock = DockStyle.Fill };
        if (!SystemInformation.HighContrast)
        {
            banner.BackColor = Dark ? Color.FromArgb(27, 47, 41) : Color.FromArgb(231, 243, 237);
            RoundCorners(banner, 13);
        }
        banner.Controls.Add(new Label
        {
            Text = "ServiceNow Fluent",
            Font = new Font(Font.FontFamily, 16, FontStyle.Bold),
            ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Accent,
            AutoSize = true,
            Location = new Point(10, 7)
        });
        banner.Controls.Add(updateNotice);
        header.Controls.Add(banner);
        var body = new Panel { Dock = DockStyle.Fill };
        body.Controls.Add(completion);
        body.Controls.Add(project);
        body.Controls.Add(accounts);
        Controls.Add(body);
        Controls.Add(status);
        progressFooter.Controls.Add(stepStatus);
        progressFooter.Controls.Add(progress);
        Controls.Add(progressFooter);
        Controls.Add(header);
        BuildAccounts();
        BuildProject();
        BuildCompletion();
        FormClosing += (_, e) =>
        {
            if (busy)
                e.Cancel = true;
            else
                instanceLookup?.Cancel();
        };
        Shown += (_, _) =>
        {
            if (connection is null)
                _ = OpenConnections();
            else
                ShowStep(false);
            CenterToScreen();
        };
    }

    internal void ShowUpdateReady(Version version)
    {
        updateNotice.Text = $"v{version} installs when you close";
        updateNotice.Visible = true;
    }

    private void BuildAccounts()
    {
        var layout = BuildLayout(accounts, 5);
        var heading = new Label { Text = "Choose a ServiceNow instance", Font = new Font(Font.FontFamily, 13, FontStyle.Bold), AutoSize = true };
        layout.Controls.Add(heading);
        layout.Controls.Add(new Label
        {
            Text = "The wizard reads the scope prefix from the instance you choose.",
            AutoSize = true,
            MaximumSize = new Size(480, 0),
            Margin = new Padding(3, 0, 3, 7)
        });
        instancePicker = Field("Configured connections", instances);
        instance.PlaceholderText = "your-instance";
        instanceField = Field("ServiceNow instance name", instance);
        instanceField.Controls.Add(new Label
        {
            Text = Workstation.InstanceSuffix,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(6, 1, 0, 4)
        }, 1, 1);
        layout.Controls.Add(instancePicker);
        layout.Controls.Add(instanceField);
        layout.Controls.Add(Actions(next, back));
        back.Click += (_, _) =>
        {
            instanceLookup?.Cancel();
            ShowStep(false);
        };
        instances.SelectedIndexChanged += (_, _) => UpdateInstanceChoice();
        instance.TextChanged += (_, _) => UpdateContinue();
        instance.Validated += (_, _) =>
        {
            if (Workstation.NormalizeInstance(instance.Text) is string name)
                instance.Text = name;
        };
        next.Click += async (_, _) =>
        {
            var selected = instances.SelectedItem as Workstation.SavedInstance;
            var name = selected?.Instance ?? Workstation.NormalizeInstance(instance.Text);
            if (name is null)
                return;
            instanceLookup?.Cancel();
            if (await Run("Set up ServiceNow connection", async progress =>
            {
                connection = await Workstation.Configure(name, selected?.Alias, progress, ChooseCompanyKey);
            }))
                ShowStep(false);
        };
    }

    private void BuildProject()
    {
        var layout = BuildLayout(project, 8);
        var linkColor = SystemInformation.HighContrast ? SystemColors.HotTrack : Accent;
        var currentInstance = new LinkLabel
        {
            Name = "CurrentInstance",
            AutoSize = true,
            TabStop = true,
            LinkBehavior = LinkBehavior.AlwaysUnderline,
            LinkColor = linkColor,
            ActiveLinkColor = linkColor,
            VisitedLinkColor = linkColor,
            AccessibleDescription = "Opens the ServiceNow instance picker."
        };
        layout.Controls.Add(currentInstance);
        project.VisibleChanged += (_, _) =>
        {
            currentInstance.Text = connection is null ? "" : $"{connection.Instance}{Workstation.InstanceSuffix} ({connection.Alias})";
            currentInstance.Visible = connection is not null;
        };
        currentInstance.LinkClicked += async (_, _) => await OpenConnections();
        layout.Controls.Add(Field("App name", appName));
        layout.Controls.Add(Field("Project folder name", package));
        parent.Text = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var browse = Button("Browse");
        browse.Click += (_, _) =>
        {
            using var picker = new FolderBrowserDialog { SelectedPath = parent.Text };
            if (picker.ShowDialog(this) == DialogResult.OK)
                parent.Text = picker.SelectedPath;
        };
        layout.Controls.Add(Field("Parent folder", parent, browse));
        publishing.Items.AddRange(["Private GitHub repo using project name", "Private GitHub repo with a custom name", "Local Git only"]);
        publishing.SelectedIndex = 0;
        layout.Controls.Add(Field("Repository", publishing));
        var customRepo = Field("Custom GitHub repo name", repo);
        customRepo.Hide();
        layout.Controls.Add(customRepo);
        publishing.SelectedIndexChanged += (_, _) =>
        {
            customRepo.Visible = publishing.SelectedIndex == 1;
            if (customRepo.Visible && repo.TextLength == 0)
                repo.Text = package.Text;
            ValidateProject();
            ResizeToStep(project);
            if (customRepo.Visible)
                repo.Focus();
        };
        openAfterCreation.Items.AddRange(["VS Code", "Antigravity IDE", "Project folder"]);
        openAfterCreation.SelectedIndex = (int)ProjectDestination.VsCode;
        layout.Controls.Add(Field("Open after creation", openAfterCreation));
        layout.Controls.Add(Actions(create));
        foreach (var input in new[] { appName, package, parent, repo })
            input.TextChanged += (_, _) => ValidateProject();
        appName.TextChanged += (_, _) => SuggestNames();
        create.Click += async (_, _) =>
        {
            if (!ValidateProject() || connection is null)
                return;
            string result = "";
            if (await Run("Create Fluent project", async progress =>
            {
                result = await Workstation.CreateProject(appName.Text.Trim(), package.Text, MakeScope(connection.ScopePrefix, package.Text),
                    parent.Text, connection, RepositoryName, (ProjectDestination)openAfterCreation.SelectedIndex, progress);
            }))
                ShowCompletion(result);
        };
    }

    private void BuildCompletion()
    {
        var layout = BuildLayout(completion, 3);
        layout.Controls.Add(new Label
        {
            Text = "Project created",
            Font = new Font(Font.FontFamily, 13, FontStyle.Bold),
            AutoSize = true
        });
        layout.Controls.Add(completionMessage);
        layout.Controls.Add(Actions(close));
        close.Click += (_, _) => Close();
    }

    private void ShowCompletion(string message)
    {
        project.Hide();
        status.Hide();
        completionMessage.Text = message;
        completion.Show();
        AcceptButton = CancelButton = close;
        ResizeToStep(completion);
        close.Focus();
    }

    private string? RepositoryName => publishing.SelectedIndex switch
    {
        1 => repo.Text.Trim(),
        2 => null,
        _ => package.Text
    };

    private async Task OpenConnections()
    {
        instanceLookup?.Cancel();
        using var lookup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        instanceLookup = lookup;
        instances.Items.Clear();
        instancePicker.Hide();
        instanceField.Show();
        ShowStep(true);
        UpdateStatus("Enter the part before .service-now.com.");
        try
        {
            var saved = await Workstation.ListInstances(lookup.Token);
            if (lookup.IsCancellationRequested || IsDisposed || !accounts.Visible || busy || saved.Length == 0)
                return;
            instances.Items.AddRange(saved);
            instances.Items.Add("Add a new instance");
            instancePicker.Show();
            var current = Array.FindIndex(saved, item => item.Instance == connection?.Instance && item.Alias == connection.Alias);
            instances.SelectedIndex = instance.TextLength != 0 ? saved.Length : Math.Max(current, 0);
            UpdateStatus("Choose a saved connection or add another instance.");
        }
        catch (OperationCanceledException) when (lookup.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            // Manual entry stays available if the cached SDK cannot list saved connections.
        }
        finally
        {
            if (ReferenceEquals(instanceLookup, lookup))
                instanceLookup = null;
        }
    }

    private void UpdateInstanceChoice()
    {
        if (!accounts.Visible)
            return;
        instanceField.Visible = instances.SelectedItem is not Workstation.SavedInstance;
        UpdateContinue();
        ResizeToStep(accounts);
    }

    private void UpdateContinue() => next.Enabled = !busy &&
        (instances.SelectedItem is Workstation.SavedInstance || Workstation.NormalizeInstance(instance.Text) is not null);

    private void ShowStep(bool setup)
    {
        accounts.Visible = setup;
        project.Visible = !setup;
        if (setup)
        {
            back.Visible = connection is not null;
            UpdateContinue();
            AcceptButton = next;
            instance.Focus();
        }
        else
        {
            AcceptButton = create;
            SuggestNames();
            ValidateProject();
            appName.Focus();
        }
        ResizeToStep(setup ? accounts : project);
    }

    private void ResizeToStep(Panel step)
    {
        if (Disposing || IsDisposed || !step.Visible)
            return;
        var layout = (TableLayoutPanel)step.Controls[0];
        layout.PerformLayout();
        var contentHeight = layout.Controls.Cast<Control>().Where(control => control.Visible)
            .Select(control => control.Bottom).DefaultIfEmpty().Max() + layout.Padding.Bottom;
        var chromeHeight = Height - ClientSize.Height;
        var availableHeight = Screen.FromControl(this).WorkingArea.Height - chromeHeight;
        var footerHeight = (status.Visible ? status.Height : 0) + (progressFooter.Visible ? progressFooter.Height : 0);
        ClientSize = new Size(ClientSize.Width, Math.Min(availableHeight, header.Height + contentHeight + footerHeight));
    }

    private void SuggestNames()
    {
        var slug = Separators().Replace(appName.Text.ToLowerInvariant(), "-").Trim('-');
        if (slug.Length > 0 && char.IsAsciiDigit(slug[0]))
            slug = "app-" + slug;
        if (package.Text == priorPackage)
            package.Text = slug;
        priorPackage = slug;
    }

    private static string MakeScope(string prefix, string packageName)
    {
        var suffix = packageName.Replace('-', '_');
        var available = 18 - prefix.Length;
        if (suffix.Length <= available)
            return prefix + suffix;
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(packageName)));
        var hashLength = Math.Min(4, available);
        return prefix + suffix[..(available - hashLength)] + hash[..hashLength];
    }

    private bool ValidateProject(bool updateStatus = true)
    {
        if (busy || !project.Visible)
            return false;
        var error = connection is null ? "Connect your accounts to continue."
            : string.IsNullOrWhiteSpace(appName.Text) ? "Enter an app name to suggest a project folder name."
            : FolderError(package.Text) is string folderError ? folderError
            : RepositoryName is string repository && RepoError(repository) is string repoError ? repoError
            : !Directory.Exists(parent.Text) ? "Choose an existing parent folder."
            : Path.Exists(Path.Combine(parent.Text, package.Text)) ? "A project with this name already exists in that folder."
            : null;
        create.Enabled = error is null;
        if (updateStatus)
            UpdateStatus(error ?? $"Project folder: {Path.Combine(parent.Text, package.Text)}\n" +
                (RepositoryName is string name ? $"Private GitHub repo: {name}" : "Repository: local Git only"));
        return error is null;
    }

    private static string? FolderError(string name) => !PackagePattern().IsMatch(name)
        ? "Use 1–214 lowercase letters, digits, or hyphens, starting with a letter."
        : ReservedWindowsName().IsMatch(name) ? $"Windows reserves the folder name “{name}”. Choose another name." : null;

    private static string? RepoError(string name) => !RepoPattern().IsMatch(name)
        ? "Use up to 100 letters, digits, hyphens, underscores, or periods in the GitHub repo name."
        : name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".wiki", StringComparison.OrdinalIgnoreCase)
            ? "Choose a GitHub repo name without a .git or .wiki suffix." : null;

    private async Task<bool> Run(string operationName, Func<IProgress<OperationProgress>, Task> operation)
    {
        if (busy)
            return false;
        busy = true;
        accounts.Enabled = project.Enabled = false;
        var currentStep = 0;
        var totalSteps = 0;
        var stopwatch = Stopwatch.StartNew();
        void RefreshStepStatus()
        {
            var time = stopwatch.Elapsed.ToString(@"m\:ss");
            stepStatus.Text = totalSteps == 0
                ? $"Starting · {time} elapsed"
                : $"Step {currentStep} of {totalSteps} · {time} on this step";
        }
        using var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (_, _) => RefreshStepStatus();
        var acceptingProgress = true;
        var reporter = new Progress<OperationProgress>(value =>
        {
            if (!acceptingProgress)
                return;
            if (value.Step != currentStep)
                stopwatch.Restart();
            currentStep = value.Step;
            totalSteps = value.Total;
            progress.Maximum = value.Total;
            progress.Value = value.Step - 1;
            UpdateStatus(value.Message);
            RefreshStepStatus();
        });
        progress.Value = 0;
        RefreshStepStatus();
        progressFooter.Show();
        ResizeToStep(accounts.Visible ? accounts : project);
        timer.Start();
        UpdateStatus(operationName + "…");
        try
        {
            await operation(reporter);
            return true;
        }
        catch (Exception error)
        {
            timer.Stop();
            acceptingProgress = false;
            var selected = instances.SelectedItem as Workstation.SavedInstance;
            var report = new FailureReport(operationName, $"{status.Text} ({stepStatus.Text})", error,
                [appName.Text, package.Text, repo.Text, parent.Text, Workstation.NormalizeInstance(instance.Text),
                    connection?.Instance, connection?.Alias, selected?.Instance, selected?.Alias]);
            FailureDialog.Show(this, report);
            UpdateStatus("Could not complete this step. You can retry or change your input.");
            return false;
        }
        finally
        {
            busy = false;
            accounts.Enabled = project.Enabled = true;
            acceptingProgress = false;
            timer.Stop();
            progressFooter.Hide();
            ResizeToStep(accounts.Visible ? accounts : project);
            UpdateContinue();
            if (project.Visible)
                ValidateProject(updateStatus: false);
        }
    }

    private Task<string?> ChooseCompanyKey(string[] keys)
    {
        using var dialog = new Form
        {
            Text = "ServiceNow company key", ClientSize = new Size(410, 122), Font = Font,
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false
        };
        var field = new ComboBox
        {
            DropDownStyle = keys.Length == 0 ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList,
            Location = new Point(16, 38), Width = 374
        };
        field.Items.AddRange(keys);
        if (keys.Length > 0)
            field.SelectedIndex = 0;
        dialog.Controls.Add(new Label { Text = keys.Length == 0 ? "Enter the company key provided by your ServiceNow admin." : "Choose the company key for new application scopes.", Location = new Point(16, 12), AutoSize = true });
        dialog.Controls.Add(field);
        var confirm = Button("Continue", primary: true);
        confirm.Location = new Point(296, 74);
        confirm.DialogResult = DialogResult.OK;
        dialog.Controls.Add(confirm);
        dialog.AcceptButton = confirm;
        return Task.FromResult(dialog.ShowDialog(this) == DialogResult.OK ? field.Text.Trim() : null);
    }

    private void UpdateStatus(string message) => status.Text = message;

    private static TableLayoutPanel BuildLayout(Panel host, int rows)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(16, 7, 16, 2), ColumnCount = 1, RowCount = rows };
        for (var row = 0; row < rows; row++)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        host.Controls.Add(layout);
        return layout;
    }

    private static TableLayoutPanel Field(string label, Control input, Button? accessory = null)
    {
        input.AccessibleName = label;
        input.Dock = DockStyle.Fill;
        input.Margin = new Padding(0, 1, 0, 4);
        var field = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        field.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        field.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        field.Controls.Add(new Label { Text = label, AutoSize = true, Margin = Padding.Empty }, 0, 0);
        field.Controls.Add(input, 0, 1);
        if (accessory is not null && input is TextBox textBox)
        {
            textBox.AutoSize = false;
            accessory.AutoSize = false;
            accessory.Size = accessory.MinimumSize;
            textBox.Height = accessory.Height;
            textBox.Dock = DockStyle.None;
            textBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            textBox.Margin = new Padding(0, 2, 0, 4);
            accessory.Margin = new Padding(6, 2, 0, 4);
            field.Controls.Add(accessory, 1, 1);
        }
        return field;
    }

    private static ComboBox Choices() => new() { DropDownStyle = ComboBoxStyle.DropDownList };

    private static FlowLayoutPanel Actions(params Button[] buttons)
    {
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 35, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty };
        actions.Controls.AddRange(buttons);
        return actions;
    }

    private static Button Button(string text, bool primary = false)
    {
        var button = new Button { Text = text, AutoSize = true, MinimumSize = new Size(86, 28), Cursor = Cursors.Hand };
        if (!SystemInformation.HighContrast)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = primary ? Accent : Dark ? Color.FromArgb(47, 53, 51) : Color.FromArgb(233, 239, 235);
            button.ForeColor = primary ? Dark ? Color.FromArgb(18, 39, 31) : Color.White : Dark ? Color.WhiteSmoke : Color.FromArgb(31, 54, 44);
            RoundCorners(button, 8);
        }
        return button;
    }

    private static void RoundCorners(Control control, int radius)
    {
        control.SizeChanged += (_, _) =>
        {
            var diameter = Math.Min(radius * 2, Math.Min(control.Width, control.Height));
            if (diameter < 2)
                return;
            using var path = new GraphicsPath();
            path.AddRoundedRectangle(control.ClientRectangle, new Size(diameter / 2, diameter / 2));
            using var old = control.Region;
            control.Region = new Region(path);
        };
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex Separators();
    [GeneratedRegex(@"\A[a-z][a-z0-9-]{0,213}\z")]
    private static partial Regex PackagePattern();
    [GeneratedRegex(@"\A(?:con|prn|aux|nul|com[1-9]|lpt[1-9])\z")]
    private static partial Regex ReservedWindowsName();
    [GeneratedRegex(@"\A(?!\.{1,2}\z)[a-zA-Z0-9._-]{1,100}\z")]
    private static partial Regex RepoPattern();
}
