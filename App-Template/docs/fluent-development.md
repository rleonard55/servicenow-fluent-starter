# Fluent development

## SDK orientation in VS Code and hosted sessions

- For each project, inspect the installed SDK version and run the pinned SDK's `explain quickstart --list --format=raw`, `explain fluent-language --list --format=raw` and `--help` commands if supported. Read all returned orientation topics and `keys-file` using `explain <topic> --format=raw`. From a Windows PowerShell terminal at the application root, use `.\node_modules\.bin\now-sdk.cmd`. In a Unix shell, use `./node_modules/.bin/now-sdk`. Verify the executable and command syntax in the current environment.
- Before using unfamiliar SDK subcommands, inspect their help and relevant version-matched documentation. If the pinned SDK lacks `explain`, use its bundled declarations and official release-appropriate documentation. Do not upgrade without approval.
- Use repository scripts and authorized tools. In a hosted session, verify tool, network, browser, and credential access independently of the local VS Code terminal. If access is unavailable, report the specific blocker and continue with safe offline work.
- Keep environment setup limited to toolchain and dependency preparation; never deploy, perform instance writes, or persist secrets in setup scripts, repository files, logs or cached artifacts. Use approved runtime authentication only; never print secret values. Setup success is not proof of agent-phase network or credential availability.

## Project conventions

- Use the project-pinned `@servicenow/sdk` and dependency lockfile. Install dependencies using the project's documented package manager and frozen-lockfile mechanism (for npm, `npm ci` when a lockfile exists). Do not silently upgrade dependencies or generate a new lockfile to bypass failures.
- Author metadata in `src/fluent` when consistent with the project layout. Keep source and lockfiles in Git. Preserve metadata identifiers and keys; never remove a metadata definition or change its identity without confirming intended deletion or migration behavior with the user.
- Check the pinned SDK's declarations and examples before authoring unfamiliar Fluent components. Verify the exact properties, required values, and supported expression syntax, especially for Playbooks, UI pages, and cross-step references. Compile questionable definitions in the project environment before building more on top of them.

## Platform reuse and update sets

- Prefer out-of-the-box ServiceNow features and supported APIs. Check what the platform already provides before adding custom code or components. If a built-in option calls for a small change to a requirement, explain the user-visible tradeoff and confirm the change with the user before proceeding.
- Choose implementation details using the official documentation for the project's pinned SDK and target ServiceNow release. Treat code samples as references. Verify the app's required behavior and access through build and runtime checks.
- When using update sets, verify the active scope and update set before editing. Capture related app changes in one named update set for that scope. Split changes only when necessary and document the reason and deployment order.
- Keep Fluent source in Git and follow the app's established deployment path.
