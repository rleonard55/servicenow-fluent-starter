# Base dependency recipe

`base.package.json` comes from the ServiceNow SDK 4.14.3 base scaffold, with sorted direct dependencies and Node 24.22.3 pinned. `base.package-lock.json` freezes the tested dependency graph for npm 11.19.1 on Windows x64. Package names and deployment aliases are personalized separately. App identities and source files come from a fresh SDK scaffold, never from this recipe.

The recipe contains 542 locked package entries, including platform-specific optional packages. The installed Windows tree can contain fewer packages. Both files are embedded in the starter. The cache identity includes the canonical manifest, frozen lock graph, and toolchain versions; JSON object property order does not affect it. Existing cache archives are accepted for this recipe only when their lock graph matches.

To update the recipe:

1. Use a disposable folder and the intended pinned Node/npm/SDK toolchain. Generate a fresh SDK base scaffold.
2. Pin the direct dependency and Node versions, sorting `devDependencies` as `Workstation.PinProjectDependencies` does. Resolve a new lockfile with npm as an intentional dependency update.
3. Review the dependency changes, resolved package locations, integrity fields, install scripts, licenses, and audit results. Keep credentials, auth aliases, local paths, and app identity files out of this directory.
4. Verify `npm ci` preserves the lockfile and that a fresh SDK project builds with these dependencies. Copy the reviewed manifest and lockfile here using package name `fluent-starter-dependencies`.
5. Update `DependencyRecipe` toolchain constants together. Run the cache tests, wizard lifecycle tests, and opt-in SDK benchmark described in the root README.

A changed scaffold that does not match this manifest follows normal npm setup. Imports retain their existing dependency setup behavior. Never apply this lockfile to an unrelated manifest merely to force cache reuse.
