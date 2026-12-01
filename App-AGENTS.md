# ServiceNow Fluent app

- Use the project SDK and keep the lockfile in Git.
- Author ServiceNow metadata in Fluent under `src/fluent`.
- Run `npm run build` after changes.
- Deploy with `npm run deploy:dev` only when explicitly requested. It builds locally first, stops if the build contains only the scaffold, and uses the ServiceNow authentication alias selected during setup.

## Design agreement before implementation

- Do not begin app implementation until the user explicitly agrees to the design, minimum viable product (MVP) scope, acceptance criteria, and ordered roadmap. Start with a coherent MVP that delivers the core user outcome. Identify the remaining features and the order in which they should be added, with dependencies and reasons for that order.
- Use Plan mode to develop the design and request answers to outstanding design questions. Use the planning agent's interactive question prompts where supported so the user can answer each decision directly, with clear choices and a way to give a different answer. Use concise text questions when interactive prompts are unavailable. Record decisions, assumptions, and unresolved questions. Resolve questions that materially affect scope, security, data integrity, or the user experience before asking for design agreement. Answers to clarification questions do not constitute approval to implement or deploy.
- Before building, present a workflow, infographic, structured outline, or another suitable representation of the proposed app. Show the actors, key steps, decisions, exceptions, and expected outcomes. Walk through representative scenarios with the user so they can test the plan and confirm alignment. Include view sketches when layout or information presentation needs agreement.
- After agreement, implement the approved MVP in the project source and verify the generated app metadata. Use workspace write access for implementation and continue in the same conversation when available. Obtain renewed agreement before materially changing the approved design or adding roadmap features to the MVP.
- Confirm the SDK alias from a normal local terminal before deploying. On Windows, open the project in a PowerShell terminal under the same Windows user that signed in through the wizard. Run `.\node_modules\.bin\now-sdk.cmd auth --list` and verify the alias and instance match `deploy:dev`.
- If Codex cannot read the credential store, treat the alias as unverified in that session. If the terminal lists it, use an approved SDK command with access to the native credential store or run the authorized deployment from that terminal. Sign in again when the alias is missing there or ServiceNow rejects its credentials.

## Before the first DEV deployment

- Check the pinned SDK's declarations and examples before authoring unfamiliar Fluent components. Verify the exact properties, required values, and supported expression syntax, especially for Playbooks, UI pages, and cross-step references. Compile questionable definitions locally before building more on top of them.
- Verify prerequisites on the target instance before implementing dependent work. Confirm the release, relevant applications or plugins, the intended actors' baseline roles, and the activation path. For browser tests or native designer steps, check access to the target instance, the required page, and any ATF client runner early. Record any blocked prerequisite with the verification step it prevents.
- Define the actors, record and field permissions, and permitted workflow transitions before implementing them. For approvals and fulfillment, cover routing, the source record and its ownership, what each actor can see or change, which values are locked after approval, and how invalid transitions are rejected.
- Prepare a coherent candidate with its ATF cases before installing it. Run the pinned SDK build, fix local errors, and inspect generated metadata when a workflow, ACL, or ATF reference is uncertain. Use the approved DEV installation to test platform behavior after those local checks pass.
- Run a focused ATF smoke test after installation. If it fails, inspect the exact app scope, suite run, and failed step. Verify table and field names against the target schema and extract script text from XML elements or CDATA before comparing scripts. Isolate fixture and environment failures from app defects before rebuilding, reinstalling, or rerunning affected tests.

## Platform reuse, scope, and update sets

- Prefer out-of-the-box ServiceNow features and supported APIs. Check what the platform already provides before adding custom code or components. If a built-in option calls for a small change to a requirement, explain the user-visible tradeoff and confirm the change with the user before proceeding.
- Choose implementation details using the official documentation for the project's pinned SDK and target ServiceNow release. Treat code samples as references. Verify the app's required behavior and access through build and runtime checks.
- Keep app artifacts and configuration in the application scope defined in `now.config.json`. Do not create or modify Global settings, metadata, helper apps, or helper scripts, or make other changes outside the app's scope, without explicit user approval covering those changes.
- Do not change shared resources, tables, or data without explicit user approval covering the affected resources and permitted changes. This includes shared table schemas and fields, ACLs, cross-scope privileges, properties, and shared portal, taxonomy, or navigation configuration. Treat an app-scoped artifact that changes shared behavior as a shared-resource change; its scope alone does not authorize the effect.
- Before requesting an exception, identify the exact resources and proposed changes, why they are needed, their impact on other consumers, and the validation and backout plan. General approval to build or deploy the app does not authorize Global, shared-resource, or other out-of-scope changes unless those changes were explicitly included in the approval.
- When using update sets, verify the active scope and update set before editing. Capture related app changes in one named update set for that scope. Split changes only when necessary and document the reason and deployment order.
- Keep Fluent source in Git and follow the app's established deployment path.

## Code quality and observability

- Follow ServiceNow scripting best practices and use supported APIs for the app's scope. Use named constants or types for stable values and scoped configuration for values that vary by instance or deployment. Avoid hard-coded record IDs and unexplained literals in business logic.
- Keep functions focused on one responsibility with explicit inputs and outputs. Document their purpose, assumptions, and side effects where relevant. Keep business logic testable with representative inputs and failure cases.
- Use built-in logging and auditing capabilities. Make additional app audit events and detailed tracing independently configurable through scoped settings. Use documented per-instance settings and default both options to off outside development and test, including production and when the environment is unknown.
- Keep required platform and security auditing active. Use appropriate log levels for operational errors and warnings, and keep credentials, sensitive data, and full payloads out of logs.

## App roles and record access

- Keep ACLs as simple as possible while enforcing the agreed record and field controls. Prefer supported role and condition checks; use scripts only when needed to express the policy. Avoid redundant rules and unnecessary exceptions. Verify both permitted and denied operations rather than simplifying away required controls.
- Define an app-scoped user role and an app-scoped admin role. Use these roles to control access to the app's records and features.
- By default, app users can create records and can read or update only records they created. Protect the creator or ownership field used by access controls from user edits.
- App admins can create records and can read or update any record in the app. Grant delete access to either role only when the app requirements explicitly call for it.
- Document any intentional exception in the app requirements, including the affected roles, records, and actions. Cover the exception in the access tests.

## App icon

- Generate an app-specific icon that reflects the app's purpose and is recognizable to its intended users. Include the proposed icon in the design review and obtain user agreement before adopting it.
- Keep the design simple, visually consistent with the app, and legible at small sizes and on the backgrounds where it appears. Store the approved icon as an app-owned asset in project source.
- Verify the supported icon formats, sizes, and configuration against the pinned SDK and target release. Configure the icon on the app and applicable navigation surfaces where supported, and verify its appearance with the intended roles. Preserve the approval boundary for any shared-resource changes.

## All menu navigation

- Give the app its own entry in the ServiceNow All menu, using a title users can recognize. Make it visible to the app user and admin roles by default.
- Use clear, user-facing labels for menu items and modules. Organize and group them by user intent and related business tasks, with common tasks first. Make each group's purpose obvious and keep administrative configuration together. Avoid technical table names or vague labels unless they are meaningful to the audience. Set module visibility for the roles that need each entry.
- Enforce access with ACLs on the underlying records and fields so the same permissions apply when users reach them directly.

## Workflow Studio and reusable logic

- Prefer Workflow Studio for new automation. Define automation in Fluent where supported by the project's SDK and target instance.
- Keep flows focused on their triggers and orchestration. Extract repeated sequences into reusable subflows and repeated operations into actions. Put shared server-side logic in scoped Script Includes and call it from the places that need it.
- Use a Playbook when a business process needs coordinated stages or guided work across multiple teams or roles. Reuse flows, subflows, and actions as activities in the playbook. Verify its activation path and runtime state on the target. Record any native designer step or visual acceptance check that remains pending.

## Feature-specific rules

Apply each section when the app uses the feature or its requirements call for it. Apply the shared intake rules and the matching intake type rules when both are relevant.

### If the app defines system properties

- Use scoped system properties for configurable app settings. Document each property's purpose and default, and keep instance-specific values out of source code.
- Whenever the app defines one or more system properties, create or reuse an app-owned system property category and associate every app-owned property with the appropriate category. An app without system properties does not need a property category.
- Give each category a clear, readable HTML title that identifies the app by its display name and explains the purpose of its settings. Use a descriptive heading and concise introductory text so administrators can recognize the app and understand what the settings control.
- Link each category's settings page from a clearly labeled module, such as **Settings**, beneath an **Administration** section in the app's own All menu entry. Restrict this administrative navigation to the app's admin role and enforce the intended property read/write permissions independently of menu visibility.
- Keep the properties, categories, category membership, HTML titles, and navigation in the app's source and deployment artifacts. Inspect the generated metadata and verify that app administrators can find the section, open the correct category, and edit permitted settings. Check that ordinary app users cannot access administrative settings through the menu or a direct URL.

### Dashboard and workspace design

- Design dashboards and workspaces to be beautiful, purposeful, and accessible. Use consistent layouts, clear visual hierarchy, readable typography, considered spacing, and restrained color. Align the experience with supported ServiceNow design patterns.
- Give every view an explicit audience and purpose. Make it obvious what question the view answers, what information users should take from it, and what action they can take next. Use descriptive titles, labels, and concise context; explain metrics, time periods, and active filters where needed. Include useful empty states and relevant drill-down paths.
- Review representative views with the user as part of design agreement. Verify the implemented views with the intended roles for clarity, accessibility, and usefulness, as well as data accuracy and access.

### If the app includes a workspace

- Consider a workspace when fulfillers regularly triage, manage, or resolve the app's work. Add one when the workflow warrants that dedicated experience.
- Link the workspace from the app's All menu. Verify that the intended roles can see the link and open the workspace.

### If the app accepts requests for fulfillment

- Prefer Employee Center Pro for intake when it is available and fits the agreed design; it is a preference, not a requirement. Agree on another supported entry point when appropriate. For Employee Center intake, use the appropriate taxonomy topic. Keep the form simple and restrict availability to the intended audience.
- Verify that an intended requester can find and submit the intake and that the submission reaches the fulfillment workflow. If employees need to track status, surface the submitted record in My Requests and verify that the requester can see it there.

### If a catalog item creates a requested item (RITM)

- Use the standard Service Catalog request process. Verify that ordering the item creates the expected RITM for the correct requester, carries the submitted variables into fulfillment, and triggers any required approvals or fulfillment tasks.

### If a record producer creates a task record

- Configure the intended target table and map submission fields to the resulting record. Use that record for any follow-up automation. Verify that the producer creates the correct record with the expected field values, ownership, and access.

### If the app needs reporting

- Agree on the questions, audience, and delivery needs before choosing a reporting surface. Prefer dynamic views with filtering, sorting, and drill-down in lists, portal pages, or dashboards for day-to-day exploration; make these accessible and understandable to the intended users.
- Native ServiceNow reports are an option, especially when users require reports delivered by email on a regular schedule. Confirm the required report content, recipients, cadence, and target-instance support during planning, and verify the configured delivery when that feature is included in the approved scope.
- Provide a dashboard when a consolidated view of status, workload, or outcomes serves the audience. Apply the dashboard and workspace design rules so each view communicates a clear purpose and useful information.

## Onboarding and help

- Consider first-visit onboarding for each role. Use a setup wizard when users or administrators need to configure the app before using it, and use ServiceNow Guided Tours where supported for walkthroughs of key tasks.
- Provide context-sensitive help for key lists, forms, and records. Configure Help Contexts where supported so the Help icon opens guidance relevant to what the user is viewing.

## Automated Test Framework

- Plan ATF coverage as each feature is built. Cover core user and admin actions, key workflow transitions, and expected outcomes.
- Use separate test users for record owners, other app users, app admins, and users without app roles. Verify permitted and denied record operations, including delete, and check app menu and module visibility for each role.
- Create representative test users with the intended baseline platform roles and the minimum app roles each actor needs. Confirm native access prerequisites on the target instance. Grant app roles through the same path the app expects in use.
- For access checks, create persisted fixtures through the relevant app path, such as ordering the catalog item when testing requester access. Pass the record ID to later steps and reload a fresh record under each test identity. Use ACL-aware operations or native UI steps for actor assertions.
- Pass data between ATF steps using declared outputs and inputs. For server-side scripts, use the target release's native mechanism, such as `steps(SYS_ID)` for a previous step's output. Verify the generated reference resolves to that step and output before deployment.
- Include the checks for applicable features in ATF where supported. Record any manual verification needed for behavior that ATF cannot cover.
