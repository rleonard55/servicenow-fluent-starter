# ServiceNow JavaScript development standard

Version: 1.0

## Purpose and authority

This specification defines the development requirements for ServiceNow
JavaScript in this project. It applies to new or materially changed functions
in Script Includes, Business Rules, Client Scripts, UI Actions, scheduled scripts,
scripted integrations, and other JavaScript execution surfaces.

The explicit requirements are JSDoc, removal of magic strings, single-concern
functions, contextual logging, try/catch, and dry run enabled by default. These
take precedence over inferred preferences. Apply the requirements to changed
functions without requiring an unrelated rewrite of legacy code.

## Runtime and formatting

- Establish the target scope, execution surface, and JavaScript mode before
  choosing syntax or platform APIs. Client and server capabilities differ.
- Preserve compatibility when changing existing code. Do not introduce `let`,
  `const`, template literals, or other newer syntax without verifying support.
- Use four spaces, semicolons, opening braces on the same line, and braces around
  conditional and loop bodies. Put separate operations on separate lines.
- Prefer single quotes; use double quotes when they make embedded content clearer.
- Use descriptive camelCase variables and methods, PascalCase for new Script
  Include classes, and UPPER_SNAKE_CASE for constants. Preserve existing public
  names and platform-required entry points.
- Prefer strict equality after normalizing types. Parse property values explicitly;
  a nonempty string such as `'false'` is not a Boolean false.

## Single-concern functions and structure

- Each function has one clearly named responsibility. Separate input validation,
  configuration loading, queries, mutation planning, writes, and orchestration.
- Put reusable server behavior in Script Includes. Keep platform entry points
  small and delegate substantial logic to focused methods.
- Use `_` prefixes for internal helpers. This is a naming convention, not access
  control. Restrict callable methods through the appropriate platform controls.
- Use static utilities when no instance state is needed and instance methods when
  they hold configuration or execution context. Neither pattern is universal.
- Use guard clauses for missing prerequisites and options objects for operations
  with several settings. Avoid unnecessary helper layers for trivial expressions.

## JSDoc documentation

Document every function, including private helpers, callbacks, and platform entry
points. Each block must state:

- Purpose and single responsibility.
- Every parameter's type, meaning, optional status, and default where applicable.
- Return type and meaning, including null, false, or structured failure results.
- Side effects and relevant authorization or execution-context assumptions.
- Failure behavior and thrown exceptions, when applicable.
- Dry-run behavior for functions that perform or orchestrate side effects.

Document anonymous callbacks immediately above their declaration. Inline callbacks
can be named and extracted when that improves clarity. State explicitly when a
function has no side effects or returns no value; JSDoc should describe actual
behavior rather than repeat an inaccurate template.

For substantial Script Includes, add a concise file header with purpose, scope,
dependencies, public calling convention, and a usage example. Keep explanations
proportional. Remove generated placeholder comments, stale change notes, and
abandoned debugging code. Do not invent authorship, ticket numbers, or validation.

## Constants and configuration: no magic strings

- Define named constants for table names, field names, state and choice values,
  event names, property keys, repeated operational values, and numeric limits.
- Put related constants in a cohesive configuration object or the nearest owning
  utility. Do not duplicate the same definition across functions.
- Keep environment-specific sys_ids, routing groups, endpoints, and adjustable
  operational settings in validated configuration or system properties.
- Access credentials through approved credential facilities; never embed them in
  source or ordinary system properties.
- One-off human-readable messages and structural literals such as `''`, `null`,
  or `0` need no constant unless they carry domain meaning. Give domain values a
  name even when they occur only once.
- A deployed property definition or public API schema can be the authoritative
  declaration of a key. Runtime consumers should refer to its named constant.

## Logging and try/catch

- Every function must handle exceptions with try/catch and provide appropriate
  contextual logging. Use debug for entry, exit, and diagnostic detail; info for
  useful operation summaries; warn for recoverable issues; error for failures.
- Keep logs proportional. Gate debug output and avoid per-record info logs in
  loops. A successful tiny helper does not need an unconditional info message.
- Identify the class/function and operation. Include a correlation identifier,
  safe record identifiers, and dry-run status when they aid diagnosis.
- Reuse the application's established logger when its scope and side effects are
  suitable. Do not introduce a logger dependency solely for a trivial script.
- A catch must return a documented failure, perform a defined recovery, or
  propagate the exception. Never silently swallow an error or return success.
- Log each failure once at its owning boundary. Helpers that propagate an error
  must document ownership; they may log gated diagnostic context rather than
  repeat the same error-level message. Logging code itself must not recursively
  invoke the logger when handling a logging failure.
- Handle asynchronous failures inside callbacks or promise handlers. An outer
  synchronous try/catch does not catch a later callback failure.
- Never log credentials, tokens, sensitive payloads, or unnecessary personal data.
- Treat logging side effects as writes. Check logger initialization and every
  logging path used in dry run for writes such as creating incidents or properties.
  Use diagnostic logging that avoids those effects.

## Dry run enabled by default

Every operation capable of changing data or triggering external effects defaults
to dry run. Only an explicit Boolean `dryRun: false` permits those effects.
Missing or malformed options, null, strings such as `'false'`, and numeric values
must keep dry run enabled. Never use truthiness to enable live execution.

The following is the normalization expression, not a complete function template:

```javascript
var dryRun = !options || options.dryRun !== false;
```

- Normalize at the operation boundary, then pass the mode explicitly through
  orchestration and mutation helpers. Mutation helpers must default safely too.
- Validate inputs and access, perform safe reads, and report intended actions in
  dry run. Return dry-run status, planned changes, validation failures, and counts
  where appropriate. Do not report planned work as completed work.
- Dry run must not insert, update, or delete records; create attachments or
  incidents; queue events, flows, or jobs; send messages; or call remote APIs with
  effects. It must not silently create properties or configuration.
- Diagnostic logging is allowed only through a path with no additional business
  side effects. Document that approved diagnostic logging may persist log entries.
- Keep live writes behind an explicit guard as close to the write as practical.
  For script types without an options argument, use a clearly named execution
  setting defaulting to true and document how authorized callers select live mode.
- For client operations, apply the rule to record changes and server calls with
  effects; ordinary visibility, mandatory, and read-only presentation changes may
  execute normally. Describe intended field-value changes in dry run.
- Dry run does not authorize live execution, deployment, or release. A preview
  does not guarantee a later live run will encounter identical data.

## Data access, results, and operational behavior

- Build explicit queries. Use `setLimit(1)` for single-match lookups, ordering for
  latest-record selection, and GlideAggregate for grouped counts.
- Validate dynamic table and field names. Do not concatenate untrusted values
  into encoded queries. Use appropriate authorization controls for the execution
  context; ordinary GlideRecord is not automatic ACL enforcement.
- Prefer scalar values from `getValue()` and `getUniqueValue()` when retaining or
  returning data. Do not accidentally retain mutable GlideElement references.
- Check write results before claiming success. Define duplicate and retry behavior
  for creation workflows. Explain any suppression of workflow or audit fields.
- Centralize configurable processing limits; expose truncation and partial failure.
  Use asynchronous processing when the workload exceeds safe synchronous bounds.
- Document a stable return contract per function: Boolean predicates, record or
  null lookups, or structured results for multi-step operations. A useful result
  includes success, dryRun, errors, and data; add counts or correlation as needed.
- Keep client/server calls asynchronous, validate responses, and prevent stale
  callbacks from overwriting more recent input. Enforce access and business
  restrictions on the server, even when the client also presents those rules.

## Review and acceptance checklist

- [ ] Target runtime and platform APIs are compatible.
- [ ] Every function has complete, accurate JSDoc and one responsibility.
- [ ] Domain strings and operational values have named definitions; deployment
      configuration contains no embedded credentials or environment assumptions.
- [ ] Every function has contextual logging and try/catch with a clear failure
      contract, including asynchronous handlers and error-log ownership.
- [ ] Missing options and explicit `dryRun: true` produce no business writes.
- [ ] Malformed options, `'false'`, null, and numeric flags cannot enable writes.
- [ ] Explicit Boolean `dryRun: false` permits only the intended effects.
- [ ] Dry run covers downstream helpers and logger initialization, not just the
      obvious insert/update calls.
- [ ] Relevant validation, missing-record, denied-access, failed-write, duplicate,
      retry, and partial-failure paths have been checked.
- [ ] Documentation and reported outcomes match the implementation and evidence.

Use static review for documentation-only changes. For executable changes, run
proportionate checks for the affected behavior and report what actually ran.
Mocks and static analysis do not establish runtime behavior on the instance.
