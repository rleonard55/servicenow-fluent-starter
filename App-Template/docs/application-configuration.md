# Application configuration

## If the app defines system properties

- Use scoped system properties for configurable app settings. Document each property's purpose and default, and keep instance-specific values out of source code.
- Whenever the app defines one or more system properties, create or reuse an app-owned system property category and associate every app-owned property with the appropriate category. An app without system properties does not need a property category.
- Give each category a clear, readable HTML title that identifies the app by its display name and explains the purpose of its settings. Use a descriptive heading and concise introductory text so administrators can recognize the app and understand what the settings control.
- Link each category's settings page from a clearly labeled module, such as **Settings**, beneath an **Administration** section in the app's own All menu entry. Restrict this administrative navigation to the app's admin role and enforce the intended property read/write permissions independently of menu visibility.
- Keep the properties, categories, category membership, HTML titles, and navigation in the app's source and deployment artifacts. Inspect the generated metadata and verify that app administrators can find the section, open the correct category, and edit permitted settings. Check that ordinary app users cannot access administrative settings through the menu or a direct URL.

## Observability

- Use built-in logging and auditing capabilities. Make additional app audit events and detailed tracing independently configurable through scoped settings. Use documented per-instance settings and default both options to off outside development and test, including production and when the environment is unknown.
- Keep required platform and security auditing active. Use appropriate log levels for operational errors and warnings, and keep credentials, sensitive data, and full payloads out of logs.
