# Workflow automation

## Workflow Studio and reusable logic

- Prefer Workflow Studio for new automation. Define automation in Fluent where supported by the project's SDK and target instance.
- Keep flows focused on their triggers and orchestration. Extract repeated sequences into reusable subflows and repeated operations into actions. Put shared server-side logic in scoped Script Includes and call it from the places that need it.
- Use a Playbook when a business process needs coordinated stages or guided work across multiple teams or roles. Reuse flows, subflows, and actions as activities in the playbook. Verify its activation path and runtime state on the target. Record any native designer step or visual acceptance check that remains pending.

For approvals and fulfillment, also apply security-and-access.md and testing-and-deployment.md.
