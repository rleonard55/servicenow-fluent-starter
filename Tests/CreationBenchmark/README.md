# Creation-stage benchmark

Opt-in Windows/.NET 10 benchmark for a built starter assembly and an existing, compatible dependency ZIP. It invokes the released stage methods in creation order, using real SDK scaffolding, dependency restoration, local Git commits, and editor handoff files. It does not run the visible wizard, deploy an app, create a GitHub repository, launch an editor, or call a planning agent.

```powershell
dotnet run --project Tests/CreationBenchmark/CreationBenchmark.csproj -- `
  '<release>/ServiceNowFluent.dll' '<cache>/dependencies.zip' `
  '<existing-project-parent>' '<existing-report-folder>/creation.json'
```

Use the ordinary Windows account that owns the installed starter toolchain. Node, SDK, and Git must already exist; the benchmark refuses missing tools before their installation can start. Benchmark the assembly produced by the release publish, not a separately rebuilt version. Its informational version and commit are included in the report.

The default run measures a cold project-cache restore and a prepared restore. **Cold** means the dependency ZIP exists but its expanded folder is not prepared; it does not mean an empty npm download cache. Preparation is timed separately from creation. The source archive is copied into an isolated temporary tools directory, and every project gets independent dependencies and a fresh SDK-generated app ID. The copy and fixture verification are outside creation timing.

Add `--npm` after the report argument to measure creation without a project dependency archive. This runs the production pinned `npm ci` command against the configured registry and existing user npm cache, then saves a dependency archive into the isolated tools directory. It may access npm's registry and update npm's normal cache/logs. It does not upgrade the pinned dependency graph. This is a separate scenario from empty-cache Internet download performance.

The project parent controls whether the run measures a synced folder such as OneDrive or an ordinary local folder. Run sequentially and use separate report filenames. Keep user activity and filesystem load in mind; small sample ranges do not establish a latency guarantee.

Reports contain stage timings, dependency progress timestamps, released assembly identity, and fixture verification flags. Paths, credentials, real Git identities, model inputs, and command output are excluded. Git commits use a synthetic process-local identity. Tool checks, scaffold generation/pinning, instructions/brief, cache eligibility, restore or npm install/cache saving, deployment scripts, Git setup/add/commit, and editor handoff are measured individually. Independent microbenchmarks time hashing, schema checks, tree moves, and Node startup plus SDK import.

The benchmark removes only its own unique project and temporary cache directories, including read-only Git object files. Cleanup is timed separately. It does not clear or replace the installed starter's cache. Editor process startup, GitHub publication, connection setup, model planning, imported apps, and missing-tool downloads remain unmeasured.
