# Spec Delta: release-packaging

## MODIFIED Requirements

### Requirement: Release workflow triggers and permissions
The repository SHALL hold `.github/workflows/release.yml`, triggered by a pushed tag matching `v*` and by `workflow_dispatch`.
- It MUST declare `permissions: contents: read` at workflow level. Only `release` may declare `contents: write`, and only `nuget` may declare `id-token: write`.
- `release` and `nuget` MUST run only when `github.event_name == 'push' && github.ref_type == 'tag'`. `release` needs `version`, `binaries` and `packages`.
- The only secret is `NUGET_USER`, read by `nuget`. `release` gets `github.token` through `env`.

#### Scenario: Read-only except the release job
- **GIVEN** the committed `release.yml`
- **WHEN** a test parses it
- **THEN** its triggers are exactly `push` (tags `v*`) and `workflow_dispatch`
- **AND** only `release` has `contents: write`, and its `if` requires a pushed tag
- **AND** the only `secrets.` expression in the text is `secrets.NUGET_USER`

#### Scenario: OIDC token only in the nuget job
- **GIVEN** the committed `release.yml`
- **WHEN** a test parses it
- **THEN** only `nuget` has `id-token: write`, next to `contents: read` and nothing else, and its `if` requires a pushed tag

#### Scenario: Manual run publishes nothing
- **GIVEN** a `workflow_dispatch` run on a branch
- **WHEN** it finishes
- **THEN** the bundles and packages are workflow artifacts with version `0.0.0-ci.<run number>`, and the `release` and `nuget` jobs are skipped

### Requirement: Extension SDK packages
The `packages` job SHALL pack these projects with the release version and attach the `.nupkg` files to the GitHub Release:
- `Karu.Metamodel`
- `Karu.Extensions.Sdk`
- `Karu.Extensions`
- `Karu.Model`
- `Karu.Extensions.Testing`
- `Karu.Extensions.Generator`

These six projects and the CLI tool `Karu.Cli` MUST be the only packable projects. Every package declares `PackageLicenseExpression` `MIT`. `Karu.Extensions.Generator` stays analyzer-only.

#### Scenario: Packable projects
- **GIVEN** the repository
- **WHEN** a test reads every `src/` project file
- **THEN** exactly the six SDK projects and `Karu.Cli` set `IsPackable` to `true`

## ADDED Requirements

### Requirement: CLI tool package
`src/Karu.Cli` SHALL pack as a framework-dependent .NET tool for `net10.0`, with package ID `Karu.Cli` and command `karu`. After the package smoke test, the `packages` job MUST:
1. pack it with the release version into the folder of the SDK packages;
2. build the sample's extension projects;
3. run the CLI tool smoke test.

The tool carries the CLI and its libraries only. It has no runtime, no web app and no schemas.

#### Scenario: Install the released tool
- **GIVEN** `Karu.Cli.1.0.0.nupkg` in a folder
- **WHEN** a developer runs `dotnet tool install Karu.Cli --version 1.0.0` with that folder as a source
- **THEN** a `karu` command is installed, and `karu --version` prints a line starting with `1.0.0`

#### Scenario: Workflow order
- **GIVEN** the committed `release.yml`
- **WHEN** a test reads the `packages` job
- **THEN** "Pack the CLI tool", "Build sample extensions" and "Smoke test the CLI tool" follow "Smoke test the packages", in that order

### Requirement: CLI tool smoke test
`tools/release-smoke.cs tool <feed> <model-dir> --version <v>` SHALL exit 1, naming `Karu.Cli.<v>.nupkg`, when the feed lacks it. Otherwise it MUST:
- install the tool from that feed only, into a temporary tool path, with private NuGet caches;
- run the CLI checks of the bundle smoke test on the installed `karu`: `--version` (a version starting with `<v>`), `validate`, `migrations check` and `migrate` into a temporary SQLite file.

#### Scenario: The sample passes with the tool
- **GIVEN** `Karu.Cli.<v>.nupkg` in a feed and `samples/backoffice` with its extension projects built
- **WHEN** the tool smoke test runs
- **THEN** validate loads the sample extensions, every check passes, and the tool prints `release smoke passed: tool <v>`

#### Scenario: Missing tool package
- **GIVEN** a feed with the six SDK packages but no `Karu.Cli.<v>.nupkg`
- **WHEN** the tool smoke test runs with `--version <v>`
- **THEN** it exits 1 with a `missing Karu.Cli.<v>.nupkg` line and installs nothing

#### Scenario: Version is required
- **GIVEN** `tool <feed> <model-dir>` without `--version`
- **WHEN** the smoke test runs
- **THEN** it prints the usage and exits 2

### Requirement: nuget.org publishing
The `nuget` job SHALL push every `.nupkg` of the `packages` artifact, `Karu.Cli` included, to nuget.org with trusted publishing (ADR-0039).
- It needs `version` and `release`, runs in environment `nuget`, and checks out no code.
- Right before the push, `NuGet/login` (`user: secrets.NUGET_USER`) trades the job's OIDC token for a short-lived API key.
- The key reaches `dotnet nuget push` only through `env`, and the push uses `--skip-duplicate`.

#### Scenario: No stored API key
- **GIVEN** the committed `release.yml`
- **WHEN** a test reads the `nuget` job
- **THEN** its steps are download-artifact, setup-dotnet, `NuGet/login` and the push
- **AND** the push's `NUGET_API_KEY` is `${{ steps.login.outputs.NUGET_API_KEY }}`

#### Scenario: Rerun after a partial push
- **GIVEN** a tag whose `nuget` job pushed some packages and then failed
- **WHEN** the job is rerun
- **THEN** it pushes the remaining packages and skips those already on nuget.org
