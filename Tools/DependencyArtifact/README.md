# Optional release dependency asset

Build a Windows x64 project dependency ZIP separately from the installer. The client requests only the asset whose name contains its embedded recipe identity, from the exact starter version's stable GitHub release. Older recipes are never accepted. The installed v0.1.28 release does not include this client implementation or a dependency asset.

From the repository root, using the pinned Node 24.22.3 installation:

```powershell
dotnet run --project Tools/DependencyArtifact/DependencyArtifact.csproj -- `
  '<pinned-node-directory>/node.exe' '<ignored-output-directory>'
```

The tool checks Node/npm versions, uses a unique local staging directory, runs frozen `npm ci`, checks that the lockfile bytes remain unchanged, and audits the complete graph. A failed audit request or any high/critical finding stops artifact creation. Lower findings remain visible in `dependency-audit.json`; zero high/critical findings is not a claim that the graph is free of vulnerabilities. The current reviewed recipe retains SDK 4.14.3 with targeted transitive overrides; see [the recipe](../../Starter/Dependencies/README.md). The workstation SDK also consumes this frozen graph and cache. Refresh the complete audit before every release, even when reusing an unchanged recipe: additional advisories appeared after v0.1.30's zero-finding audit and required a targeted v0.1.31 follow-up.

On success it saves and validates the archive, writes a SHA-256 sidecar and a package license inventory, then removes staging. It never uploads anything. Existing output filenames are not overwritten. Keep the output directory ignored and separate for each candidate so an old ZIP cannot be mistaken for a successful new run. npm uses the current user's configured registry/cache and may update normal npm logs. Registry diagnostics and configuration are not copied into an asset.

Before release upload:

1. Review the dependency diff, complete audit, package scripts, resolved origins/integrities, and `dependency-licenses.json`. Inspect licenses and third-party notices in the packages, including bundled/native dependencies. The inventory reports manifest declarations; it is not a legal compliance determination. Preserve all package notices already included in the ZIP.
2. Run the cache, worker, wizard, and scaffold checks, and a real pinned SDK build. Use the ZIP with the [creation benchmark](../../Tests/CreationBenchmark/README.md), including `--warm`, to validate the built starter's generated manifest, frozen recipe, independent identities, and restore path together.
3. Publish the reviewed installer and recipe-specific `ProjectDependencies-<identity>.zip` to the same new stable release. Retain the audit, inventory, checksum, source commit, and build evidence with release review records. Verify GitHub exposes an `uploaded` asset with its expected size and `sha256:` digest. The client requires that digest from the release API; the sidecar is for independent review.
4. Check a clean user's setup and the npm fallback when the asset is absent or rejected. Missing assets, network failure, invalid metadata, checksum mismatch, or a rejected archive never bypass the frozen install path. Cancellation stops the operation rather than silently starting npm.

Downloads have a 12-second metadata timeout, five-minute transfer timeout, 512 MiB compressed limit, and 1 GiB expanded limit. Validation rejects traversal, symlinks, case-colliding entries, nondependency files, and a different lock graph. Files are downloaded to a unique partial file and published only after verification. This uses the same GitHub release/API trust boundary as installer updates; a GitHub digest authenticates bytes against that metadata, not against an independent signing key.

After publication, exercise the production download and verification code against the hosted asset with a new empty verification directory:

```powershell
dotnet run --project Tools/DependencyArtifact/DependencyArtifact.csproj -- `
  --verify-release 0.1.31 '<empty-ignored-verification-directory>'
```

This downloads the matching asset, verifies its release metadata, size, digest, archive paths, and frozen graph, and saves it using the production cache filename. It does not install tools or modify the user's installed starter cache. An already valid cache in the supplied directory returns immediately, so use a new directory to verify network retrieval.

Idle wizard preparation uses only an existing local cache and installed SDK. It never downloads this asset or runs npm. Asset retrieval occurs during explicit installation/setup or project creation. Custom manifests and imports keep their existing setup behavior. Rollback is the preceding starter release; this update has no instance migration and does not rewrite existing projects. The changed recipe has a new cache identity, so old caches remain separate.
