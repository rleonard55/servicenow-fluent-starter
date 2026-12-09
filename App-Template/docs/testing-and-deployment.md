# Testing and deployment

## Build, authentication and deployment boundaries

- Run `npm run build` from the application root when that script exists; otherwise inspect the actual project scripts and use the documented equivalent. Inspect generated metadata and run relevant tests. Do not claim a build passed unless executed successfully.
- Source changes, builds, live-instance reads, runtime tests that create records, and deployments are separate activities. Use authorized read access only for instance inspection. Do not perform instance writes, install applications, run mutating ATF tests, or deploy unless explicitly authorized for the target and activity.
- Use `npm run deploy:dev` only if it exists, its implementation has been inspected, and deployment is explicitly requested. Verify that it builds first and rejects scaffold-only output, or enforce equivalent checks before invoking an approved deployment. Confirm scope, target instance, release, authentication alias and intended changes. Use SDK auth help and alias listing in the current execution environment; an alias configured on another machine is not evidence of current access.
- On Windows, open a PowerShell terminal at the application root under the same Windows account used for Starter sign-in. Run `.\node_modules\.bin\now-sdk.cmd auth --list` and match the alias and instance to `deploy:dev`. If an agent cannot read the credential store, verify the alias from that terminal before asking the user to sign in again. Use an authorized execution environment with access to those credentials for deployment.
- Never bypass authentication or network restrictions. If cloud deployment cannot be verified, provide the validated source, build results and exact remaining steps for an authorized operator. Never infer TEST or PROD authorization from DEV approval. Do not deploy to TEST or PROD under these workspace defaults without separate explicit authorization and an approved release path.

## Before the first DEV deployment

- Check the pinned SDK's declarations and examples before authoring unfamiliar Fluent components. Verify the exact properties, required values, and supported expression syntax, especially for Playbooks, UI pages, and cross-step references. Compile questionable definitions in the project environment before building more on top of them.
- Verify prerequisites on the target instance before implementing dependent work. Confirm the release, relevant applications or plugins, the intended actors' baseline roles, and the activation path. For browser tests or native designer steps, check access to the target instance, the required page, and any ATF client runner early. Record any blocked prerequisite with the verification step it prevents.
- Define the actors, record and field permissions, and permitted workflow transitions before implementing them. For approvals and fulfillment, cover routing, the source record and its ownership, what each actor can see or change, which values are locked after approval, and how invalid transitions are rejected.
- Prepare a coherent candidate with its ATF cases before installing it. Run the pinned SDK build, fix build errors, and inspect generated metadata when a workflow, ACL, or ATF reference is uncertain. Use the approved DEV installation to test platform behavior after those build checks pass.
- Run a focused ATF smoke test after installation. If it fails, inspect the exact app scope, suite run, and failed step. Verify table and field names against the target schema and extract script text from XML elements or CDATA before comparing scripts. Isolate fixture and environment failures from app defects before rebuilding, reinstalling, or rerunning affected tests.

## Verify the Business Application package

- Inspect the release artifact for exactly one scoped Metadata Snapshot for the intended Business Application. Verify the target table and record identity in the payload, and verify **New Install** as the load mode (`unload`). On an authorized clean test instance, perform a standard first install and confirm the record exists exactly once with the expected identity. Verify that an upgrade preserves the existing Business Application and its ownership. Record package inspection, first-install behavior, and upgrade behavior as separate checks.

## Automated Test Framework

- Build an app-specific Automated Test Framework (ATF) suite for the core workflows of each new app. For existing apps, reuse or establish the suite and add coverage when a change affects a core journey or exposes a gap. Use the normal entry point and intended user role, including Employee Center for requester-facing workflows. Verify that a successful journey produces the expected persisted record and downstream outcome. Cover a meaningful rejection or failure path, such as missing required evidence or a denied transition.
- Use synthetic users and records in an authorized non-production instance. For workflows that send notifications or invoke integrations, verify the intended output with delivery isolated from real recipients and systems. Run the focused workflow suite after an authorized install or upgrade and record the suite result.
- Use separate test users for record owners, other app users, app admins, and users without app roles. Verify permitted and denied record operations, including delete, and check app menu and module visibility for each role.
- Create representative test users with the intended baseline platform roles and the minimum app roles each actor needs. Confirm native access prerequisites on the target instance. Grant app roles through the same path the app expects in use.
- For access checks, create persisted fixtures through the relevant app path, such as ordering the catalog item when testing requester access. Pass the record ID to later steps and reload a fresh record under each test identity. Use ACL-aware operations or native UI steps for actor assertions.
- Pass data between ATF steps using declared outputs and inputs. For server-side scripts, use the target release's native mechanism, such as `steps(SYS_ID)` for a previous step's output. Verify the generated reference resolves to that step and output before deployment.
- Include the checks for applicable features in ATF where supported. Record any manual verification needed for behavior that ATF cannot cover.

## Completion and handoff

- Report the project and scope, approved outcome, files changed, checks executed and results, and remaining prerequisites or manual steps. Distinguish static review, compilation, generated metadata inspection, instance installation and runtime/ATF evidence. A successful build is not proof of runtime behavior.
- Record material assumptions, unresolved decisions, access limitations, and any security, migration, rollback or operational risks. For deployment candidates, identify the intended backout approach and validation criteria. Do not claim blocked or unexecuted checks passed.
- Leave a focused, reviewable Git diff and a concise handoff. Commit, push, or merge only when authorized.
