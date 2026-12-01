# Base dependency recipe

`base.package.json` comes from the ServiceNow SDK 4.14.3 base scaffold, with sorted direct dependencies and Node 24.22.3 pinned. `base.package-lock.json` freezes the tested dependency graph for npm 11.19.1 on Windows x64. Package names and deployment aliases are personalized separately. App identities and source files come from a fresh SDK scaffold, never from this recipe.

The recipe includes platform-specific optional packages; the installed Windows tree can contain fewer packages. Both files are embedded in the starter. The cache identity includes the canonical manifest, frozen lock graph, and toolchain versions; JSON object property order does not affect it. Existing cache archives are accepted for this recipe only when their lock graph matches.

SDK 4.14.3 remains pinned. The unchanged base scaffold receives reviewed npm overrides for Joi 17.13.9, Zod 4.6.6, Undici 7.30.2, and fast-xml-parser 5.12.0. Version-scoped overrides move affected glob versions to 14.0.6 and minimatch versions `>=7.0.0 <11.0.8` to 11.0.10. The v0.1.31 follow-up replaces the affected 11.0.5 copy used by ts-morph; glob's existing 11.0.10 copy stays unchanged. Unaffected minimatch 3.x remains unchanged because its callable API is used by ESLint. Custom manifests and existing overrides are preserved.

The workstation SDK now uses the same manifest, frozen lock, verified cache, and npm fallback as new projects. Its directory includes the recipe identity; an older vendor-only installation cannot satisfy the new setup check. Setup publishes the new directory only after the SDK reports the pinned version. The prior installation, credential store, and connection settings are left in place. Existing projects are not rewritten.

On December 1, 2026, isolated pinned installs and full online audits reported **zero vulnerabilities across all severities** for this graph. Real SDK scaffolding, a feature build, SDK XML payload parsing, matcher/cache/static-server compatibility, malformed-input bounds, and isolated workstation migration checks passed. This replaces v0.1.29's graph, which retained 14 moderate and 2 low package findings. An audit result covers known registry advisories at that time. Do not run `npm audit fix --force`. See [the remediation evidence and migration notes](../../docs/dependency-hardening.md) and rerun the audit before redistribution.

To update the recipe:

1. Use a disposable folder and the intended pinned Node/npm/SDK toolchain. Generate a fresh SDK base scaffold.
2. Pin the direct dependency and Node versions, sorting `devDependencies` as `Workstation.PinProjectDependencies` does. Retain or explicitly review the narrow patch overrides. Resolve a new lockfile with npm as an intentional dependency update.
3. Review the dependency changes, resolved package locations, integrity fields, install scripts, licenses, and audit results. Keep credentials, auth aliases, local paths, and app identity files out of this directory.
4. Verify `npm ci` preserves the lockfile and that a fresh SDK project builds with these dependencies. Copy the reviewed manifest and lockfile here using package name `fluent-starter-dependencies`.
5. Update `DependencyRecipe` toolchain constants together. Run the cache tests, wizard lifecycle tests, and opt-in SDK benchmark described in the root README. Build any optional release dependency ZIP with [DependencyArtifact](../../Tools/DependencyArtifact/README.md); never reuse an asset from a different recipe identity.

A changed scaffold that does not match this manifest follows normal npm setup. Imports retain their existing dependency setup behavior. Never apply this lockfile to an unrelated manifest merely to force cache reuse.
