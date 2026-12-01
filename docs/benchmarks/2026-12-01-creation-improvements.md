# Creation performance implementation and dependency investigation

Measured December 1, 2026 using the local development build based on `149d17e45a49edd00ae5242137e9299e936a9e3c`, with the source changes described here. This is not a published release measurement. Compare with the [released v0.1.28 baseline](2026-12-01-v0.1.28-creation.md).

## Implemented behavior

- Setup and eligible base-project creation can retrieve a separate recipe-specific dependency ZIP from the exact starter version's stable GitHub release. The installer stays unchanged in size from this asset strategy. Size, GitHub SHA-256 digest, archive paths, launcher, and frozen dependency graph are checked before local publication. An unavailable or rejected asset falls back to the existing frozen npm install. Imports and custom manifests retain their setup contract.
- The project screen shows dependency preparation progress, readiness, missing cache, failure, and cancellation. Idle work remains local and does not run npm or download packages.
- One serialized local helper loads SDK 4.14.3 before Create when tools are already installed. It creates fresh identities in empty directories and never retries a submitted request. It exits after success, setup cancellation, close, ten idle minutes, or 32 requests; each operation has a 45-second timeout. Tests verify cancellation, process exit, restart, and mismatched replies.

## Targeted dependency fixes

The original full npm audit reported 9 high, 10 moderate, and 1 low package findings. Several high entries were propagated findings in SDK wrapper packages. The direct high roots were Joi 17.13.8, Zod 4.6.5, and the SDK CLI's nested Undici 7.29.1. All three have same-major patches: [Joi advisory](https://github.com/advisories/GHSA-4528-x5fx-h6hg), [Zod advisory](https://github.com/advisories/GHSA-mrhx-c7xc-m3w5), and [Undici TLS advisory](https://github.com/advisories/GHSA-2m5v-pch6-74hx).

The recipe now uses explicit npm overrides for Joi 17.13.9, Zod 4.6.6, and Undici 7.30.2 because vendor dependencies pin the older versions exactly. SDK 4.14.3, Glide 27.0.5, Node 24.22.3, and npm 11.19.1 remain fixed. Resolving from the existing lock changes only Joi and Zod and removes nested Undici 7.29.1, deduplicating it to already locked Undici 7.30.2. The overrides apply only to the otherwise unchanged base scaffold. Existing projects, custom overrides, imports, and the separate installed workstation SDK are not rewritten.

An isolated pinned `npm ci`, offline scaffold tests, validation-error tests, warmed-worker tests, and an SDK 4.14.3 build passed. A second clean install through the artifact builder preserved the frozen lockfile bytes and completed its full audit with **0 high, 0 critical, 14 moderate, and 2 low package findings**. These counts are audit classifications, not a vulnerability-free claim. Remaining advisory roots are `glob`, `minimatch`, and `fast-xml-parser`; no broad upgrades or forced SDK downgrade were applied. npm's proposed automatic downgrade is unsuitable for the requirement to keep SDK 4.14.3.

The local candidate ZIP is 117,724,926 bytes. Recipe identity: `27d369ea0b9a55b8a56de05c69f7d0d6388402bebfd9e3ced0fcef5f34e45b9b`. SHA-256: `0801c4063cab83ae153cd97de96ecc548c223939a28be942fda91482e362e140`. All outputs remain in ignored `dist/dependency-asset-patched`; nothing was uploaded. The generated license inventory includes embedded examples as well as installed packages. License declarations, bundled/native notices, and remaining findings require release review under the [asset procedure](../../Tools/DependencyArtifact/README.md).

## Measurements with the patched asset

Two sequential runs used the same built starter, asset, installed toolchain, and OneDrive project parent. Each run created one cold-cache project and one prepared-cache project using independent temporary cache directories. Git operations used a synthetic identity. No editor, model session, ServiceNow connection, deployment, or GitHub repository was started.

| Stage | Helper starts during Create | Helper warmed before Create |
| --- | ---: | ---: |
| SDK load outside Create | — | 1.882 s |
| First project's scaffold and pinning | 2.024 s | 0.305 s |
| Second project's scaffold and pinning | 2.540 s | 0.094 s |
| Cold dependency restore | 8.708 s | 9.837 s |
| Cold-cache total creation | 11.222 s | 10.810 s |
| Dependency preparation outside Create | 6.756 s | 7.234 s |
| Prepared dependency restore | 3.254 s | 3.441 s |
| Prepared total creation | 6.227 s | 4.095 s |

The warm helper's measured working set was 220,446,720 bytes (about 210 MiB). Loading the SDK ahead of Create saves roughly two seconds of interactive scaffold time at that temporary memory cost. Dependency restore still dominates; OneDrive and filesystem load varied, and two runs do not establish a latency guarantee. An earlier warm run with the preceding recipe also passed, but is excluded from this comparison.

The approximately 95–106-second npm fallback from the release baseline is the largest opportunity. A published verified asset avoids package resolution/installation on that path, but the 118 MB transfer remains unmeasured. No end-to-end claim about download savings is made. At implementation time the published v0.1.28 installer and installed wizard were unchanged, and its release had no dependency asset. The implementation is included in v0.1.29; the timings above remain development measurements.

Raw local reports: `dist/creation-stages-patched-cold.json` and `dist/creation-stages-patched-warm.json`. Both runs verified independent SDK identities, personalized frozen locks, no initial build output, deployment guard files, real local Git commits, and handoff files. Cleanup succeeded. Reproduce with the [stage benchmark](../../Tests/CreationBenchmark/README.md), adding `--warm` for the helper run.

## Validation and remaining acceptance

Debug and Release builds passed with zero warnings/errors. All 77 automated checks passed:

| Check | Passed |
| --- | ---: |
| ProjectDependencyCache, including release HTTP fixtures and override preservation | 30 |
| ScaffoldWorker process lifecycle | 5 |
| WizardLifecycle cancellation, closing, and status | 3 |
| ToolSetup | 7 |
| EditorCommands | 11 |
| CodexPlan | 9 |
| JavaScript planning-input | 9 |
| Real patched-SDK scaffolding | 3 |

The artifact builder completed a clean pinned install, unchanged-lock check, full online audit, archive validation, checksum, and inventory. The opt-in dependency integration benchmark then verified 19,013 restored dependency files byte-for-byte in each of two projects, distinct identities, an actual SDK build after prepared restore, and offline `npm ci` with unchanged lock bytes. All temporary benchmark directories were removed. The offline install's audit output is not used as security evidence; the separate online full audit above is authoritative for these reported counts.

Visible wizard acceptance, release-hosted asset transfer, installer update/install acceptance, and a clean machine without cached tools remain unverified. No ServiceNow deployment or app migration is needed for this starter change. Reverting to the prior starter release preserves existing projects; the new recipe uses its own cache identity.
