# Design: add-release-packaging

## Context

See proposal.md for the motivation and the delta spec for the observable behaviour. This builds on ADR-0029.

What exists today:
- **The CLI.** `src/Karu.Cli` is AssemblyName `karu`. It parses arguments by hand and has no `--version`.
- **The runtime.**
  - `src/Karu.Runtime` builds as `Karu.Runtime` and is configured only by options and environment variables. There is no appsettings.
  - It serves the web app only when given `--web-root` or `KARU_WEB_ROOT`.
  - It applies platform migrations itself, but application migrations stay with `karu migrate`.
- **Embedded resources.** Schemas and platform migrations are embedded, so neither executable reads files next to itself.
- **Extension loading.**
  - Extensions load from `extensions/<P>/bin/{Debug|Release}/net10.0/<P>.dll` into one `AssemblyLoadContext` each.
  - `Karu.Extensions.Sdk` resolves to the host's copy by name.
  - The shared framework comes from the default context.
- **Packaging.**
  - `Karu.Extensions.Generator` is the only project with pack settings (analyzer only), and only tests pack it.
  - The sample's extension projects reference the SDK, the generator and Testing as ProjectReferences into `src/`.
  - They take `TargetFramework` from the repository's `Directory.Build.props`.
- **Workflow tests.** `tests/Karu.Tools.Tests/WorkflowTests.cs` pins `ci.yml` exactly.
- **Measurements on this host (linux-x64, .NET SDK 10.0.403).**
  - A single-file self-contained publish failed with IL3000 at `ExtensionAssembly.FromLoaded`, because of warnings-as-errors.
  - With that warning suppressed, the single-file `karu` ran `validate`, `migrations check`, `migrate` and all 11 sample scenarios with the sample extensions.
  - The single-file runtime served `/`, `/theme.css` and `/api/session`.
  - Each executable is about 110 MB.

## Goals / Non-Goals

Goals:
- A tag produces a complete release with no manual step and no repository secret.
- Every published file was smoke-tested on its own operating system first.
- An application repository can build extensions from the released packages alone.

Non-goals:
- A NuGet registry, code signing or notarization, container images, `karu new`, and a docs site.
- Trimming or Native AOT.
- Changing `ci.yml` or `sdk-consumers.yml`.

## Decisions

### D1. One bundle per RID with both executables

A server needs `karu migrate` (ADR-0010), and a developer machine needs the runtime. Two archives per RID would double the downloads for no benefit.

The runtime is renamed to `karu-runtime` after publishing. Passing `-p:AssemblyName` instead would rename every referenced project, because global properties flow into references.

### D2. Native runners, not cross-publishing

.NET can cross-publish every RID from Linux. But the extension load context in a single-file host, the native SQLite library and the macOS ad-hoc signature are only proven by running the executable. So every leg publishes and smoke-tests on its own OS.

`macos-15-intel` is named explicitly because `macos-latest` is arm64. The arm64 Linux and Windows runners are free only for public repositories (see Risks).

### D3. Smoke test as a file-based app

The smoke test is a C# file-based app, like the existing tools. It runs the same way in Git Bash on Windows and in bash elsewhere.

Bundle mode:
- clears inherited `KARU_*` variables;
- starts the runtime in Development with `KARU_MODEL_COMMIT` set, so no git lookup is needed;
- passes no `--web-root`, so `/` proves the default web root;
- uses a free loopback port and a temporary SQLite file;
- leaves the model's own `data/` untouched.

### D4. Package smoke test builds the sample's own extensions

Packages mode copies the model to a temporary `<tmp>/app/samples/<name>`. It then:
- writes `Directory.Build.props` (the net10.0 defaults) and a `NuGet.Config` with package source mapping, so `Karu.*` comes only from the feed and everything else from nuget.org;
- rewrites each `ProjectReference` into `src/Karu.*` as a `PackageReference` at the release version, with the generator `PrivateAssets=all`;
- runs `dotnet build` on the extension projects and `dotnet test` on the `*.Tests` projects.

The sample's tests find their model by walking up to `Karu.slnx`, so an empty marker file is written at `<tmp>/app`.

NuGet caches are private to the run.

### D5. Six packages

`Karu.Extensions.Testing` references `Karu.Model`, which references `Karu.Extensions` and `Karu.Metamodel`. A package can depend only on packages, so all four ship alongside the SDK and the generator.

None of the six is a supported API beyond what the SDK README documents. Their descriptions say they are brought in by Testing.

### D6. Version

- `Directory.Build.props` sets `Version` to `0.0.0-dev`.
- The workflow passes `-p:Version`, which also sets the assembly, file and package versions.
- `--version` prints `AssemblyInformationalVersion`. The SDK appends `+<commit>` to it.
- The release job uses `gh release create --verify-tag --generate-notes`, so the release cannot be created for a tag that is not on the remote.

### D7. Default web root

`RuntimeOptions.Parse` gains an optional `baseDirectory` parameter, and `Program` passes `AppContext.BaseDirectory`. The order is:
1. `--web-root`;
2. `KARU_WEB_ROOT`;
3. `<baseDirectory>/../web`, only when it contains `index.html`.

In a source checkout the base directory is `bin/<Configuration>/net10.0`, whose `../web` does not exist, so development runs are unchanged.

## Risks / Trade-offs

- **Private repository.** The `ubuntu-24.04-arm` and `windows-11-arm` runners are free for public repositories only. A private repository must remove those two matrix rows, and ADR-0029 says so.
- **Unsigned binaries.** macOS Gatekeeper quarantines a downloaded unsigned binary, and Windows SmartScreen warns about one. The user guide covers both.
- **Single-file regressions.** A later `Assembly.Location` use, or a reflection-only load, breaks single-file. The IL3000 analyzer catches the first at publish time, and the smoke test catches the second.
- **Size.** About 110 MB per executable. The tar.gz and zip archives compress that, and trimming is ruled out by ADR-0029.

## Open Questions

None.
