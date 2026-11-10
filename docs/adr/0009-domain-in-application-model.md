---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Domain concepts live inside the application model

## Context and Problem Statement

Entities, aggregates, value objects, domain events and state machines could live in the application model or in a separate domain model. Req 3 names three models; answer 8 puts domain concepts in the application model; BAs think in features.

## Decision Drivers

* Req 3: three models
* Answer 8
* BAs think in features
* Keep the MVP small

## Considered Options

* Inside the application model
* A separate domain model

## Decision Outcome

Chosen option: "Inside the application model". The metamodel still keeps domain and use-case definitions apart, and the validator enforces the boundary: an entity's fields, children and computed values may reference only entities and contracts, never commands, queries, events or pages.

### Consequences

* Good, because no fourth file per feature
* Good, because splitting later is a file-layout change, not an architecture change
* Bad, because domain and use-case separation is enforced by the validator, not by file boundaries

## Pros and Cons of the Options

### Inside the application model

* Good, because it matches Req 3 and answer 8
* Good, because fewer files

### A separate domain model

* Bad, because a fourth file per feature for little gain at MVP size

## More Information

* Source: design plan decision D9, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* Amended 2026-11-10: the application model now also declares aggregates (`aggregate`, `children`, owner and `readonlyWhen` on a collection) and value objects (`valueObjects`, `value:`) in the same feature files (change add-children-and-value-objects); the sample's `customers` feature is the example.
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/yaml-validator/FINDINGS.md](../../spikes/yaml-validator/FINDINGS.md) (enforced as rule KARU402; queries and events are blocked too because an entity reference resolves only to entities).
