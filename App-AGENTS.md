# ServiceNow Fluent app

- Use the project SDK and keep the lockfile in Git.
- Author ServiceNow metadata in Fluent under `src/fluent`.
- Run `npm run build` after changes.
- Deploy with `npm run deploy:dev` only when explicitly requested. It builds locally first, stops if the build contains only the scaffold, and uses the ServiceNow authentication alias selected during setup.

## From planning to implementation

- Review the plan, implement it in the project source, and verify the generated app metadata before deployment. If the planning chat is read-only, continue in a local session with workspace write access. If it stays read-only, start a new write-enabled chat in this folder and provide the reviewed plan and design brief.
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
- Keep app artifacts and configuration in the application scope defined in `now.config.json`. Get explicit approval before changing Global settings or metadata, creating Global helper apps or scripts, or making other changes outside the app's scope.
- When using update sets, verify the active scope and update set before editing. Capture related app changes in one named update set for that scope. Split changes only when necessary and document the reason and deployment order.
- Keep Fluent source in Git and follow the app's established deployment path.

## Code quality and observability

- Follow ServiceNow scripting best practices and use supported APIs for the app's scope. Use named constants or types for stable values and scoped configuration for values that vary by instance or deployment. Avoid hard-coded record IDs and unexplained literals in business logic.
- Keep functions focused on one responsibility with explicit inputs and outputs. Document their purpose, assumptions, and side effects where relevant. Keep business logic testable with representative inputs and failure cases.
- Use built-in logging and auditing capabilities. Make additional app audit events and detailed tracing independently configurable through scoped settings. Use documented per-instance settings and default both options to off outside development and test, including production and when the environment is unknown.
- Keep required platform and security auditing active. Use appropriate log levels for operational errors and warnings, and keep credentials, sensitive data, and full payloads out of logs.

## App roles and record access

- Define an app-scoped user role and an app-scoped admin role. Use these roles to control access to the app's records and features.
- By default, app users can create records and can read or update only records they created. Protect the creator or ownership field used by access controls from user edits.
- App admins can create records and can read or update any record in the app. Grant delete access to either role only when the app requirements explicitly call for it.
- Document any intentional exception in the app requirements, including the affected roles, records, and actions. Cover the exception in the access tests.

## All menu navigation

- Give the app its own entry in the ServiceNow All menu, using a title users can recognize. Make it visible to the app user and admin roles by default.
- Use clear module names and put common user tasks first. Group administrative modules so app admins can easily reach the configuration and components they manage. Set module visibility for the roles that need each entry.
- Enforce access with ACLs on the underlying records and fields so the same permissions apply when users reach them directly.

## Workflow Studio and reusable logic

- Prefer Workflow Studio for new automation. Define automation in Fluent where supported by the project's SDK and target instance.
- Keep flows focused on their triggers and orchestration. Extract repeated sequences into reusable subflows and repeated operations into actions. Put shared server-side logic in scoped Script Includes and call it from the places that need it.
- Use a Playbook when a business process needs coordinated stages or guided work across multiple teams or roles. Reuse flows, subflows, and actions as activities in the playbook. Verify its activation path and runtime state on the target. Record any native designer step or visual acceptance check that remains pending.
- Use scoped system properties for configurable app settings. Document each property's purpose and default, and keep instance-specific values out of source code.

## Feature-specific rules

Apply each section when the app uses the feature or its requirements call for it. Apply the shared intake rules and the matching intake type rules when both are relevant.

### If the app includes a workspace

- Consider a workspace when fulfillers regularly triage, manage, or resolve the app's work. Add one when the workflow warrants that dedicated experience.
- Link the workspace from the app's All menu. Verify that the intended roles can see the link and open the workspace.

### If the app accepts requests for fulfillment

- Make the intake available in Employee Center Pro under the appropriate taxonomy topic. Keep the form simple and restrict availability to the intended audience.
- Verify that an intended requester can find and submit the intake and that the submission reaches the fulfillment workflow. If employees need to track status, surface the submitted record in My Requests and verify that the requester can see it there.

### If a catalog item creates a requested item (RITM)

- Use the standard Service Catalog request process. Verify that ordering the item creates the expected RITM for the correct requester, carries the submitted variables into fulfillment, and triggers any required approvals or fulfillment tasks.

### If a record producer creates a task record

- Configure the intended target table and map submission fields to the resulting record. Use that record for any follow-up automation. Verify that the producer creates the correct record with the expected field values, ownership, and access.

### If the app needs reporting

- Provide a dashboard when users or administrators need status, workload, or outcome reporting. Match the dashboard to what its audience needs to monitor.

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
