# Proposal: add-release-packaging

## Why

All five phases are done. Today the only way to use Karu is to clone the repository, install the .NET SDK and Node, and build it. An application team needs three things without the Karu source:

- the `karu` CLI to validate, test and migrate its model;
- the runtime to serve the model;
- the extension SDK to build C# extensions.

There is also no LICENSE, no version, and no way to tell which build is running.

## What Changes

- **New `.github/workflows/release.yml`.** It runs when a `vX.Y.Z` tag is pushed, and by hand (`workflow_dispatch`) as a dry run that publishes nothing. Its jobs:
  - `version`: the SemVer version is the tag without `v`; a dry run gets `0.0.0-ci.<run number>`.
  - `web`: builds the Angular app once.
  - `binaries`: one leg per runtime identifier, on its native runner: `linux-x64`, `linux-arm64`, `win-x64`, `win-arm64`, `osx-x64`, `osx-arm64`. Each leg:
    - publishes the CLI and the runtime self-contained and single-file;
    - assembles the bundle `karu-<v>-<rid>` (`bin/karu`, `bin/karu-runtime`, `web/`, `schemas/`, `LICENSE`, `README.txt`);
    - smoke-tests the bundle on the sample;
    - archives it (`.zip` on Windows, `.tar.gz` elsewhere).
  - `packages`: packs the six extension SDK packages and smoke-tests them by building and testing the sample's extensions from the packages alone.
  - `release`: on a tag only. Writes `SHA256SUMS.txt` and creates the GitHub Release with every file. It is marked as a prerelease when the version has a `-suffix`.
  - Only `release` has `contents: write`, and no repository secret is used.
- **New `tools/release-smoke.cs`**, a file-based app with two modes: `bundle <dir> <model>` and `packages <feed> <model> --version <v>`.
- **New `tools/bundle-readme.txt`**: the README inside each bundle.
- **`karu --version` and `karu-runtime --version`** print the informational version: the release version, or `0.0.0-dev` for local builds.
- **Default web root.** The runtime serves `<bin>/../web` when it holds `index.html` and neither `--web-root` nor `KARU_WEB_ROOT` is given.
- **`LICENSE` (MIT).**
- **Package metadata in `Directory.Build.props`:** version `0.0.0-dev`, authors, licence expression, repository URL, and `IsPackable=false` by default. These six projects set `IsPackable=true` and a description:
  - Karu.Extensions.Sdk
  - Karu.Extensions.Generator
  - Karu.Extensions.Testing
  - Karu.Model
  - Karu.Extensions
  - Karu.Metamodel
- **Single-file analyzer warning.** `ExtensionAssembly.FromLoaded` suppresses IL3000 with a justification. It is the only `Assembly.Location` use, it is reached only from test hosts, and it already refuses an empty location. Without the suppression, warnings-as-errors fails the single-file publish.
- **ADR-0029** records the distribution decision.

## Capabilities

### New Capabilities

- `release-packaging`: the release workflow, the bundle layout and its smoke test, the extension SDK packages and their smoke test, `--version` and the bundled web root.

### Modified Capabilities

None. `continuous-integration` is about `ci.yml`, which stays byte-identical, as does `sdk-consumers.yml`.

## Impact

Relies on:
- ADR-0005: in-process extensions loaded from DLLs, hence no trimming.
- ADR-0010: the operator applies migrations, hence the CLI ships next to the runtime.
- ADR-0014: .NET 10.
- ADR-0029: new.

Models touched: none. No application, UI or infrastructure keyword, schema, sample model file, migration or snapshot changes.

Affected areas:
- `src/Karu.Cli/Program.cs`: `--version` and the usage line.
- `src/Karu.Runtime/RuntimeOptions.cs` and `Program.cs`: `--version` and the bundled web root.
- `src/Karu.Extensions/ExtensionAssemblyLoader.cs`: one attribute.
- Six csproj files and `Directory.Build.props`.
- New `.github/workflows/release.yml`, `tools/release-smoke.cs`, `tools/bundle-readme.txt`, `LICENSE` and ADR-0029.
- Tests in `tests/Karu.Cli.Tests`, `tests/Karu.Runtime.Tests` and `tests/Karu.Tools.Tests`.

No new NuGet or npm package. Two new actions are pinned by SHA: `actions/upload-artifact` v7.0.2 and `actions/download-artifact` v8.0.2.
