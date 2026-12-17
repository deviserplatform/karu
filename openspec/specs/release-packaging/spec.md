# release-packaging Specification

## Purpose
Releases Karu from a pushed `vX.Y.Z` tag without local tools: one self-contained bundle per platform (CLI, runtime,
web app and schemas) and the extension SDK as NuGet packages, each smoke-tested on the sample before it is published
to a GitHub Release (ADR-0029).

## Requirements

### Requirement: Release workflow triggers and permissions
The repository SHALL hold `.github/workflows/release.yml`, triggered by a pushed tag matching `v*` and by `workflow_dispatch`.
- It MUST declare `permissions: contents: read` at workflow level. Only `release` may declare `contents: write`.
- `release` MUST run only when `github.event_name == 'push' && github.ref_type == 'tag'`, and needs `version`, `binaries` and `packages`.
- No repository secret is used. `release` gets `github.token` through `env`.

#### Scenario: Read-only except the release job
- **GIVEN** the committed `release.yml`
- **WHEN** a test parses it
- **THEN** its triggers are exactly `push` (tags `v*`) and `workflow_dispatch`
- **AND** only `release` has `permissions`, with `contents: write`, and its `if` requires a pushed tag
- **AND** the text contains no `secrets.` expression

#### Scenario: Manual run publishes nothing
- **GIVEN** a `workflow_dispatch` run on a branch
- **WHEN** it finishes
- **THEN** the bundles and packages are workflow artifacts with version `0.0.0-ci.<run number>`, and the `release` job is skipped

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

These six projects MUST be the only packable projects. Every package declares `PackageLicenseExpression` `MIT`. `Karu.Extensions.Generator` stays analyzer-only.

#### Scenario: Packable projects
- **GIVEN** the repository
- **WHEN** a test reads every `src/` project file
- **THEN** exactly the six projects above set `IsPackable` to `true`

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

### Requirement: SQL Server driver terms in Windows bundles
The `win-x64` and `win-arm64` bundles contain the native SQL Server driver library. They SHALL hold its licence terms
unchanged, as `Microsoft.Data.SqlClient.SNI.LICENSE.txt` next to `LICENSE`, copied from the restored
`Microsoft.Data.SqlClient.SNI.runtime` package. The other bundles MUST NOT hold that file. The bundle smoke test MUST
check both.

#### Scenario: Windows bundle
- **GIVEN** a release of version `1.0.0`
- **WHEN** the `win-x64` bundle is built
- **THEN** `karu-1.0.0-win-x64/Microsoft.Data.SqlClient.SNI.LICENSE.txt` is byte for byte the package's `LICENSE.txt`, and the smoke test passes

#### Scenario: Linux bundle
- **GIVEN** the same release
- **WHEN** the `linux-x64` bundle is built
- **THEN** it holds no `Microsoft.Data.SqlClient.SNI.LICENSE.txt`, and the smoke test passes
