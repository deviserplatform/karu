---
status: deferred
date: 2026-10-27
decision-makers: Karthick
---

# Scale and performance targets

## Context and Problem Statement

The MVP needs targets for concurrent users, record volumes and response times (question 23). They are to be set with the pilot (ADR-0020). SQLite allows one writer at a time, so MVP targets should stay modest until PostgreSQL arrives.

## Decision Drivers

* Pilot requirements
* SQLite single-writer limit
* Measurable gates for Phase 2

## Considered Options

* Concurrent users target
* Largest table size target
* Response-time target

## Decision Outcome

Open. No preference was recorded; the targets for concurrent users, largest table size and response time are to be set with the pilot before Phase 2.

### Consequences

* Bad, because until targets are set, Phase 2 has no performance gate

## Pros and Cons of the Options

### Concurrent users target

* To be set with the pilot

### Largest table size target

* To be set with the pilot

### Response-time target

* To be set with the pilot

## More Information

* Source: design plan decision D19, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 2.
* The items under Considered Options are the targets to be set, not alternatives.
* Deferred 2026-11-13: the MVP sets no scale or performance targets; revisit after the MVP, before production use.
