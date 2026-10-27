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

Chosen option: "Schema version field from day one". One line in `app.yaml` makes every later upgrade detectable; upgraders cost nothing until a format breaks.

### Consequences

* Good, because every model is version-detectable at negligible cost
* Bad, because upgrade tooling must be built when the first breaking change lands

## Pros and Cons of the Options

### Schema version field from day one; upgrade tooling at the first breaking change

* Good, because one line now, no upgrader cost until needed

### No versioning

* Bad, because old and new files become indistinguishable across repositories

## More Information

* Source: design plan decision D16, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 2.
