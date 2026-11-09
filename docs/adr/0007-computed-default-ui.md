---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Compute the default UI at runtime; UI YAML holds overrides only

## Context and Problem Statement

A default UI is derived from the application model (design principle 4, convention first). It can be computed at runtime with the UI model holding overrides only, or scaffolded into UI YAML once, committed, then edited.

## Decision Drivers

* Req 5: no generated files to maintain
* A new field should appear without anyone editing UI files
* Reviewers must still be able to see every screen

## Considered Options

* Computed at runtime; UI YAML holds overrides only
* Scaffold UI YAML once, commit, then edit

## Decision Outcome

Chosen option: "Computed at runtime; UI YAML holds overrides only", because computed defaults follow the model automatically. A CLI command prints the effective UI of a feature so reviewers still see every screen. The runtime computes the effective UI on the server; the renderer receives complete page metadata and never computes defaults itself. The same function backs the CLI command.

### Consequences

* Good, because files stay small; most features need no UI file (see ADR-0001)
* Good, because UI follows model changes without edits
* Bad, because the effective UI is not visible in Git directly; reviewers need the CLI command

## Pros and Cons of the Options

### Computed at runtime; UI YAML holds overrides only

* Good, because defaults never go stale
* Bad, because the full screen is not visible in Git without tooling

### Scaffold UI YAML once, commit, then edit

* Good, because every screen is visible in Git
* Bad, because generated files go stale on the first model change and people then maintain them, which Req 5 rules out

## More Information

* Source: design plan decision D7, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 1.
* Open points: ~~how explicit `navigation` combines with default pages (ADR-0024 adds views to navigation)~~ settled (see the amendment of 2026-10-31 below), and validator warnings for page actions that can never apply to the page's query (ADR-0024 removes page-level action lists instead).
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/angular-renderer/FINDINGS.md](../../spikes/angular-renderer/FINDINGS.md).
* Amended 2026-10-31 (change add-ui-overrides): navigation is settled. A feature that declares `navigation` in its UI file replaces its own default navigation group; features without one keep the default group; every page stays routable, whether or not navigation lists it. The effective UI command is `karu ui <folder> [feature]`.
* Amended 2026-11-08 (change add-approvals-ui): the platform page `karu.MyApprovals` with its `Approvals` navigation group, and the `approvals` block on detail pages whose entity has an approval definition, are computed defaults with no UI YAML keyword. The server computes every label and visibility decision; `karu ui` (also with `--user`) prints them, and feature output keeps the detail blocks without the platform page.
