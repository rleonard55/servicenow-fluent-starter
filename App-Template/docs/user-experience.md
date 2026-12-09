# User experience

## App icon

- Generate an app-specific icon that reflects the app's purpose and is recognizable to its intended users. Include the proposed icon in the design review and obtain user agreement before adopting it.
- Keep the design simple, visually consistent with the app, and legible at small sizes and on the backgrounds where it appears. Store the approved icon as an app-owned asset in project source.
- Verify the supported icon formats, sizes, and configuration against the pinned SDK and target release. Configure the icon on the app and applicable navigation surfaces where supported, and verify its appearance with the intended roles. Preserve the approval boundary for any shared-resource changes.

## All menu navigation

- Give the app its own entry in the ServiceNow All menu, using a title users can recognize. Make it visible to the app user and admin roles by default.
- Use clear, user-facing labels for menu items and modules. Organize and group them by user intent and related business tasks, with common tasks first. Make each group's purpose obvious and keep administrative configuration together. Avoid technical table names or vague labels unless they are meaningful to the audience. Set module visibility for the roles that need each entry.
- Enforce access with ACLs on the underlying records and fields so the same permissions apply when users reach them directly.

## Dashboard and workspace design

- Design dashboards and workspaces to be beautiful, purposeful, and accessible. Use consistent layouts, clear visual hierarchy, readable typography, considered spacing, and restrained color. Align the experience with supported ServiceNow design patterns.
- Give every view an explicit audience and purpose. Make it obvious what question the view answers, what information users should take from it, and what action they can take next. Use descriptive titles, labels, and concise context; explain metrics, time periods, and active filters where needed. Include useful empty states and relevant drill-down paths.
- Review representative views with the user as part of design agreement. Verify the implemented views with the intended roles for clarity, accessibility, and usefulness, as well as data accuracy and access.

## If the app includes a workspace

- Consider a workspace when fulfillers regularly triage, manage, or resolve the app's work. Add one when the workflow warrants that dedicated experience.
- Link the workspace from the app's All menu. Verify that the intended roles can see the link and open the workspace.

### Workspace header search

For each configurable workspace, configure a workspace-specific search context so users can find app records from the search field in the ServiceNow header.

1. In the design, list the searchable tables, record filters, fields users search by, result titles and destinations, and the roles allowed to see each type of record. Include record numbers and common names or titles where users rely on them.
2. Verify the target release supports AI Search for Next Experience and that it is enabled. In the app scope, create or reuse an **Indexed Source** for each intended table. Reuse an approved active source for a shared table. Create **Search Sources** with the workspace's record filters, link them to a workspace-specific **Search Profile**, and publish the profile. Index existing records and check that indexing completes.
3. Under **AI Search > Search Experience > Search Applications**, create a workspace-specific **Search Application Configuration** using AI Search and the published profile. In the workspace's UX application, set the string page property `globalSearchDataConfigId` to that configuration's ID. Use `global_search_configurations` to bind the **Workspace Global Search Configuration** and the workspace's search results route. Enable header search in UI Builder or set `chrome_header.privatePage.searchEnabled` to `true` in the workspace's UX page properties.
4. Keep the search metadata with the scoped app where the target release supports transport. Document any required instance setup, including profile publication and indexing, in the deployment plan. Get approval before changing shared sources, instance-wide search settings, or other shared resources.
5. After an authorized DEV install or upgrade, search from the header with a representative user role. Confirm that the workspace appears in the search context menu, a known record can be found by number and meaningful text, and a result opens the expected workspace record page. Verify that unrelated tables, records and fields excluded by access rules stay out of results and suggestions. Keep this check in the workflow regression suite where ATF supports the interaction and record a manual smoke test otherwise.

[Configure AI Search](https://www.servicenow.com/docs/r/australia/platform-administration/ai-search/configuring-ais.html) · [Add a workspace to the Unified Navigation search context menu](https://www.servicenow.com/docs/r/australia/platform-administration/search-administration/add-app-search-context-polaris-ui.html) · [Enable search for a newly installed workspace](https://www.servicenow.com/docs/r/australia/platform-administration/ai-search/add-new-srch-app-cfg-ais-next-exp.html)

## If the app needs reporting

- Agree on the questions, audience, and delivery needs before choosing a reporting surface. Prefer dynamic views with filtering, sorting, and drill-down in lists, portal pages, or dashboards for day-to-day exploration; make these accessible and understandable to the intended users.
- Native ServiceNow reports are an option, especially when users require reports delivered by email on a regular schedule. Confirm the required report content, recipients, cadence, and target-instance support during planning, and verify the configured delivery when that feature is included in the approved scope.
- Provide a dashboard when a consolidated view of status, workload, or outcomes serves the audience. Apply the dashboard and workspace design rules so each view communicates a clear purpose and useful information.

## Onboarding and help

- Consider first-visit onboarding for each role. Use a setup wizard when users or administrators need to configure the app before using it, and use ServiceNow Guided Tours where supported for walkthroughs of key tasks.
- Provide context-sensitive help for key lists, forms, and records. Configure Help Contexts where supported so the Help icon opens guidance relevant to what the user is viewing.
