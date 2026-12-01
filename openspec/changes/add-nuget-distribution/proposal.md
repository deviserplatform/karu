# Proposal: add-nuget-distribution

Implementation order: independent of the vocabulary changes. It touches only the release workflow, the CLI project file, the release smoke test and the docs.

## Why

Since v0.1.2, `release.yml` pushes the six extension SDK packages to nuget.org with trusted publishing (ADR-0039, commit 8a49566). An extension author now restores `Karu.Extensions.Sdk` like any other package. To get the `karu` CLI, though, they still download a 110 MB bundle for their platform, unpack it and put its `bin/` on `PATH`, even though they already have the .NET 10 SDK installed for their extensions. An application repository cannot pin the CLI version in its own files, so its CI downloads a bundle too.

Two more gaps:
- the trusted-publishing job was merged without a spec. The `release-packaging` spec still says "no repository secret" and "only `release` has permissions", and both are now wrong;
- the user guide still says the SDK packages are only in a folder (fixed in part) and has no way to install Karu from NuGet.

## What Changes

- **CLI tool package.** `src/Karu.Cli` packs as a .NET tool: package `Karu.Cli`, command `karu`, framework-dependent on `net10.0`. Developers run `dotnet tool install --global Karu.Cli`, or pin it per repository with a tool manifest and `dotnet tool restore`.
- **Tool smoke test.** `tools/release-smoke.cs` gets a third mode, `tool <feed> <model-dir> --version <v>`. It installs the tool from the feed and runs the same CLI checks as the bundle mode: `--version`, `validate`, `migrations check` and `migrate`.
- **Release workflow.** The `packages` job also packs `Karu.Cli`, builds the sample extensions and runs the tool smoke test. The `release` and `nuget` jobs are unchanged: they already take every `.nupkg`, so the tool is attached to the GitHub Release and pushed to nuget.org.
- **Spec catches up with trusted publishing.** The `release-packaging` spec describes the `nuget` job, its `id-token: write` permission and its one secret, `NUGET_USER`.
- **Docs.** `docs/guide/install.md` and `README.md` show both ways to install: the bundle (everything; required on servers) and the CLI from nuget.org (developers). The extensions guide gets the first version on nuget.org right: v0.1.2.

Not in this change: a runtime tool (servers keep the bundle), platform-specific or self-contained tools, and tool manifests in the app-repository guide and tutorial.

## Decisions relied on

- ADR-0029: bundles for servers, the six SDK packages, the release smoke tests. Its rejected "dotnet tool" option is amended for developers only.
- ADR-0039 (proposed): nuget.org with trusted publishing. Accepted when this change is archived.
- ADR-0040 (new, proposed): the CLI as a framework-dependent .NET tool for developers, next to the bundles.
- ADR-0014: .NET 10, the tool's target framework.

## Models touched

- Application model, UI model and infrastructure model: none.
