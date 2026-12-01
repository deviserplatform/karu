# Tasks: add-release-packaging

## Dependency overview

    wave 1:  1 Decision, licence and package metadata (no dependency)
    wave 2:  2 Version option and bundled web root (after 1)
    wave 3:  3 Release smoke tool (after 2)
    wave 4:  4 Release workflow (after 3)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the release-packaging delta spec first.
- Commit each group as `add-release-packaging: group <n>`.
- No new NuGet or npm package. `ci.yml` and `sdk-consumers.yml` stay byte-identical. No model change.
- Backend gate B, from the repository root: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test Karu.slnx`. Set `KARU_TEST_POSTGRES` when the dev container runs.

## 1. Decision, licence and package metadata

Dependencies: none.

Files:
- `docs/adr/0029-release-distribution.md` and its row in `docs/adr/README.md`
- `LICENSE`
- `Directory.Build.props`
- The six package csproj files under `src/`
- `src/Karu.Extensions/ExtensionAssemblyLoader.cs`

- [x] 1.1 ADR-0029 and the index row.
- [x] 1.2 MIT `LICENSE`.
- [x] 1.3 Release metadata in `Directory.Build.props`, with `IsPackable=false` by default.
- [x] 1.4 `IsPackable=true` and a `Description` in Karu.Extensions.Sdk, .Generator, .Testing, Karu.Model, Karu.Extensions and Karu.Metamodel. The SDK packs its README.
- [x] 1.5 Suppress IL3000 on `ExtensionAssembly.FromLoaded`, with a justification.

Test: gate B. Then `dotnet pack` the six projects into a scratch folder and check that each nuspec has the MIT licence and package-only dependencies.

## 2. Version option and bundled web root

Dependencies: after group 1.

Files:
- `src/Karu.Cli/Program.cs`
- `src/Karu.Runtime/RuntimeOptions.cs`
- `src/Karu.Runtime/Program.cs`
- `tests/Karu.Cli.Tests/CliTests.cs`
- `tests/Karu.Runtime.Tests/RuntimeHostTests.cs`

- [x] 2.1 `karu --version`, plus its usage line.
- [x] 2.2 `karu-runtime --version`, which loads no model.
- [x] 2.3 `RuntimeOptions.Parse(args, env, baseDirectory)` defaults the web root to `<base>/../web` when it holds `index.html`.

Test: `dotnet test tests/Karu.Cli.Tests tests/Karu.Runtime.Tests`, then gate B.

## 3. Release smoke tool

Dependencies: after group 2. The bundle mode relies on `--version` and the bundled web root.

Files:
- `tools/release-smoke.cs`
- `tools/bundle-readme.txt`
- `tools/README.md`
- `tests/Karu.Tools.Tests/ReleaseSmokeTests.cs`

- [x] 3.1 `bundle` mode: layout check, CLI commands, runtime start and the three GETs.
- [x] 3.2 `packages` mode: feed check, model copy, ProjectReference-to-PackageReference rewrite, then build and test.
- [x] 3.3 Tests for usage, an incomplete bundle, an incomplete feed and a missing model. A full bundle run is opt-in through `KARU_TEST_BUNDLE`.

Test: `dotnet test tests/Karu.Tools.Tests`. Then:
1. Publish linux-x64 into a scratch bundle.
2. Run `KARU_TEST_BUNDLE=<bundle> dotnet test tests/Karu.Tools.Tests --filter ReleaseSmokeTests`.
3. Run `dotnet run tools/release-smoke.cs -- packages <feed> samples/backoffice --version <v>` against the group 1 scratch feed.

## 4. Release workflow

Dependencies: after group 3.

Files:
- `.github/workflows/release.yml`
- `tests/Karu.Tools.Tests/ReleaseWorkflowTests.cs`
- `README.md`

- [x] 4.1 The `version`, `web`, `binaries` (six RIDs), `packages` and `release` jobs.
- [x] 4.2 Workflow tests pinning triggers, permissions, actions, timeouts, the matrix, publish flags, smoke order and package list.
- [x] 4.3 A README section on cutting a release.
- [x] 4.4 After the merge, run the workflow through `workflow_dispatch`. GitHub offers manual runs only for workflows on the default branch. All six `binaries` legs and `packages` must pass. Then download one bundle and run it. Only then push the first tag. Done: v0.1.0, v0.1.1 and v0.1.2 were tagged and published from this workflow.

Test: gate B. Then the dispatch run in 4.4.
