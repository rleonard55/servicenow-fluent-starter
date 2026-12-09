# Deterministic checks

From the application root, run `node scripts/preflight.mjs` or choose **Tasks: Run Task → ServiceNow: Project Preflight** in VS Code. Node and Git must be on `PATH`. With no argument the script checks its own application folder, even when invoked from another directory. An optional project path is relative to the current terminal directory and applies to the Git, manifest, lockfile, and SDK checks. The script always validates the standards linked by the `AGENTS.md` shipped with it.

The script uses local reads to check instruction links, Git revision, uncommitted changes, cached upstream divergence, and project and SDK files. Review the aggregate JSON status. A failure exits with code 1. Warnings exit with code 0 and include unverified remote freshness, which is expected for an offline check. Verify the remote separately when authorized and material.

Build and runtime checks follow the [testing and deployment standard](../docs/testing-and-deployment.md).
