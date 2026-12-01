---
status: accepted
date: 2026-11-22
decision-makers: Karthick
---

# Release Karu as self-contained bundles per platform, plus the extension SDK as NuGet packages

## Context and Problem Statement

All five phases are done. The only way to use Karu today is to clone the repository, install the .NET SDK and Node, and build it. An application team needs three things without the Karu source:

* the `karu` CLI to validate, test and migrate a model;
* the runtime to serve it;
* the extension SDK to build C# extensions.

How do we package and publish Karu releases?

## Decision Drivers

* An operator installs the runtime without a .NET runtime or Node on the server
* Windows, macOS and Linux, on x64 and arm64
* Extensions are trusted in-process C# (ADR-0005). They are loaded from a DLL in an `AssemblyLoadContext` and run against the host's framework, so the host must carry the whole shared framework
* Application migrations are applied by the operator with `karu migrate` (ADR-0010), so a server needs the CLI next to the runtime
* Open-source tooling only, with no paid accounts or tiers (AGENTS.md)
* One release process, run by GitHub Actions on a tag, that a maintainer can rerun without local tools

## Considered Options

* Self-contained single-file executables per runtime identifier (RID), bundled with the web app
* Framework-dependent executables (or a `dotnet tool`) that need a .NET 10 runtime installed
* Container images
* Trimmed or Native AOT executables

## Decision Outcome

Chosen option: "Self-contained single-file executables per RID, bundled with the web app".

* **Bundles.** A release has one archive per RID: `win-x64` and `win-arm64` as `.zip`, and `linux-x64`, `linux-arm64`, `osx-x64` and `osx-arm64` as `.tar.gz`. A tar keeps the exec bit. Every archive holds the same layout:

      karu-<version>-<rid>/
        bin/karu[.exe]           the CLI
        bin/karu-runtime[.exe]   the runtime (the published Karu.Runtime, renamed)
        web/                     the built Angular app
        schemas/                 the model JSON Schemas, for editor settings
        LICENSE  README.txt

* **Publish settings.** Both executables are published with `--self-contained`, `PublishSingleFile`, `IncludeNativeLibrariesForSelfExtract` (the native SQLite library) and `DebugType=embedded`.
* **No trimming.** Extensions need the full framework, and Dapper, NJsonSchema, Quartz and System.Text.Json use reflection.
* **Web root default.** The runtime serves `<bin>/../web` when it holds an `index.html` and neither `--web-root` nor `KARU_WEB_ROOT` is set. An explicit option still wins.
* **Version.** Both executables print it with `--version`.
* **Smoke test before archiving.** Each RID is built and smoke-tested on a native GitHub runner before it is archived. The test runs `validate`, `migrations check` and `migrate` on the sample with its extensions, then starts the runtime and fetches `/`, `/theme.css` and `/api/session`.
* **Extension SDK packages.** The SDK ships as six NuGet packages:
  * `Karu.Extensions.Sdk`;
  * `Karu.Extensions.Generator` (analyzer only);
  * `Karu.Extensions.Testing`;
  * the three libraries Testing brings in: `Karu.Model`, `Karu.Extensions` and `Karu.Metamodel`.

  They are attached to the GitHub Release as `.nupkg` files for a local feed, and are not pushed to a registry. Extension authors still need the .NET 10 SDK to build their projects.
* **Versioning.** Releases are cut by pushing a SemVer tag `vX.Y.Z`. A tag with a `-suffix` is marked as a prerelease. Untagged builds report `0.0.0-dev`.
* **Licence.** Karu is MIT licensed (`LICENSE`), and every package declares `PackageLicenseExpression` MIT.
* **No signing.** Binaries are not code-signed or notarized, because both need paid accounts. The user guide shows how to clear the macOS quarantine flag and the Windows SmartScreen prompt. `SHA256SUMS.txt` lists every file in the release.

Built in change add-release-packaging (`.github/workflows/release.yml`, `tools/release-smoke.cs`).

### Consequences

* Good, because a server needs only the archive, a model folder and a database. There is no .NET runtime and no Node.
* Good, because each RID is smoke-tested on its own operating system before it is archived. That includes extension loading in a single-file host.
* Good, because application repositories can build extensions against released packages instead of a Karu checkout.
* Bad, because each executable is about 110 MB: the shared framework and ASP.NET Core are in both.
* Bad, because unsigned binaries need a manual step on macOS and a SmartScreen confirmation on Windows.
* Bad, because the arm64 Linux and Windows runners are free only for public repositories. A private repository must drop those two RIDs from the matrix or pay for runners.
* Bad, because consumers restore the packages from a downloaded folder, not from nuget.org, until a registry is chosen.

## Pros and Cons of the Options

### Self-contained single-file executables per RID

* Good, because nothing needs to be installed on the server
* Good, because the same layout works on every platform
* Bad, because of the archive size

### Framework-dependent executables or a dotnet tool

* Good, because the downloads are small
* Bad, because every server needs the matching .NET 10 runtime, ASP.NET Core included
* Bad, because the design for add-ci-and-governance left a dotnet tool as a later choice, and it still does not cover the runtime

### Container images

* Good, because hosting platforms run them directly
* Bad, because the design plan defers containers past the MVP, and Windows and macOS users would still need binaries

### Trimmed or Native AOT executables

* Good, because the executables are much smaller
* Bad, because user extensions call framework APIs that a trimmed host would have removed, and the reflection-based libraries break under trimming

## More Information

* ADR-0005: in-process extensions loaded from DLLs
* ADR-0010: production applies migrations and restarts the runtime
* ADR-0014: .NET 10 LTS
* Follow-ups, not decided here: a NuGet registry (since decided in ADR-0039: nuget.org with trusted publishing), code signing, container images, and a `karu new` starter
* ADR-0041 amends the "Versioning" bullet: releases are started by a workflow run on `main` with a version input, and the workflow creates the tag
* ADR-0040 amends the rejected "dotnet tool" option: the CLI also ships as a .NET tool for developers, while servers keep the bundles
