# Design: add-nuget-distribution

## Context

- `src/Karu.Cli/Karu.Cli.csproj`: `OutputType` Exe, `AssemblyName` `karu`. It references Karu.Model, Karu.Data, Karu.Data.Providers (SQLite with its native library, PostgreSQL), Karu.Ui and Karu.Scenarios, and is not packable (`Directory.Build.props` sets `IsPackable` false).
- `karu --version` prints the assembly's informational version (`Program.Version`), so `-p:Version` reaches it.
- `tools/release-smoke.cs` has two modes. `bundle` checks the bundle layout, runs both executables with `--version`, runs `validate`, `migrations check` and `migrate` (lines 61–77 of `Bundle()`), then starts the runtime. `packages` builds the sample's extensions from a package feed.
- `.github/workflows/release.yml`:
  - the `packages` job packs the six SDK projects into `out/nupkg` and uploads the `packages` artifact;
  - `release` attaches every file of that artifact to the GitHub Release;
  - `nuget` pushes `dist/*.nupkg` with `NuGet/login`.
- `tests/Karu.Tools.Tests/ReleaseWorkflowTests.cs` pins the workflow text. It pins the six-package `for` loop verbatim.

## Goals / Non-Goals

**Goals:**
- a developer with the .NET 10 SDK installs `karu` from nuget.org;
- an application repository pins the CLI version in its tool manifest (`dotnet-tools.json`);
- the tool is smoke-tested before it is published;
- the spec describes the release workflow as it is.

**Non-Goals:**
- a runtime tool;
- replacing the bundles;
- a self-contained or platform-specific tool;
- shipping the JSON Schemas in the tool;
- any change to the CLI's commands or behaviour.

## Decisions

### D1. A framework-dependent, any-RID tool

`PackAsTool` with no `RuntimeIdentifiers`: one package for every platform, which runs on the installed .NET 10 runtime.
- `dotnet tool install` needs the .NET SDK anyway, so the tool adds no prerequisite.
- The SQLite native libraries come along in the tool's `runtimes/<rid>/native/` folders, as in any framework-dependent app.
- Extensions load as they do in the bundle: the CLI's `ExtensionAssemblyLoader` loads `bin/<Configuration>/net10.0/` of each extension project against the CLI's own copy of `Karu.Extensions.Sdk`.

Platform-specific or self-contained tool packages (.NET 10) would drop the runtime requirement, but they need one package per RID and a matrix in the `packages` job. They are a follow-up.

### D2. Package ID `Karu.Cli`, command `karu`

Without an explicit `PackageId`, the ID would be the assembly name `karu`. `Karu.Cli` matches the `Karu.*` prefix of the other packages and of the extension guide's package source mapping. `ToolCommandName` is `karu`, the same command as in the bundle.

The package gets `PackageReadmeFile` (`src/Karu.Cli/README.md`) and a `Description`, like `Karu.Extensions.Sdk`. Licence and repository metadata come from `Directory.Build.props`.

### D3. Smoke test: install from the feed, then reuse the bundle's CLI checks

`release-smoke tool <feed> <model-dir> --version <v>`:
1. fails, naming `Karu.Cli.<v>.nupkg`, when the feed lacks it;
2. writes a `NuGet.Config` in its scratch folder that clears every source and adds the feed. The installed package is then the one just built, never a copy from nuget.org;
3. runs `dotnet tool install Karu.Cli --version <v> --tool-path <scratch>/tool --configfile <that file>`, with `NUGET_PACKAGES` set to a private folder, as `packages` mode does;
4. runs the CLI checks on `<scratch>/tool/karu[.exe]`.

The checks of `Bundle()` lines 61–77 move into two helpers that `bundle` and `tool` both call: `VersionCheck(file, name, env)` and `CliCommands(karu, database, env)`. The bundle mode also runs `VersionCheck` on `karu-runtime`, and keeps its runtime checks.

A framework-dependent tool finds the runtime through `DOTNET_ROOT`. When that is not set, the tool mode points it at the dotnet that installed the tool. In CI, `setup-dotnet` sets it.

### D4. Workflow: three steps in `packages`, no new job

These steps come after "Smoke test the packages":
- `Pack the CLI tool`: `dotnet pack src/Karu.Cli -c Release -o out/nupkg -p:Version="$VERSION" -p:UseSharedCompilation=false`;
- `Build sample extensions`: the same command as in the `binaries` job;
- `Smoke test the CLI tool`: `dotnet run tools/release-smoke.cs -- tool out/nupkg samples/backoffice --version "$VERSION"`.

The six-package loop stays as it is.

`release` and `nuget` need no change: the artifact's `out/nupkg/*.nupkg` now holds seven files, `SHA256SUMS.txt` covers them, and `dotnet nuget push "dist/*.nupkg"` pushes them. The nuget.org trusted publishing policy covers new package IDs of its owner. If its package scope is narrowed with a glob, the glob must match `Karu.Cli`. The README says so.

### D5. Docs

- `install.md` presents the bundle first: it is the complete install and the only one for servers.
- A new section installs the CLI from nuget.org, globally or with a tool manifest.
- It also says what the tool lacks: `karu-runtime`, `web/` and `schemas/`. Editor support still takes `schemas/` from a bundle or the release.
- The first version of the tool on nuget.org is the first release after this change, and the docs say "from v0.1.3". If the next tag is a different number, task 3.1 adjusts the docs.

## Risks / Trade-offs

- **A published version is permanent.** nuget.org versions can only be unlisted. Mitigation: the tool smoke test runs before the `release` job, and `nuget` runs last.
- **Tool and runtime versions can drift.** A developer's global `karu` can be a different version from the server's bundle. Mitigation: the docs recommend a tool manifest that pins the version to the one the server runs, and `karu --version` shows it.
- **The tool needs the .NET 10 runtime.** It is installed with the SDK, so this costs nothing for the audience (D1).
