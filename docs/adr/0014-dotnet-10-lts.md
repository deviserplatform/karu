---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Target .NET 10 LTS

## Context and Problem Statement

The runtime backend needs a .NET version.

## Decision Drivers

* Support horizon
* Stability

## Considered Options

* .NET 10 LTS
* .NET 11 (STS)

## Decision Outcome

Chosen option: ".NET 10 LTS", supported until 14 November 2028. .NET 11 is a Standard Term Support release due November 2026 with 24 months of support, ending at about the same time.

### Consequences

* Good, because a stable release with the same support horizon
* Bad, because a move to the next LTS is needed when it ships

## Pros and Cons of the Options

### .NET 10 LTS

* Good, because LTS, supported until 14 November 2028

### .NET 11 (STS)

* Bad, because a brand-new release with no support gain

## More Information

* Source: design plan decision D14, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* https://dotnet.microsoft.com/download/visual-studio-sdks
* https://www.herodevs.com/blog-posts/net-end-of-life-eol-dates-what-you-need-to-know
* Phase 0 spikes ran on net10.0 (SDK 10.0.403): SqlKata 4.0.1 (net8.0 asset), Dapper 2.1.89, Microsoft.Data.Sqlite 10.0.14 and YamlDotNet 18.1.0; static abstract interface members, collectible AssemblyLoadContext and load-from-stream all worked. Source generators and analyzers target netstandard2.0 regardless of the runtime target.
* Amended 2026-10-29 with the Phase 0 spike findings: no change to the decision.
