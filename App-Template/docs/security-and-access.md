# Security and access

## Scope and shared resources

- Keep app artifacts and configuration in the application scope defined in `now.config.json`. Do not create or modify Global settings, metadata, helper apps, or helper scripts, or make other changes outside the app's scope, without explicit user approval covering those changes.
- Do not change shared resources, tables, or data without explicit user approval covering the affected resources and permitted changes. This includes shared table schemas and fields, ACLs, cross-scope privileges, properties, and shared portal, taxonomy, or navigation configuration. Treat an app-scoped artifact that changes shared behavior as a shared-resource change; its scope alone does not authorize the effect.
- Before requesting an exception, identify the exact resources and proposed changes, why they are needed, their impact on other consumers, and the validation and backout plan. General approval to build or deploy the app does not authorize Global, shared-resource, or other out-of-scope changes unless those changes were explicitly included in the approval.

## App roles and record access

- Keep ACLs as simple as possible while enforcing the agreed record and field controls. Prefer supported role and condition checks; use scripts only when needed to express the policy. Avoid redundant rules and unnecessary exceptions. Verify both permitted and denied operations rather than simplifying away required controls.
- Define an app-scoped user role and an app-scoped admin role. Use these roles to control access to the app's records and features.
- By default, app users can create records and can read or update only records they created. Protect the creator or ownership field used by access controls from user edits.
- App admins can create records and can read or update any record in the app. Grant delete access to either role only when the app requirements explicitly call for it.
- Document any intentional exception in the app requirements, including the affected roles, records, and actions. Cover the exception in the access tests.

- Define the actors, record and field permissions, and permitted workflow transitions before implementing them. For approvals and fulfillment, cover routing, the source record and its ownership, what each actor can see or change, which values are locked after approval, and how invalid transitions are rejected.
