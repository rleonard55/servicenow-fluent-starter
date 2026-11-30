# ServiceNow Fluent starter

On Windows x64, download `Install-ServiceNowFluent.exe` from this repository's Releases page and double-click it. The self-contained C# installer adds **ServiceNow Fluent Starter** to the Start menu for the current user. If your Git commit identity is missing, new repos use your GitHub username and GitHub-provided no-reply address as defaults.

The installed wizard checks for stable GitHub releases in the background. Select **Check for updates** in the header to see check and download progress. An update must match GitHub's SHA-256 digest. Select **Restart and update** when it is ready, or let the starter apply it when you close the wizard. The installer shows progress while applying the update.

Open the Start menu app, or choose **Tasks: Run Task**, then **New ServiceNow App** in the source workspace. In VS Code or Antigravity, open the Command Palette and run **Fluent Starter: New ServiceNow App**. The Windows installer registers the command in detected editors. Reload an editor that was open during setup. The command works in an empty window and opens the generated project in that window.

The wizard opens directly to connection setup if needed. Pick a configured ServiceNow connection or enter the new instance name. The wizard adds `.service-now.com` and reads the company's scope prefix. If sign-in is needed, use the browser window that opens and paste its authorization code into the wizard. Click the current instance name to switch connections later.

After setup, enter a display name and choose a parent folder. The wizard suggests a project folder and generates the ServiceNow scope from the selected connection and folder name. The scope is recorded in `now.config.json`. **Local Git only** is the default. Choose a **Publish private GitHub repo** option to create a GitHub repository and push the initial commit. GitHub limits access to the owner and people granted access. The wizard prompts for GitHub sign-in only when publishing. After a successful creation, the wizard remembers your parent folder, repository mode, editor, and planning choice on this computer. Use a fresh project name for each app.

Select **Continue to design** to add an optional description or choose components, such as a catalog item, record producer, or workspace. Use **Plan with** to select a planning agent independently of **Open project in**. If you choose Codex with VS Code, the wizard opens the project and prepares a new chat using the Codex extension if installed. The extension attaches the design brief and copies the planning prompt. Select Plan mode, then paste and send the prompt in Codex to start the conversation. To retry from an existing project, run **Fluent Starter: Start Codex Plan** from the Command Palette. The design brief is saved locally as `DESIGN-BRIEF.md`. Automatic brief tab opening from the Command Palette requires VS Code 1.102 or later. For other editor choices, the wizard can open a new draft in Codex Desktop. Select Plan mode and send the draft there. After reviewing the plan, switch out of Plan mode in the same conversation and ask Codex to implement it. If the GitHub Copilot, Antigravity, or Claude Code CLI is installed, the wizard can launch that CLI in Plan mode. Editor-only choices copy a prompt for you to paste into the selected chat. Choose **Save brief only** to use any other agent. Leave both design inputs blank to create the project without starting a planning session.

Sign in to the planning agent you choose to use its automatic handoff. When you provide design details, the wizard saves `DESIGN-BRIEF.md` locally and excludes it from Git. If planning is cancelled or the agent is unavailable, open the project in your agent, select Plan mode, and ask it to use the brief.

The installer prepares a local cache of the pinned project dependencies. Select **Skip for now** to defer that work to the first project. Each project restores its own copies and commits its own `package-lock.json`, so a clean clone can install with `npm ci`.

Use **Cancel setup** during a long setup operation. Files and repositories already created remain available.

If publishing fails, the local project remains in place. Check the named GitHub repo and `git remote -v` before retrying. If `origin` points to the new private repo, run `git push -u origin main` from the project folder.

When an operation fails, choose **Copy report** in the error dialog to capture the step, app version, and tool diagnostics. The report masks common credentials, ServiceNow instance names, and user profile paths. Review it before sharing.

Under **Open after creation**, choose **VS Code**, **Antigravity IDE**, or **Project folder**. If Antigravity is unavailable, the project opens in File Explorer. To deploy, run `npm run deploy:dev` from the generated project. It builds locally and stops if the build contains only the scaffold. It uses the authentication alias selected during setup. The generated `AGENTS.md` describes the checks to complete before the first DEV deployment. If Codex cannot read the Windows credential store, run `.\node_modules\.bin\now-sdk.cmd auth --list` from a regular PowerShell terminal in the project under the same Windows account. If it lists the expected alias and instance, use that terminal or an approved SDK command that can access the store.

To edit a scoped app already on the selected instance, choose **Import from ServiceNow**, pick the app listed on that instance, and choose its project folder and editor. Import preserves the application scope and ID and creates a local Git repository by default. Select **Convert supported metadata to Fluent** if you want the SDK to convert the imported update records it supports. Other metadata stays in XML. If conversion or its build fails, the wizard restores the original XML and tries the local build again. Open the original repository when the app already has source control history you want to keep. The SDK downloads the metadata for the selected app from the instance into a new folder and verifies a local build. Deploy separately when the changes are ready.

## Build the installer

With the .NET 10 SDK on Windows, run:

```text
dotnet publish Starter/ServiceNowFluent.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

Attach `dist/Install-ServiceNowFluent.exe` to a stable GitHub release. The tag must match the version in the project file, for example `v0.1.1` for version `0.1.1`. The installer includes the .NET runtime. The app calls the official ServiceNow SDK, Git, GitHub CLI, and npm for their respective operations.
