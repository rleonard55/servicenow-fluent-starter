# ServiceNow Fluent app

- Use the project SDK and keep the lockfile in Git.
- Author ServiceNow metadata in Fluent under `src/fluent`.
- Run `npm run build` after changes.
- Deploy with `npm run deploy:dev` only when explicitly requested. The command uses the local ServiceNow authentication alias selected during setup.
