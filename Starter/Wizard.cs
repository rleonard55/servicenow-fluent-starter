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
    private readonly Label status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false, Margin = Padding.Empty };
    private readonly Button next = Button("Continue", primary: true);
    private readonly Button back = Button("Back");
    private readonly Button create = Button("Continue to design", primary: true);
    private readonly Button import = Button("Import from ServiceNow…");
    private readonly Label preparationStatus = new()
    {
        AutoSize = true, MaximumSize = new Size(480, 0), Text = "Checking local project preparation…",
        AccessibleName = "Project preparation status", UseMnemonic = false
    };
    private readonly ScaffoldWorker scaffoldWorker = Workstation.CreateScaffoldWorker();
    private DependencyReadiness dependencyReadiness = DependencyReadiness.Checking;
    private int? preparationPercent;
    private bool? scaffoldWarm;
    private bool preparationStopped;
    private bool scaffoldCompleted;
    private readonly TableLayoutPanel footer = new()
    {
        Dock = DockStyle.Bottom, Visible = false, ColumnCount = 2, RowCount = 2, Padding = new Padding(16, 5, 16, 9)
    };
    private readonly ColumnStyle stepColumn = new(SizeType.Absolute, 0);
    private readonly RowStyle progressRow = new(SizeType.Absolute, 0);
    private readonly ProgressBar progress = new()
    {
        Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0), Style = ProgressBarStyle.Continuous,
        AccessibleName = "Completed steps", Visible = false
    };
    private readonly Label stepStatus = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true, Visible = false,
        Margin = new Padding(8, 0, 0, 0), AccessibleName = "Current step and elapsed time"
    };
    private readonly Panel header = new() { Dock = DockStyle.Top, Height = 59, Padding = new Padding(12, 8, 12, 4) };
    private readonly Button updateButton = Button("Check for updates");
    private readonly Button cancelOperation = Button("Cancel setup");

    private TableLayoutPanel instanceField = null!;
    private TableLayoutPanel instancePicker = null!;
    private CancellationTokenSource? instanceLookup;
    private CancellationTokenSource? currentOperation;
    private bool closeAfterCancellation;
    private Workstation.Connection? connection = Workstation.ReadConnection();
    private bool busy;
    private readonly CancellationTokenSource dependencyPreparationCancellation = new();
    private Task dependencyPreparation = Task.CompletedTask;
    private bool waitingForDependencyPreparation;
    private string priorPackage = "";

    private readonly EditorHandoff? editorHandoff;
    private WizardPreferences preferences = WizardPreferences.Load();

    private sealed record OpenChoice(ProjectDestination Destination, string Label)
    {
        public override string ToString() => Label;
    }

    internal Wizard(EditorHandoff? editorHandoff = null)
    {
        this.editorHandoff = editorHandoff;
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
        var headerActions = new Panel { Dock = DockStyle.Right, Width = 160, Padding = new Padding(0, 7, 9, 7) };
        updateButton.Dock = DockStyle.Fill;
        updateButton.Hide();
        cancelOperation.Dock = DockStyle.Fill;
        cancelOperation.Hide();
        cancelOperation.Click += (_, _) => RequestCancellation();
        headerActions.Controls.Add(cancelOperation);
        headerActions.Controls.Add(updateButton);
        banner.Controls.Add(headerActions);
        header.Controls.Add(banner);
        var body = new Panel { Dock = DockStyle.Fill };
        body.Controls.Add(completion);
        body.Controls.Add(project);
        body.Controls.Add(accounts);
        Controls.Add(body);
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(stepColumn);
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        footer.RowStyles.Add(progressRow);
        footer.Controls.Add(status, 0, 0);
        footer.Controls.Add(stepStatus, 1, 0);
        footer.Controls.Add(progress, 0, 1);
        footer.SetColumnSpan(progress, 2);
        Controls.Add(footer);
        Controls.Add(header);
        BuildAccounts();
        BuildProject();
        BuildCompletion();
        FormClosing += async (_, e) =>
        {
            if (preparationStopped) return;
            dependencyPreparationCancellation.Cancel();
            if (busy)
            {
                e.Cancel = true;
                closeAfterCancellation = true;
                RequestCancellation();
            }
            else
            {
                instanceLookup?.Cancel();
                e.Cancel = true;
                if (waitingForDependencyPreparation) return;
                waitingForDependencyPreparation = true;
                Text = "ServiceNow Fluent Starter — closing…";
                close.Text = "Closing…";
                close.Enabled = false;
                await dependencyPreparation;
                await scaffoldWorker.DisposeAsync();
                preparationStopped = true;
                if (!IsDisposed) BeginInvoke((Action)Close);
            }
        };
        FormClosed += (_, _) => dependencyPreparationCancellation.Dispose();
        Shown += (_, _) =>
        {
            IProgress<bool> availability = new Progress<bool>(value =>
            {
                if (IsDisposed || waitingForDependencyPreparation) return;
                scaffoldWarm = value && scaffoldWorker.IsReady;
                RenderPreparationStatus();
            });
            scaffoldWorker.AvailabilityChanged += availability.Report;
            StartDependencyPreparation();
            if (connection is null)
                _ = OpenConnections();
            else
                ShowStep(false);
            CenterToScreen();
        };
    }

    private void StartDependencyPreparation()
    {
        if (!dependencyPreparation.IsCompleted || dependencyPreparationCancellation.IsCancellationRequested) return;
        IProgress<(DependencyReadiness State, int? Percent)> updates = new Progress<(DependencyReadiness State, int? Percent)>(value =>
        {
            if (IsDisposed || dependencyPreparationCancellation.IsCancellationRequested) return;
            SetPreparationStatus(value.State, value.Percent);
        });
        IProgress<bool> toolsReady = new Progress<bool>(value =>
        {
            if (IsDisposed || dependencyPreparationCancellation.IsCancellationRequested) return;
            scaffoldWarm = value && scaffoldWorker.IsReady;
            RenderPreparationStatus();
        });
        SetPreparationStatus(DependencyReadiness.Checking, null);
        dependencyPreparation = Task.Run(async () =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(dependencyPreparationCancellation.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            async Task Dependencies()
            {
                try
                {
                    if (!ProjectDependencyCache.ForRecipe(Workstation.Tools).HasRequiredEntries())
                    {
                        updates.Report((DependencyReadiness.Missing, null));
                        return;
                    }
                    updates.Report((DependencyReadiness.Preparing, 0));
                    var ready = await Workstation.PrepareAvailableDependencies(timeout.Token,
                        percent => updates.Report((DependencyReadiness.Preparing, percent)));
                    updates.Report((ready ? DependencyReadiness.Ready : DependencyReadiness.Failed, null));
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested) { updates.Report((DependencyReadiness.Cancelled, null)); }
                catch (Exception error)
                {
                    var report = new FailureReport("Prepare local dependencies", "Prepare the next project's dependencies", error);
                    Trace.TraceWarning(report.Summary);
                    updates.Report((DependencyReadiness.Failed, null));
                }
            }
            async Task Scaffold()
            {
                if (scaffoldCompleted) return;
                try { toolsReady.Report(await Workstation.WarmAvailableScaffold(scaffoldWorker, timeout.Token)); }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested || scaffoldCompleted) { }
                catch (Exception error)
                {
                    var report = new FailureReport("Warm project tools", "Load the local SDK", error);
                    Trace.TraceWarning(report.Summary);
                    toolsReady.Report(false);
                }
            }
            await Task.WhenAll(Dependencies(), Scaffold());
        });
    }

    private void SetPreparationStatus(DependencyReadiness state, int? percent)
    {
        dependencyReadiness = state;
        preparationPercent = percent;
        RenderPreparationStatus();
    }

    private void RenderPreparationStatus()
    {
        preparationStatus.Text = dependencyReadiness switch
        {
            DependencyReadiness.Preparing => "Preparing dependencies…" + (preparationPercent is int value ? $" {value}%" : ""),
            DependencyReadiness.Ready when scaffoldWarm == true => "Dependencies and project tools are ready.",
            DependencyReadiness.Ready => "Dependencies are ready. Project tools load during creation.",
            DependencyReadiness.Missing => "The first project needs dependency setup.",
            DependencyReadiness.Failed => "Dependency preparation could not finish. Creation will retry.",
            DependencyReadiness.Cancelled => "Preparation cancelled. You can retry creation.",
            _ => "Checking local project preparation…"
        };
    }

    internal void EnableUpdateChecks(Action check)
    {
        updateButton.Click += (_, _) => check();
        updateButton.Show();
    }

    internal void ShowUpdateReady(Version version)
    {
        updateButton.Text = "Update ready";
        updateButton.AccessibleDescription = $"Version {version} is ready to install.";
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
            if (await Run("Set up ServiceNow connection", async (progress, cancellationToken) =>
            {
                connection = await Workstation.Configure(name, selected?.Alias, progress, ChooseCompanyKey, RequestServiceNowCode, cancellationToken);
            }))
                ShowStep(false);
        };
    }

    private void BuildProject()
    {
        var layout = BuildLayout(project, 9);
        layout.Padding = new Padding(16, 7, 16, 14);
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
        currentInstance.LinkClicked += async (_, _) =>
        {
            if (importSelection is not null)
                SelectImport(null);
            await OpenConnections();
        };
        layout.Controls.Add(Field("App name", appName));
        layout.Controls.Add(Field("Project folder name", package));
        parent.Text = Directory.Exists(preferences.ParentFolder)
            ? preferences.ParentFolder!
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var browse = Button("Browse");
        browse.Click += (_, _) =>
        {
            using var picker = new FolderBrowserDialog { SelectedPath = parent.Text };
            if (picker.ShowDialog(this) == DialogResult.OK)
                parent.Text = picker.SelectedPath;
        };
        layout.Controls.Add(Field("Parent folder", parent, browse));
        publishing.Items.AddRange(["Local Git only", "Publish private GitHub repo using project name", "Publish private GitHub repo with a custom name"]);
        publishing.SelectedIndex = (int)preferences.Repository;
        layout.Controls.Add(Field("Repository", publishing));
        var customRepo = Field("Custom GitHub repo name", repo);
        customRepo.Visible = SelectedRepositoryMode == RepositoryMode.GitHubCustomName;
        layout.Controls.Add(customRepo);
        publishing.SelectedIndexChanged += (_, _) =>
        {
            customRepo.Visible = SelectedRepositoryMode == RepositoryMode.GitHubCustomName;
            if (customRepo.Visible && repo.TextLength == 0)
                repo.Text = package.Text;
            ValidateProject();
            ResizeToStep(project);
            if (customRepo.Visible)
                repo.Focus();
        };
        var destinations = Workstation.AvailableDestinations();
        if (editorHandoff is not null)
            destinations = destinations.Where(destination => destination != editorHandoff.Editor).Prepend(editorHandoff.Editor);
        openAfterCreation.Items.AddRange(destinations.Select(destination => new OpenChoice(destination,
            Workstation.DestinationName(destination) + (destination == editorHandoff?.Editor ? " (this window)" : ""))).ToArray());
        openAfterCreation.SelectedItem = openAfterCreation.Items.OfType<OpenChoice>()
            .FirstOrDefault(choice => choice.Destination == preferences.Editor) ?? openAfterCreation.Items[0];
        layout.Controls.Add(Field("Open project in", openAfterCreation));
        layout.Controls.Add(preparationStatus);
        layout.Controls.Add(Actions(create, import));
        import.Click += async (_, _) =>
        {
            if (importSelection is null)
                await ChooseExistingApp();
            else
                SelectImport(null);
        };
        foreach (var input in new[] { appName, package, parent, repo })
            input.TextChanged += (_, _) => ValidateProject();
        appName.TextChanged += (_, _) => SuggestNames();
        create.Click += async (_, _) =>
        {
            var selectedApp = importSelection;
            if (!ValidateProject() || connection is null || (selectedApp is null && !EditDesignBrief()))
                return;
            var destination = OpenDestination;
            var projectName = package.Text;
            var folder = Path.GetFullPath(Path.Combine(parent.Text, projectName));
            var brief = selectedApp is null ? designDraft : new DesignBrief("", []);
            var planInVsCode = destination == ProjectDestination.VsCode && brief.HasContent
                && planningChoice.Planner == Planner.Codex;
            string result = "";
            if (await Run(selectedApp is null ? "Create Fluent project" : "Import ServiceNow app", async (progress, cancellationToken) =>
            {
                var scope = selectedApp?.App.Scope ?? MakeScope(connection.ScopePrefix, package.Text);
                result = await Workstation.CreateProject(appName.Text.Trim(), package.Text, scope,
                    parent.Text, connection, RepositoryName, destination, brief, progress, cancellationToken, editorHandoff,
                    planInVsCode, selectedApp?.App, selectedApp?.ConvertMetadata == true, scaffoldWorker);
                scaffoldCompleted = true;
                await scaffoldWorker.DisposeAsync();
            }))
            {
                preferences = new(parent.Text, SelectedRepositoryMode, destination,
                    brief.HasContent ? planningChoice.Planner : preferences.Planning);
                var preferencesSaved = preferences.TrySave();
                string? designResult = null;
                if (planInVsCode)
                {
                    designResult = "VS Code will start the plan and open the Codex conversation after the first response.";
                    await Run("Open the design brief in VS Code", async (progress, token) =>
                    {
                        await File.WriteAllTextAsync(Path.Combine(folder, ".git", DesignBrief.VsCodeHandoffFileName), PlanningChoice.Prompt, token);
                        result = Workstation.OpenProject(folder, projectName, destination, editorHandoff,
                            status => progress.Report(new(1, 1, status)), Path.Combine(folder, DesignBrief.FileName));
                    });
                }
                else if (brief.HasContent && !closeAfterCancellation)
                    designResult = await FinishDesign(folder);
                if (IsDisposed)
                    return;
                if (designResult is not null)
                    result += "\n\n" + designResult;
                if (!preferencesSaved)
                    result += "\n\nThe wizard could not save your preferences.";
                if (!IsDisposed && !closeAfterCancellation)
                {
                    ShowCompletion(result);
                    StartDependencyPreparation();
                }
            }
        };
    }

    private void BuildCompletion()
    {
        var layout = BuildLayout(completion, 3);
        layout.Padding = new Padding(16, 12, 16, 16);
        layout.Controls.Add(new Label
        {
            Text = "Project created",
            Font = new Font(Font.FontFamily, 13, FontStyle.Bold),
            AutoSize = true
        });
        completionMessage.Margin = new Padding(3, 2, 3, 12);
        layout.Controls.Add(completionMessage);
        close.MinimumSize = new Size(96, 34);
        var actions = Actions(close);
        actions.Height = 42;
        layout.Controls.Add(actions);
        close.Click += (_, _) => Close();
    }

    private void ShowCompletion(string message)
    {
        project.Hide();
        footer.Hide();
        updateButton.Hide();
        completionMessage.Text = message;
        completion.Show();
        AcceptButton = CancelButton = close;
        ResizeToStep(completion);
        close.Focus();
    }

    private ProjectDestination OpenDestination =>
        (openAfterCreation.SelectedItem as OpenChoice)?.Destination ?? ProjectDestination.Folder;

    private RepositoryMode SelectedRepositoryMode => (RepositoryMode)publishing.SelectedIndex;

    private string? RepositoryName => SelectedRepositoryMode switch
    {
        RepositoryMode.GitHubProjectName => package.Text,
        RepositoryMode.GitHubCustomName => repo.Text.Trim(),
        _ => null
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
        var footerHeight = footer.Visible ? footer.Height : 0;
        ClientSize = new Size(ClientSize.Width, Math.Min(availableHeight, header.Height + contentHeight + footerHeight));
    }

    private void SuggestNames()
    {
        var slug = Separators().Replace(appName.Text.ToLowerInvariant(), "-").Trim('-');
        if (slug.Length > 0 && char.IsAsciiDigit(slug[0]))
            slug = "app-" + slug;
        if (package.Text == priorPackage)
            package.Text = slug;
        if (SelectedRepositoryMode == RepositoryMode.GitHubCustomName && repo.Text == priorPackage)
            repo.Text = slug;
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
        create.Text = importSelection is null ? "Continue to design" : RepositoryName is null ? "Import app" : "Import and publish";
        if (string.IsNullOrWhiteSpace(appName.Text))
        {
            create.Enabled = false;
            if (updateStatus)
                UpdateStatus(null);
            return false;
        }

        var error = connection is null ? "Connect your accounts to continue."
            : FolderError(package.Text) is string folderError ? folderError
            : RepositoryName is string repository && RepoError(repository) is string repoError ? repoError
            : !Directory.Exists(parent.Text) ? "Choose an existing parent folder."
            : Path.Exists(Path.Combine(parent.Text, package.Text)) ? "A project with this name already exists in that folder."
            : null;
        create.Enabled = error is null;
        if (updateStatus)
            UpdateStatus(error);
        return error is null;
    }

    private static string? FolderError(string name) => !PackagePattern().IsMatch(name)
        ? "Use 1–214 lowercase letters, digits, or hyphens, starting with a letter."
        : ReservedWindowsName().IsMatch(name) ? $"Windows reserves the folder name “{name}”. Choose another name." : null;

    private static string? RepoError(string name) => !RepoPattern().IsMatch(name)
        ? "Use up to 100 letters, digits, hyphens, underscores, or periods in the GitHub repo name."
        : name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".wiki", StringComparison.OrdinalIgnoreCase)
            ? "Choose a GitHub repo name without a .git or .wiki suffix." : null;

    private async Task<bool> Run(string operationName, Func<IProgress<OperationProgress>, CancellationToken, Task> operation, string cancelLabel = "Cancel setup")
    {
        if (busy)
            return false;
        busy = true;
        using var cancellation = new CancellationTokenSource();
        currentOperation = cancellation;
        var previousCancel = CancelButton;
        var updatesVisible = updateButton.Visible;
        accounts.Enabled = project.Enabled = false;
        updateButton.Hide();
        cancelOperation.Text = cancelLabel;
        cancelOperation.Enabled = true;
        cancelOperation.Show();
        CancelButton = cancelOperation;
        cancelOperation.DialogResult = DialogResult.None;
        var currentStep = 0;
        var totalSteps = 0;
        var stopwatch = Stopwatch.StartNew();
        void RefreshStepStatus()
        {
            var time = stopwatch.Elapsed.ToString(@"m\:ss");
            stepStatus.Text = totalSteps == 0
                ? $"{time} elapsed"
                : $"{currentStep} of {totalSteps} · {time}";
        }
        using var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (_, _) => RefreshStepStatus();
        var acceptingProgress = true;
        var reporter = new Progress<OperationProgress>(value =>
        {
            if (!acceptingProgress || cancellation.IsCancellationRequested)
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
        ShowWorkingProgress(true);
        ResizeToStep(accounts.Visible ? accounts : project);
        timer.Start();
        UpdateStatus(operationName + "…");
        try
        {
            await operation(reporter, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            return true;
        }
        catch (Exception) when (cancellation.IsCancellationRequested)
        {
            UpdateStatus("Setup cancelled. Any files or repositories already created were kept.");
            return false;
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
            if (cancellation.IsCancellationRequested)
            {
                dependencyPreparationCancellation.Cancel();
                await dependencyPreparation;
                if (!scaffoldCompleted) await scaffoldWorker.Reset();
                scaffoldWarm = false;
                SetPreparationStatus(DependencyReadiness.Cancelled, null);
            }
            busy = false;
            currentOperation = null;
            CancelButton = previousCancel;
            cancelOperation.Hide();
            updateButton.Visible = updatesVisible;
            accounts.Enabled = project.Enabled = true;
            acceptingProgress = false;
            timer.Stop();
            ShowWorkingProgress(false);
            ResizeToStep(accounts.Visible ? accounts : project);
            UpdateContinue();
            if (project.Visible)
                ValidateProject(updateStatus: false);
            if (closeAfterCancellation)
                BeginInvoke((Action)Close);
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
        if (dialog.ShowDialog(this) == DialogResult.OK)
            return Task.FromResult<string?>(field.Text.Trim());
        RequestCancellation();
        return Task.FromResult<string?>(null);
    }

    private void RequestCancellation()
    {
        if (currentOperation is not { IsCancellationRequested: false } cancellation)
            return;
        cancelOperation.Enabled = false;
        UpdateStatus("Cancelling setup…");
        dependencyPreparationCancellation.Cancel();
        _ = cancellation.CancelAsync();
    }

    private void ShowWorkingProgress(bool visible)
    {
        footer.SuspendLayout();
        stepColumn.Width = visible ? LogicalToDeviceUnits(114) : 0;
        progressRow.Height = visible ? LogicalToDeviceUnits(13) : 0;
        progress.Visible = stepStatus.Visible = visible;
        footer.ResumeLayout();
        ResizeFooter();
    }

    private void UpdateStatus(string? message)
    {
        status.Text = message ?? "";
        ResizeFooter();
    }

    private void ResizeFooter()
    {
        var visible = busy || status.Text.Length > 0;
        var width = Math.Max(1, ClientSize.Width - footer.Padding.Horizontal - (int)stepColumn.Width);
        var textHeight = TextRenderer.MeasureText(status.Text, status.Font, new Size(width, int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        var height = footer.Padding.Vertical + Math.Max(LogicalToDeviceUnits(24), textHeight) + (int)progressRow.Height;
        if (footer.Visible == visible && footer.Height == height)
            return;

        footer.Height = height;
        footer.Visible = visible;
        ResizeToStep(accounts.Visible ? accounts : project);
    }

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
