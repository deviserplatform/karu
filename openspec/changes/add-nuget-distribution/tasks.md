# Tasks: add-nuget-distribution

Start after the decision-maker accepts ADR-0040.

## Dependency overview

    wave 1:  1 CLI tool package and smoke mode (no dependency)
    wave 2:  2 Release workflow (after 1)
    wave 3:  3 Docs (after 2)
    wave 4:  4 Release check (after the merge; by hand)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta spec first.
- Commit each group as `add-nuget-distribution: group <n>`.
- No new NuGet or npm package.

## 1. CLI tool package and smoke mode

Dependencies: none.

Files:
- `src/Karu.Cli/Karu.Cli.csproj`: `IsPackable`, `PackAsTool`, `ToolCommandName` `karu`, `PackageId` `Karu.Cli`, `Description`, `PackageReadmeFile` (design D1, D2)
- `src/Karu.Cli/README.md` (new: the nuget.org page)
- `Directory.Build.props` (the comment on packable projects)
- `tools/release-smoke.cs`: the `tool` mode and the shared `CliChecks` helper (design D3)
- `tools/README.md` (the `tool` mode)
- `tests/Karu.Tools.Tests/ReleaseSmokeTests.cs`

- [x] 1.1 Make `Karu.Cli` a tool package. `dotnet pack src/Karu.Cli` builds with `TreatWarningsAsErrors`, and the package holds `tools/net10.0/any/karu.dll`, the SQLite native libraries and `README.md`.
- [x] 1.2 Add the `tool` mode with the shared CLI checks (`VersionCheck`, `CliCommands`). The `bundle` mode's output and exit codes are unchanged.
- [x] 1.3 Tests:
  - the usage lists `tool`;
  - `tool` without `--version` exits 2;
  - a feed without `Karu.Cli.<v>.nupkg` names it and exits 1.
- [x] 1.4 Local end-to-end run: build the two sample extension projects, pack with `-p:Version=9.9.9` into a temporary folder, and run `dotnet run tools/release-smoke.cs -- tool <folder> samples/backoffice --version 9.9.9`. It passes.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Tools.Tests --filter "FullyQualifiedName~ReleaseSmoke"`, then 1.4.

## 2. Release workflow

Dependencies: after group 1.

Files:
- `.github/workflows/release.yml` (`packages` job: three steps; design D4)
- `tests/Karu.Tools.Tests/ReleaseWorkflowTests.cs`

- [x] 2.1 Add "Pack the CLI tool", "Build sample extensions" and "Smoke test the CLI tool" after "Smoke test the packages". Update the header comment.
- [x] 2.2 Tests:
  - the three steps, their commands and their order;
  - the `Karu.Cli.csproj` tool properties;
  - exactly seven packable projects under `src/`;
  - the permissions test names `nuget` as the only job with `id-token: write` (already pinned by the trusted-publishing test; keep it).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Tools.Tests --filter "FullyQualifiedName~WorkflowTests"`.

## 3. Docs

Dependencies: after group 2.

Files:
- `docs/guide/install.md`:
  - the intro and the release table;
  - a new section, "Install the CLI from nuget.org";
  - "What else you need", Editor support and Upgrading.
- `README.md`:
  - the user guide pointer;
  - Releases: the seven packages;
  - "Publishing to nuget.org": the policy's package scope.
- `docs/guide/build/extensions.md`: the SDK is on nuget.org from v0.1.2.
- `docs/adr/README.md`: the ADR-0040 row, if the decision-maker changed its status.

- [x] 3.1 Install guide (design D5): the bundle first, then the CLI tool, globally or with a tool manifest, and what the tool lacks. Use the version of the next tag for "first on nuget.org".
- [x] 3.2 README Releases section and the nuget.org setup note.
- [x] 3.3 Fix the version in the extensions guide.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Tools.Tests` (the README branch-protection test reads `README.md`). Check the links with `grep -n "](.*\.md" docs/guide/install.md`.

## 4. Release check

Dependencies: after the merge to `main`.

- [ ] 4.1 Run Release through `workflow_dispatch` on `main`. `packages` passes, including the CLI tool smoke test.
- [ ] 4.2 Release the next version: push the `v*` tag, or, once add-dispatch-release is merged, run Release with the version. `nuget` pushes seven packages. On a clean machine, `dotnet tool install --global Karu.Cli --version <v>` then `karu --version` prints `<v>`.
- [ ] 4.3 Set ADR-0039 and ADR-0040 to accepted, then archive this change.

Test: the workflow run in 4.1, then 4.2 by hand.
