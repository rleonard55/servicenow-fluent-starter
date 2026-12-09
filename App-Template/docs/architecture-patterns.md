# Architecture patterns

Prefer native configuration. Keep orchestration in flows, reusable server logic in scoped Script Includes, and authorization in ACLs. Separate configuration from logic. Choose synchronous or asynchronous execution based on response needs, transaction boundaries and recovery. Record tradeoffs in DECISIONS.md. Verify SDK support and runtime behavior before adopting a pattern; see ../patterns/README.md.
