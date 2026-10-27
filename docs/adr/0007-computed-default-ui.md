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

Chosen option: "Computed at runtime; UI YAML holds overrides only", because computed defaults follow the model automatically. A CLI command prints the effective UI of a feature so reviewers still see every screen.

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
