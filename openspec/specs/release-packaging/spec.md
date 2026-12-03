# release-packaging Specification

## Purpose
Releases Karu from a pushed `vX.Y.Z` tag without local tools: one self-contained bundle per platform (CLI, runtime,
web app and schemas) and the extension SDK as NuGet packages, each smoke-tested on the sample before it is published
to a GitHub Release (ADR-0029).

## Requirements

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

### Requirement: Release workflow hygiene
Every `uses:` in `release.yml` SHALL be pinned by a full commit SHA with a version comment, and checkout, setup-dotnet and setup-node MUST use the SHAs that `ci.yml` uses. Every job declares `timeout-minutes`, and `defaults.run.shell` is `bash`. No `continue-on-error`, `|| true`, `|| :`, `set +e` or pipe is used.

#### Scenario: Pinned actions and unmasked failures
- **GIVEN** the committed `release.yml`
- **WHEN** a test parses it
- **THEN** every `uses:` matches `<owner>/<repo>@<40 hex> # v<x.y.z>`
- **AND** every job has a positive `timeout-minutes` and no step masks a failure

### Requirement: Release version
The `version` job SHALL derive the version from the tag by removing the leading `v`.
- It MUST fail when the result is not `<major>.<minor>.<patch>` with an optional `-<prerelease>` suffix.
- A run that is not for a tag uses `0.0.0-ci.<run number>`.
- A version with a `-` suffix is published as a prerelease.
- Untagged local builds report `0.0.0-dev`.

#### Scenario: Prerelease tag
- **GIVEN** a pushed tag `v0.2.0-rc.1`
- **WHEN** the workflow runs
- **THEN** every bundle and package carries version `0.2.0-rc.1` and the GitHub Release is marked as a prerelease

#### Scenario: Malformed tag
- **GIVEN** a pushed tag `v1.2`
- **WHEN** the workflow runs
- **THEN** the `version` job fails and nothing is built or published

### Requirement: Platform bundles
For each runtime identifier `linux-x64`, `linux-arm64`, `win-x64`, `win-arm64`, `osx-x64` and `osx-arm64`, the `binaries` job SHALL run on a native runner for that platform and publish `src/Karu.Cli` and `src/Karu.Runtime` with:
- `--self-contained`, `PublishSingleFile`, `IncludeNativeLibrariesForSelfExtract`, `DebugType=embedded` and the release version;
- no trimming and no Native AOT.

#### Scenario: Native runner per platform
- **GIVEN** the committed `release.yml`
- **WHEN** a test reads the `binaries` matrix
- **THEN** each of the six runtime identifiers runs on a runner of its own operating system and architecture

### Requirement: Bundle layout
The bundle folder `karu-<version>-<rid>` SHALL hold:
- `bin/karu` and `bin/karu-runtime`, with `.exe` on Windows;
- `web/`, the built web app;
- `schemas/`, the model JSON Schemas;
- `LICENSE`;
- `README.txt`, from `tools/bundle-readme.txt` with the version and RID filled in.

It is archived as `karu-<version>-<rid>.zip` on Windows and `karu-<version>-<rid>.tar.gz` elsewhere, only after the bundle smoke test passes.

#### Scenario: Six bundles
- **GIVEN** a release of version `1.0.0`
- **WHEN** it is published
- **THEN** it holds `karu-1.0.0-linux-x64.tar.gz`, `karu-1.0.0-linux-arm64.tar.gz`, `karu-1.0.0-win-x64.zip`, `karu-1.0.0-win-arm64.zip`, `karu-1.0.0-osx-x64.tar.gz` and `karu-1.0.0-osx-arm64.tar.gz`

#### Scenario: Nothing to install on the server
- **GIVEN** an unpacked linux-x64 bundle on a machine without .NET or Node
- **WHEN** `bin/karu-runtime --model <folder>` starts with a migrated database
- **THEN** it serves the API, and the web app from the bundle's `web/`

### Requirement: Bundle smoke test
`tools/release-smoke.cs bundle <bundle-dir> <model-dir> [--version <v>]` SHALL exit 1 and name each missing file when the bundle is incomplete. Otherwise it MUST run, in order:
1. both executables with `--version`: exit 0, and a version starting with `<v>` when one is given;
2. `karu validate`, `karu migrations check` and `karu migrate --database <temporary file>` on the model, each exiting 0;
3. the bundle runtime check.

A failure prints the step and the process output, and exits 1.

#### Scenario: Incomplete bundle
- **GIVEN** a bundle folder without `bin/karu-runtime` and `README.txt`
- **WHEN** the smoke test runs
- **THEN** it exits 1 with a `missing` line for each of them and starts no process

#### Scenario: Usage error
- **GIVEN** an unknown mode or an extra argument
- **WHEN** the smoke test runs
- **THEN** it prints the usage and exits 2

### Requirement: Bundle runtime check
After the CLI checks, the bundle smoke test SHALL start `karu-runtime` in Development, on a free loopback port, without `--web-root` and without inherited `KARU_*` settings, and fetch:
- `/api/session`, which must answer 200 with `devUsers`;
- `/`, which must answer 200 with an HTML document;
- `/theme.css`, which must answer 200 as `text/css`.

It stops the runtime afterwards, whether the checks passed or not.

#### Scenario: Extensions load in the single-file executables
- **GIVEN** a published bundle and `samples/backoffice` with its extension projects built
- **WHEN** the smoke test runs
- **THEN** validate reports the model valid, the runtime starts with the sample extensions loaded, and the tool prints `release smoke passed: bundle`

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

### Requirement: Package smoke test
`tools/release-smoke.cs packages <feed> <model-dir> --version <v>` SHALL:
- fail, naming each missing `<id>.<v>.nupkg`, when the feed is incomplete;
- otherwise copy the model to a temporary folder and replace every extension project's `ProjectReference` into `src/Karu.*` with a `PackageReference` at `<v>`;
- restore `Karu.*` only from the feed, with private NuGet caches;
- build every extension project and run `dotnet test` on every `*.Tests` project.

#### Scenario: Sample extensions build from the packages alone
- **GIVEN** the six packages at version `v` in a folder
- **WHEN** the package smoke test runs on `samples/backoffice`
- **THEN** `Catalogue.Extensions`, `Customers.Extensions` and both test projects build and their tests pass with no reference into the Karu source

### Requirement: GitHub Release contents
The `release` job SHALL download every bundle and package and write `SHA256SUMS.txt` over them. It then runs `gh release create <tag> --verify-tag --generate-notes` with all of those files, plus `--prerelease` for a prerelease version.

#### Scenario: Checksums cover every file
- **GIVEN** a published release
- **WHEN** a user runs `sha256sum -c SHA256SUMS.txt` in a folder with the downloaded files
- **THEN** every bundle and package verifies

### Requirement: Version option
`karu --version` and `karu-runtime --version` SHALL print the informational version to standard output and exit 0. That is the release version, or `0.0.0-dev` with the commit suffix the SDK appends. The runtime MUST NOT load a model for `--version`. `--version` with other arguments is not a version request. The CLI usage lists `--version`.

#### Scenario: Version of a release build
- **GIVEN** executables built with `-p:Version=1.0.0`
- **WHEN** `karu --version` runs
- **THEN** it exits 0 and prints a line starting with `1.0.0`

### Requirement: Bundled web root
When neither `--web-root` nor `KARU_WEB_ROOT` is given, the runtime SHALL use the folder `web` beside its executable's folder (`<bin>/../web`) as the web root, but only when that folder contains `index.html`. An explicit option or environment variable still wins. Without either, and without such a folder, the runtime serves the API only, as before.

#### Scenario: Bundle layout
- **GIVEN** `<bundle>/bin/karu-runtime` and `<bundle>/web/index.html`
- **WHEN** the runtime starts without `--web-root` or `KARU_WEB_ROOT`
- **THEN** `GET /` answers that `index.html`

#### Scenario: Source checkout unchanged
- **GIVEN** the runtime started with `dotnet run --project src/Karu.Runtime` and no web root option
- **WHEN** it starts
- **THEN** it serves no web app, as before this change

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
