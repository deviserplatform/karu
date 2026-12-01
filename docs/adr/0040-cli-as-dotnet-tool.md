---
status: proposed
date: 2026-12-01
decision-makers: Karthick
---

# Ship the karu CLI as a .NET tool on nuget.org for developers, next to the bundles

## Context and Problem Statement

ADR-0029 ships the CLI only inside the self-contained bundles. It rejected "framework-dependent executables or a dotnet tool" because a server must run Karu without a .NET runtime, and a tool does not cover the runtime. Since ADR-0039, the extension SDK is on nuget.org.

A developer who writes extensions has the .NET 10 SDK installed and restores the SDK packages from nuget.org. Yet they still download a 110 MB bundle for their platform to get `karu`. An application repository also cannot pin the CLI version in its own files, so its CI downloads a bundle as well. How do developers get the CLI?

## Decision Drivers

* A developer with the .NET 10 SDK installs or updates `karu` with one command
* An application repository pins the CLI version in its own files, and its CI restores it
* Servers keep needing no .NET runtime (ADR-0029)
* Every published artifact is smoke-tested first (ADR-0029)
* No new package dependency; open-source tooling only (AGENTS.md)

## Considered Options

* A framework-dependent .NET tool `Karu.Cli` on nuget.org, next to the bundles
* Platform-specific, self-contained tool packages (.NET 10)
* Bundles only (ADR-0029 as it stands)

## Decision Outcome

Chosen option: "a framework-dependent .NET tool `Karu.Cli` on nuget.org, next to the bundles".

* **Who it is for.** Developers. Servers keep using the bundle: it holds `karu-runtime`, the web app and the CLI for `karu migrate`. There is no runtime tool.
* **Package.** Package ID `Karu.Cli`, command `karu`, any RID, target `net10.0`. It is released with the same version as the bundles and the SDK packages.
* **Install.** `dotnet tool install --global Karu.Cli`, or per repository with a tool manifest (`.config/dotnet-tools.json`) and `dotnet tool restore`.
* **Smoke test.** `tools/release-smoke.cs tool` installs the package from the release feed. It then runs the CLI checks of the bundle smoke test on the sample before anything is published.
* **Publishing.** It is part of the `packages` artifact, so the GitHub Release attaches it and the `nuget` job pushes it with trusted publishing (ADR-0039).

Built in change add-nuget-distribution.

### Consequences

* Good, because developers install, update and pin the CLI with the .NET tooling they already use.
* Good, because the package is a few MB rather than a 110 MB bundle, and one package serves every platform.
* Good, because application CI can run `dotnet tool restore` and `dotnet karu validate .` with no download step.
* Bad, because the tool needs a .NET 10 runtime. Developers have it with the SDK, but servers cannot rely on it, so there are two ways to get the CLI.
* Bad, because a developer's tool and a server's bundle can be on different versions. The install guide recommends a tool manifest pinned to the server's version.
* Bad, because the tool carries no `schemas/`. Editor setup still takes them from a bundle or the release.

## Pros and Cons of the Options

### Framework-dependent .NET tool

* Good, because there is one small package for every platform
* Good, because it works with `dotnet tool` manifests
* Bad, because it needs the .NET 10 runtime

### Platform-specific, self-contained tool packages

* Good, because they would not need a .NET runtime
* Bad, because there is one package per RID, built on a matrix of native runners, and each is about the bundle's size
* Bad, because `dotnet tool install` still needs the SDK, so for the audience the gain over D1 is small

### Bundles only

* Good, because nothing changes
* Bad, because developers download and manage a platform bundle for a CLI they could get from NuGet

## More Information

* ADR-0029: bundles and the release smoke tests. This ADR amends its rejected "dotnet tool" option, for developers only.
* ADR-0039: nuget.org with trusted publishing.
* ADR-0014: .NET 10 LTS.
