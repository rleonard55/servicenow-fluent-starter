# ServiceNow Fluent starter

On Windows x64, download `Install-ServiceNowFluent.exe` from this repository's Releases page and double-click it. The self-contained C# installer adds **ServiceNow Fluent Starter** to the Start menu for the current user. If your Git commit identity is missing, new repos use your GitHub username and GitHub-provided no-reply address as defaults.

The installed wizard checks for stable GitHub releases in the background, downloads and verifies them, and applies a ready update when you close the wizard. A manual **Check for updates** checks availability first and tells you whether an update is available. Choose **Apply update and restart** to download or reuse the verified installer and restart, or choose **Not now** to continue working. Cancelling the manual check or download does not cancel the automatic updater; an automatically prepared update can still install when you close the app. Every installer must match GitHub's SHA-256 digest and the selected release version. The installer shows progress while applying the update.

Open the Start menu app, or choose **Tasks: Run Task**, then **New ServiceNow App** in the source workspace. In VS Code or Antigravity, open the Command Palette and run **Fluent Starter: New ServiceNow App**. The Windows installer registers the command in detected editors. Reload an editor that was open during setup. The command works in an empty window and opens the generated project in that window.

The wizard opens directly to connection setup if needed. Pick a configured ServiceNow connection or enter the new instance name. The wizard adds `.service-now.com` and reads the company's scope prefix. If sign-in is needed, use the browser window that opens and paste its authorization code into the wizard. Click the current instance name to switch connections later.

After setup, enter a display name and choose a parent folder. The wizard suggests a project folder and generates the ServiceNow scope from the selected connection and folder name. The scope is recorded in `now.config.json`. **Local Git only** is the default. Choose a **Publish private GitHub repo** option to create a GitHub repository and push the initial commit. GitHub limits access to the owner and people granted access. The wizard prompts for GitHub sign-in only when publishing. After a successful creation, the wizard remembers your parent folder, repository mode, editor, and planning choice on this computer. Use a fresh project name for each app.

Select **Continue to design** to add an optional description or choose components, such as a catalog item, record producer, or workspace. Use **Plan with** to select a planning agent independently of **Open project in**. If you choose Codex with VS Code, the wizard opens the project and starts the first turn in Plan mode. Follow progress in the ServiceNow Fluent Plan output channel. VS Code opens the saved Codex conversation after the first response. To retry from an existing project, run **Fluent Starter: Start Codex Plan** from the Command Palette. The design brief is saved locally as `DESIGN-BRIEF.md`. Automatic brief tab opening from the Command Palette requires VS Code 1.102 or later. For other editor choices, the wizard can open a new draft in Codex Desktop. Select Plan mode and send the draft there. After reviewing the plan, switch out of Plan mode in the same conversation and ask Codex to implement it. If the GitHub Copilot, Antigravity, or Claude Code CLI is installed, the wizard can launch that CLI in Plan mode. Editor-only choices copy a prompt for you to paste into the selected chat. Choose **Save brief only** to use any other agent. Leave both design inputs blank to create the project without starting a planning session.

Sign in to the planning agent you choose to use its automatic handoff. During automatic Codex planning in VS Code, unresolved design decisions appear as choice or text prompts. Choose an answer or select **Write an answer…** to provide your own. Cancelling a question cancels planning without choosing a default. The starter pauses its response timeout while you answer. These answers clarify the design; implementation and deployment still require explicit approval. When you provide design details, the wizard saves `DESIGN-BRIEF.md` locally and excludes it from Git. If planning is cancelled or the agent is unavailable, open the project in your agent, select Plan mode, and ask it to use the brief.

The installer prepares a local cache of the pinned project dependencies. When the matching starter release includes a recipe-specific dependency ZIP, setup verifies its GitHub SHA-256 digest, size, paths, and frozen lockfile before using it. An absent or rejected download falls back to pinned `npm ci`. Select **Skip for now** to defer that work to the first project. Each project restores its own copies and commits its own `package-lock.json`, so a clean clone can install with `npm ci`. See [dependency asset preparation](Tools/DependencyArtifact/README.md) before publishing this optional asset.

The standard base scaffold uses a bundled, tested dependency lockfile. A cache miss installs that graph with `npm ci`; dependency mismatches fail rather than silently changing the graph. Canonical cache keys ignore JSON property ordering. Custom manifests, project npm configuration, and imported apps retain their normal setup path. See [the dependency recipe](Starter/Dependencies/README.md) for version and update instructions.

The workstation SDK uses this same reviewed graph, including the security overrides, in a directory bound to the recipe identity. After a recipe update, explicit setup prepares that qualified SDK instead of reusing the older vendor graph. It can restore the verified cache or use frozen `npm ci`. Previous SDK directories and saved credentials are preserved; existing projects need their own reviewed dependency update. See [dependency hardening and migration](docs/dependency-hardening.md).

On the same drive, dependencies are extracted beside the local cache before being moved into the project, keeping temporary extraction work outside synced project folders. Projects on another drive use staging beside the project. Dependency restore or installation finishes before Git commit and editor handoff.

While the wizard is open, it can prepare one dependency folder from the existing local archive without running npm or accessing the network. The project screen shows preparation progress, readiness, or the need for first-project setup. On the same drive, project creation consumes that prepared folder instead of extracting again. Preparation is replenished after successful creation and cancelled when setup is cancelled or the wizard closes; closing waits for cleanup. This moves preparation ahead of Create rather than removing its cost. The prepared folder uses approximately 300 MB of additional disk space with the current recipe. Each project receives independent files and a personalized lockfile. New apps retain fresh SDK-generated identities; imports preserve the selected app's identity.

New projects use the pinned SDK's `ProjectFactory` API and bundled base template directly. This avoids the CLI's SDK update check, unrelated template-package availability checks, and repeated ServiceNow prefix lookup during scaffolding. Connection setup still establishes the company prefix. Scaffolding validates the generated app identity and package configuration, then restores dependencies. It does not build the empty scaffold before committing or opening the project. Run `npm run build` after implementation; deployment scripts still build and reject scaffold-only output. Imports continue to require a successful local build before creation finishes.

If Node and the SDK are already installed, the wizard loads the SDK in one local helper while you enter project details. Each request creates a fresh app identity in an empty folder. The helper stops after successful creation, setup cancellation, wizard close, ten idle minutes, or 32 requests. Failed submitted requests are never automatically retried because they may have written files. Startup and requests have a 45-second timeout. The measured helper working set was about 210 MiB; this trades temporary memory for faster scaffolding. See [the implementation measurements](docs/benchmarks/2026-12-01-creation-improvements.md).

Missing Node.js, Git, and GitHub CLI downloads run concurrently when needed, with each download still verified against its SHA-256 checksum. Setup waits for all installers to stop after cancellation or failure.

Use **Cancel setup** during a long setup operation. Files and repositories already created remain available.

If publishing fails, the local project remains in place. Check the named GitHub repo and `git remote -v` before retrying. If `origin` points to the new private repo, run `git push -u origin main` from the project folder.

When an operation fails, choose **Copy report** in the error dialog to capture the step, app version, and tool diagnostics. The report masks common credentials, ServiceNow instance names, and user profile paths. Review it before sharing.

Antigravity's extension CLI can exit with code 134 after installing the command extension and reporting an `antigravityAnalytics` registration error. The starter accepts this specific outcome only when Antigravity's native extension lookup succeeds and the installed manifest and script match the bundled extension. Other failures remain errors. Reload an editor that was open during setup to make the commands available.

Under **Open after creation**, choose **VS Code**, **Antigravity IDE**, or **Project folder**. If Antigravity is unavailable, the project opens in File Explorer. To deploy, run `npm run deploy:dev` from the generated project. It builds locally and stops if the build contains only the scaffold. It uses the authentication alias selected during setup. The generated `AGENTS.md` describes the checks to complete before the first DEV deployment. If Codex cannot read the Windows credential store, run `.\node_modules\.bin\now-sdk.cmd auth --list` from a regular PowerShell terminal in the project under the same Windows account. If it lists the expected alias and instance, use that terminal or an approved SDK command that can access the store.

To edit a scoped app already on the selected instance, choose **Import from ServiceNow**, pick the app listed on that instance, and choose its project folder and editor. Import preserves the application scope and ID and creates a local Git repository by default. Select **Convert supported metadata to Fluent** if you want the SDK to convert the imported update records it supports. Other metadata stays in XML. If conversion or its build fails, the wizard restores the original XML and tries the local build again. Open the original repository when the app already has source control history you want to keep. The SDK downloads the metadata for the selected app from the instance into a new folder and verifies a local build. Deploy separately when the changes are ready.

## Work in a generated VS Code project

New and imported projects include the [Fluent application framework](App-Template/AGENTS.md) in their initial commit. Open the application folder itself in VS Code so Codex and GitHub Copilot can use the root `AGENTS.md`. It routes agents to the standards in `docs/` as work moves from design to implementation and validation. Use `templates/` to start project records as needed. See `patterns/` for the reference catalog and `tests/agent-regression.md` for manual agent evaluation cases.

Run **Tasks: Run Task → ServiceNow: Project Preflight** or `node scripts/preflight.mjs` from the application folder. The task requires Node and Git on the VS Code session's `PATH`. It checks the instruction links, local Git state, and evidence of SDK setup entirely offline. See [preflight usage](App-Template/scripts/README.md) for how to interpret its JSON result. The starter embeds these files in the installer. Projects created with an earlier version keep their existing files.

### Keep shared guidance in sync

The companion Fluent workspace maintains the shared application standards for hosted development. Starter ships those standards from [App-Template](App-Template/) in projects created or imported on Windows. When shared application guidance changes in either repository, update its counterpart in the same review cycle. Compare the two changes and merge them together. Keep Windows and editor setup instructions in Starter and hosted setup instructions in the workspace.

## Build the installer

With the .NET 10 SDK on Windows, run:

```text
dotnet publish Starter/ServiceNowFluent.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

Attach `dist/Install-ServiceNowFluent.exe` to a stable GitHub release. The tag must match the version in the project file, for example `v0.1.1` for version `0.1.1`. The installer includes the .NET runtime. The app calls the official ServiceNow SDK, Git, GitHub CLI, and npm for their respective operations.

## Test project setup

```text
dotnet run --project Tests/ToolSetup/ToolSetup.Tests.csproj
dotnet run --project Tests/ProjectDependencyCache/ProjectDependencyCache.Tests.csproj
dotnet run --project Tests/ScaffoldWorker/ScaffoldWorker.Tests.csproj
dotnet run --project Tests/SdkToolchain/SdkToolchain.Tests.csproj
dotnet run --project Tests/WizardLifecycle/WizardLifecycle.Tests.csproj
dotnet run --project Tests/AppTemplate/AppTemplate.Tests.csproj
```

These tests exercise concurrent installer coordination, dependency-cache restore, helper process lifecycle, and wizard cancellation using isolated fixtures and invisible window handles. They cover prepared-folder claims, independent concurrent projects, frozen recipe validation, verified release downloads through an HTTP fixture, cancellation, failure cleanup, file integrity, progress, cache eligibility, invalid archives, and custom-manifest preservation. They do not download tools, run npm, or access ServiceNow.

The app template test uses Node and Git on `PATH` to verify the embedded framework, VS Code task, and preflight checks in a disposable generated project layout.

To qualify dependency security fixes and workstation SDK migration, use the isolated installed recipe project and matching dependency asset described in [the hardening checks](docs/dependency-hardening.md#reproduce-the-checks). These opt-in checks exercise real package consumers, bounded malformed inputs, a frozen SDK restore, cancellation, and repeat setup without modifying the installed toolchain or credentials.

To measure real SDK setup, opt into the benchmark using an existing dependency ZIP, the pinned Node executable, the installed SDK entry point, and a disposable project parent:

```text
dotnet run --project Tests/ProjectDependencyCache/ProjectDependencyCache.Tests.csproj -- --benchmark <cache.zip> <node.exe> <sdk/bin/index.js> <project-parent>
```

This copies the archive into an isolated temporary cache, generates two disposable SDK apps using the production scaffolding helper, measures scaffolding and cold and prepared restores separately, verifies both dependency trees byte for byte, checks distinct app IDs, and builds the prepared app locally as a recipe qualification check. It also runs an offline `npm ci` and verifies that the bundled lockfile stays unchanged; this requires the packages to exist in npm's local cache. Scaffolding does not access ServiceNow or npm. No app is installed or deployed to ServiceNow. All benchmark folders are removed afterward. Run the benchmark separately from other tests to avoid distorting timing.

To check scaffolding against an installed pinned SDK in PowerShell:

```powershell
$env:FLUENT_TEST_SDK_ENTRY = '<sdk>/bin/index.js'
node --test Tests/scaffolding.test.cjs
```

These tests check offline generation, compare every scaffold file with the pinned CLI output except for the fresh app ID, verify independent identities, and check rejection of invalid package names. They also exercise the real warmed helper and its refusal to overwrite an occupied folder. They do not install dependencies, build, or deploy an app.

For timings of each local creation stage, use the opt-in [creation benchmark](Tests/CreationBenchmark/README.md). See the [v0.1.28 measurements and streamlining priorities](docs/benchmarks/2026-12-01-v0.1.28-creation.md) for cold, prepared, npm fallback, and project-location comparisons.

## Test update checks and consent

```text
dotnet run --project Tests/Updates/Updates.Tests.csproj
```

These checks use synthetic GitHub responses, local binary fixtures, and invisible dialogs. They verify that a manual check does not download or queue installation, that the prompt requires confirmation, and that manual cancellation leaves automatic staging intact. They also cover automatic installation on exit without restart, confirmed restart selection, failed-transfer recovery, version selection, changed release checksums, and partial-download cleanup. No real update is downloaded, applied, or installed. Visible wizard/restart acceptance remains a separate check.

## Test editor command registration

On Windows with the .NET 10 SDK, run:

```text
dotnet run --project Tests/EditorCommands/EditorCommands.Tests.csproj
```

The tests exercise the registration code with an isolated editor process fixture. They cover successful installation, verified recovery from the Antigravity crash, and rejection of missing, mismatched, unregistered, or unverifiable extensions. They do not modify installed editors.

## Test interactive planning

```text
dotnet run --project Tests/CodexPlan/CodexPlan.Tests.csproj
node --test Tests/planning-input.test.cjs
```

These tests exercise the planning transport and editor question handling with process and UI fixtures. They cover answer routing, custom and text answers, cancellation, invalid responses, and rejection of tool permission requests. They do not call a model or access ServiceNow. Validate the visible prompts and completed chat handoff in VS Code separately.
