# Base dependency recipe

`base.package.json` comes from the ServiceNow SDK 4.14.3 base scaffold, with sorted direct dependencies and Node 24.22.3 pinned. `base.package-lock.json` freezes the tested dependency graph for npm 11.19.1 on Windows x64. Package names and deployment aliases are personalized separately. App identities and source files come from a fresh SDK scaffold, never from this recipe.

The recipe includes platform-specific optional packages; the installed Windows tree can contain fewer packages. Both files are embedded in the starter. The cache identity includes the canonical manifest, frozen lock graph, and toolchain versions; JSON object property order does not affect it. Existing cache archives are accepted for this recipe only when their lock graph matches.

SDK 4.14.3 remains pinned. The unchanged base scaffold receives three reviewed npm overrides: Joi 17.13.9, Zod 4.6.6, and Undici 7.30.2. They replace exact vulnerable transitive pins without changing the SDK version. The lock update changes only Joi and Zod and removes the SDK CLI's nested Undici 7.29.1 in favor of the already locked 7.30.2. Custom manifests and existing overrides are preserved. These patches apply to newly generated project dependencies; existing projects and the workstation's separate SDK installation are not rewritten.

On December 1, 2026, an isolated pinned `npm ci`, offline scaffold/validation/worker checks, and an SDK 4.14.3 build passed with these patches. The full audit changed from 9 high, 10 moderate, and 1 low package findings to 0 high, 14 moderate, and 2 low findings. Counts include propagated vendor package findings and can change with advisory data. Remaining direct advisory roots are `fast-xml-parser`, `glob`, and `minimatch`; resolving them was deferred because npm proposed SDK downgrades or changes beyond these three patches. Do not run `npm audit fix --force`. See [the investigation and limits](../../docs/benchmarks/2026-12-01-creation-improvements.md) and rerun the audit before redistribution.

To update the recipe:

1. Use a disposable folder and the intended pinned Node/npm/SDK toolchain. Generate a fresh SDK base scaffold.
2. Pin the direct dependency and Node versions, sorting `devDependencies` as `Workstation.PinProjectDependencies` does. Retain or explicitly review the narrow patch overrides. Resolve a new lockfile with npm as an intentional dependency update.
3. Review the dependency changes, resolved package locations, integrity fields, install scripts, licenses, and audit results. Keep credentials, auth aliases, local paths, and app identity files out of this directory.
4. Verify `npm ci` preserves the lockfile and that a fresh SDK project builds with these dependencies. Copy the reviewed manifest and lockfile here using package name `fluent-starter-dependencies`.
5. Update `DependencyRecipe` toolchain constants together. Run the cache tests, wizard lifecycle tests, and opt-in SDK benchmark described in the root README. Build any optional release dependency ZIP with [DependencyArtifact](../../Tools/DependencyArtifact/README.md); never reuse an asset from a different recipe identity.

A changed scaffold that does not match this manifest follows normal npm setup. Imports retain their existing dependency setup behavior. Never apply this lockfile to an unrelated manifest merely to force cache reuse.
