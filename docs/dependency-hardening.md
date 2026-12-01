# Dependency remediation and SDK migration

Verified December 1, 2026. Included in v0.1.30, this change keeps ServiceNow SDK 4.14.3, Glide 27.0.5, Node 24.22.3, and npm 11.19.1 pinned. v0.1.29 and existing installations/projects retain their preceding dependency graphs until upgraded.

## Initial v0.1.30 cause and remediation

The released project recipe retained four advisories in three libraries, propagated into 16 package findings. The workstation SDK had a separate vendor-only npm graph, so project overrides did not protect the starter's own SDK commands.

| Dependency | Remediation | Compatibility boundary |
| --- | --- | --- |
| fast-xml-parser 5.7.2 | Override to 5.12.0 | Same major; verify XML entities, CDATA, attributes, SDK payload parsing and generated metadata. |
| glob 10.5.0 and 13.0.7 | Override versions `>=9.0.0 <14.0.6` to 14.0.6 | Major upgrade required for the combined cancellation and ignore-pattern fixes. Verify cache enumeration, static serving and cancellation. |
| minimatch 9.0.9 and 10.2.6 | Override versions `>=7.0.0 <11.0.1` to 11.0.5 | Preserve the unaffected v3 callable API. Glob's newer compatible range locks 11.0.10 separately. Verify source discovery and pattern bounds. |

The previously reviewed Joi, Zod and Undici patch overrides remain. No forced audit fix, SDK downgrade, audit exclusion, severity reclassification or disabled security check was used. The full lock diff upgrades the affected libraries and necessary transitive dependencies, deduplicates the old glob tree, and removes obsolete CLI dependencies. Locked sources remain the npm public registry; new package declarations use the existing MIT and BlueOak license families and support the pinned Node version. Original notices stay in the asset.

Advisories: [XML stop-node scanning](https://github.com/advisories/GHSA-474x-hrwr-fgx4), [glob cancellation](https://github.com/advisories/GHSA-3g3m-2fjr-6pw4), [glob ignore-pattern limits](https://github.com/advisories/GHSA-qxr8-q827-836c), and [minimatch amplification](https://github.com/advisories/GHSA-g3hv-75wg-m249).

## v0.1.31 audit follow-up

A fresh release-preparation audit on December 1, 2026 reported one high-severity affected package containing three additional minimatch advisories: [quadratic wildcard compilation](https://github.com/advisories/GHSA-cf2h-pxjq-68xw), [escaped literals changing match semantics](https://github.com/advisories/GHSA-c859-jr93-m5j4), and [large expansions retained in the pattern cache](https://github.com/advisories/GHSA-hqmv-qgp3-jx75). The preceding zero-finding results remain historical observations.

The affected copy is SDK source discovery's `@ts-morph/common/node_modules/minimatch` 11.0.5. The baseline is commit `41e8218de58a660790ab0ebdd59d7136f25c74d7`; its embedded lockfile SHA-256 is `2198494441bfca204c1e118bdd928fe5574e0fba1ab8118876e7f9364fc0e6f5`. The matcher's pattern inputs are used by SDK/ts-morph file discovery; this dependency match alone does not establish a remotely exploitable path in the wizard.

The version-scoped override now maps minimatch `>=7.0.0 <11.0.8` to 11.0.10. Pinned npm resolves exactly one changed lock entry, from 11.0.5 to 11.0.10; its dependencies, BlueOak license and supported Node range are unchanged. The replacement's registry URL and integrity already appear in the existing glob copy. All other entries, including minimatch 3.1.5's legacy callable API and glob's 11.0.10 copy, remain unchanged. SDK 4.14.3 and the rest of the pinned toolchain remain fixed. The recipe changes identity, so its release asset and workstation SDK directory are rebuilt independently of v0.1.30.

The graph regression now rejects versions through 11.0.7. Additional consumer checks cover escaped literals in POSIX/Windows modes, backslash-plus-brace combinations, and compilation of a 30,000-segment wildcard pattern within the existing eight-second subprocess watchdog. The affected graph fails all three focused checks: the version check, literal escaping, and the compilation watchdog.

All 109 distinct release checks pass, including the 11 dependency-consumer checks and five isolated SDK migration checks. The backslash-literal regression explicitly uses POSIX platform semantics because Windows interprets a backslash in the input path as a separator. A real scoped-table fixture builds with SDK 4.14.3. Both the candidate's frozen install and the artifact builder's independent clean install pass; the builder preserves lock bytes and its full online audit reports zero findings across all severities.

The v0.1.31 recipe identity is `83419d24a587e0e3c8b6cd80a53ed5468b88d2cebb14f50c88ba3f89029f3dbb`. Its lockfile SHA-256 is `b078edb9ea92034b7bc52ffa5696d3980d7a716203a2eacfba39f346ada73117`; the newly built release dependency ZIP SHA-256 is `66fe0961c717c64fc301eeec11f687addb41e4c5db73bca34fdf999417d91f11`. Old release assets are not reused for this changed graph. This is a source/toolchain fix, not an installed-wizard or deployed-app verification; existing generated projects still need their own reviewed dependency update.

## Workstation SDK behavior

`EnsureSdk` now installs the same frozen recipe as projects through their shared dependency setup code. A verified matching cache is preferred; a miss writes the embedded lock and runs pinned `npm ci`. Setup verifies the SDK reports exactly 4.14.3 before publishing the staged directory.

The SDK directory changes from `sdk-4.14.3` to `sdk-4.14.3-<recipe identity>`. A matching launcher in the old installation cannot bypass preparation. Future recipe changes produce another identity. Atomic directory publication and existing cancellation cleanup are retained; repeated setup reuses the qualified installation. The previous tree remains available for rollback. This consumes approximately one additional dependency tree on disk during migration.

Credentials are still handled by the same SDK version, whose credential-store path is independent of the SDK installation directory (`SN_SDK_CREDENTIALS_DIR` or the user's `.now-sdk` directory). This change does not read, reset, copy, delete or migrate credentials. Live authentication acceptance was not exercised. Idle preparation remains local and does not install tools or access the network; SDK migration happens during explicit setup or creation.

## v0.1.30 validation evidence

- The isolated candidate's full online npm audit reported zero low, moderate, high, critical or informational findings. A second clean install through the artifact builder preserved lockfile bytes and independently reported zero findings.
- Nine integration checks pass: vulnerable versions excluded; v3 matcher API preserved; minimatch and glob ignore-pattern bounds; glob cancellation; XML parsing/round trips and malformed stop-node data; the actual SDK payload parser; ts-morph source discovery; cacache store/read/enumeration/verification; and Fastify static-file registration/serving. The graph regression check rejects the preceding v0.1.29 graph. Malformed-input checks use separate processes with an eight-second watchdog.
- A real Fluent app with a scoped table, string field and boolean field built successfully with SDK 4.14.3 and the patched graph. Generated table, dictionary and documentation XML was present. Invalid table export naming was rejected by the compiler during fixture setup and corrected before the successful build.
- Offline scaffold parity, invalid-input rejection and warmed-helper identity checks pass against the patched SDK.
- The opt-in workstation test uses an isolated profile, actual pinned Node, a fake unusable old SDK, and a deliberately failing npm shim. It verifies cancellation cleanup, rejection of a launcher reporting a different SDK version, real SDK boot from the frozen cache, exact graph/manifest identity, preservation of the old tree, and repeat setup without npm or replacement. It removes only its own unique fixture directory.
- All 107 distinct release checks pass: 77 existing checks, nine dependency integration checks, five SDK directory/migration checks, and 16 update-flow checks. No ServiceNow deployment, live metadata import, real credential-store access, or visible wizard acceptance was performed. Debug and Release builds pass with zero warnings/errors.

The v0.1.30 recipe identity is `5555ca12b96e34b9c1089de0fb1dd71ec272c4abd5dcd696b13644cb5fe2b558`. Its local review assets and full audits are ignored under `dist/dependency-asset-hardened`; the review ZIP SHA-256 is `5dd34386c9b0b251bc1fae03009d4b977f6120cfcb0b221dd64a56b1e8d1a615`. Registry advisories can change; zero findings is a dated audit result, not proof of absence of all vulnerabilities. The v0.1.31 follow-up uses a different recipe identity and freshly built asset.

## Reproduce the checks

Use a disposable SDK-generated project with the reviewed manifest/lock and a complete pinned `npm ci`. Do not point these checks at a business project.

```powershell
$env:FLUENT_TEST_PROJECT = '<isolated-installed-recipe-project>'
& '<pinned-node.exe>' --test Tests/dependency-hardening.test.cjs
$env:FLUENT_TEST_SDK_ENTRY = '<isolated-installed-recipe-project>/node_modules/@servicenow/sdk/bin/index.js'
& '<pinned-node.exe>' --test Tests/scaffolding.test.cjs
dotnet run --project Tests/SdkToolchain/SdkToolchain.Tests.csproj
dotnet run --project Tests/SdkToolchain/SdkToolchain.Tests.csproj -- `
  --qualify '<pinned-node.exe>' '<matching-dependency.zip>' '<existing-fixture-parent>'
```

The SDK qualification copies Node into a temporary profile and restores the real cache. It neither runs npm nor modifies the installed toolchain. For release packaging, follow the [dependency artifact procedure](../Tools/DependencyArtifact/README.md), publish a newly built matching asset with the new starter version, and repeat hosted-asset verification. Old release assets cannot match this identity. Existing generated projects require a separate reviewed manifest/lock update and build; they are not rewritten automatically. Rollback uses the prior starter and prior recipe cache; no instance migration is involved.
