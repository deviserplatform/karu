---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Schema version field from day one; upgrade tooling at the first breaking change

## Context and Problem Statement

The YAML model format will evolve (question 20). Once models live in several repositories, old and new files must be distinguishable.

## Decision Drivers

* Detect format version cheaply
* Do not build upgraders before they are needed

## Considered Options

* Schema version field from day one; upgrade tooling at the first breaking change
* No versioning

## Decision Outcome

Chosen option: "Schema version field from day one". One line in `app.yaml` makes every later upgrade detectable; upgraders cost nothing until a format breaks. `schemaVersion` is a required integer in `app.yaml` only; feature files inherit it. The validator reads it first and stops with one error on a missing or unsupported version, rather than reporting the new format's keys as unknown.

### Consequences

* Good, because every model is version-detectable at negligible cost
* Bad, because upgrade tooling must be built when the first breaking change lands

## Pros and Cons of the Options

### Schema version field from day one; upgrade tooling at the first breaking change

* Good, because one line now, no upgrader cost until needed

### No versioning

* Bad, because old and new files become indistinguishable across repositories

## More Information

* Source: design plan decision D16, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 1 (moved from Phase 2; the field and its check cost one schema line and about 20 lines of validator, and the walking skeleton already uses it).
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/yaml-validator/FINDINGS.md](../../spikes/yaml-validator/FINDINGS.md).
