# Application design

## Design agreement before implementation

- Do not begin app implementation until the user explicitly agrees to the design, minimum viable product (MVP) scope, acceptance criteria, and ordered roadmap. Start with a coherent MVP that delivers the core user outcome. Identify the remaining features and the order in which they should be added, with dependencies and reasons for that order.
- Use a planning phase (Plan mode if available) to develop the design and request answers to outstanding design questions. Use the planning agent's interactive question prompts where supported so the user can answer each decision directly, with clear choices and a way to give a different answer. Use concise text questions when interactive prompts are unavailable. Record decisions, assumptions, and unresolved questions. Resolve questions that materially affect scope, security, data integrity, or the user experience before asking for design agreement. Answers to clarification questions do not constitute approval to implement or deploy.
- Before building, present a workflow, infographic, structured outline, or another suitable representation of the proposed app. Show the actors, key steps, decisions, exceptions, and expected outcomes. Walk through representative scenarios with the user so they can test the plan and confirm alignment. Include view sketches when layout or information presentation needs agreement.
- After agreement, implement the approved MVP in the project source and verify the generated app metadata. Implement only in the authorized project working tree. Obtain renewed agreement before materially changing the approved design or adding roadmap features to the MVP.

## Business Application registration

- For each new scoped app, create or reuse one CMDB Business Application record in `cmdb_ci_business_app`. Record the accountable **Business owner** and the **Managed by group** responsible for the app. The business owner decides on material workflow changes and is accountable for communicating them. Include this registration and its shared CMDB impact in the approved app design.
- In the Business Applications list, select only the intended record. In the app's scope, choose **Create Application File** and set **Load When** to **New Install**. Keep the resulting Metadata Snapshot in the app source and release artifact. A standard first install must load the Business Application without selecting demo data.
- Before packaging, reconcile the record against the target CMDB so an existing Business Application is reused. Resolve any instance-specific user and group references through the authorized CMDB process. Keep later ownership changes in the CMDB. When an approved change belongs in the first-install data, refresh the existing snapshot in the same scope and load mode. For an existing installation that lacks the record, use an approved one-time CMDB registration because **New Install** snapshots load only on first install.

### Business Application field checklist

Confirm these values in the approved design and enter them in the Business Applications view. Use the field labels and choices that are active on the target instance.

| Field | Value to enter |
| --- | --- |
| Name and Description | Use the app's agreed business name and summarize the process it supports, who uses it, and what it delivers. |
| Department | Select the existing department responsible for the business process. |
| Business owner | Select the person accountable for business change decisions and communications. |
| Managed by group | Select the group that manages the app's operation and lifecycle. |
| IT Application owner and Support group | When assigned, record the accountable IT owner and the team responsible for day-to-day support. |
| User base | Select the range that matches the active end-user count. During design, record the expected range as an estimate and verify it after rollout. |
| Application URL | For apps with a user-facing entry point, use the approved production entry point once it is available. |
| Life Cycle Stage and Life Cycle Stage Status | Record the actual lifecycle. Use **Operational / In Use** for an app confirmed in active production use and verify the Install Status is consistent. |
| Business criticality and Data classification | Confirm the applicable values with the accountable business or data owner using the organization's definitions. |
| Uses AI | If this field exists, confirm the value against the app's actual behavior. |

For a custom scoped app built in-house on a ServiceNow cloud instance, use these defaults where they match the deployment:

| Field | Default |
| --- | --- |
| Application type | **Homegrown** for an app built in-house. |
| Platform | **ServiceNow** for an app running on the ServiceNow platform. |
| Install type | **Cloud** for a ServiceNow cloud deployment. Use the applicable hosting choice for other deployments. |
| Architecture type and Platform Host | Use **Platform Application** when a valid ServiceNow Platform Host record can be selected. If the app runs in a browser and the platform host is not modeled, use **Web Based** and record the missing host link. |
| Technology stack | Enter a value when an available choice describes the actual stack. |

For any app-specific value still pending, record who will confirm it in `DESIGN.md`. Before packaging, verify the resolved fields on the Business Application and identify which values can be carried safely in the first-install snapshot.

[ServiceNow Business Application form](https://www.servicenow.com/docs/r/australia/application-portfolio-management/eaw-business-application-form.html) · [Create application files for application data](https://www.servicenow.com/docs/r/application-development/t_IncludeApplicationData.html)
