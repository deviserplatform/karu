---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# MVP cross-cutting scope: audit trail, localisation-ready labels, row-level filter hook

## Context and Problem Statement

Several cross-cutting concerns compete for MVP scope (question 22): audit trail, localisation, row-level security, multi-tenancy, offline and export. The MVP is already large.

## Decision Drivers

* Include what is expensive to retrofit
* Serve the traceability goal
* Keep the MVP small

## Considered Options

* MVP: audit trail, localisation-ready labels, row-level filter hook; later: multi-tenancy, offline, export

## Decision Outcome

Chosen option: "Audit trail, localisation-ready labels and a row-level filter hook in MVP; multi-tenancy, offline and export later". An audit trail is cheap inside the command engine and serves traceability. Label keys now spare touching every page later, and a filter hook spares redesigning the query engine.

The row-level filter hook is a C# delegate `(entity, request context) → condition or none`, expressed in the ADR-0002 grammar. The engine ANDs it at the top level of every query and its count, after the definition and user filters, so neither can widen it. It may use any field of the entity, including reference paths (the engine adds the joins), but is validated against the metamodel. It applies to compiled queries only; developer-written `.sql` queries are not filtered and must be reviewed or restricted by permission (whether they are allowed on filtered entities is still open).

Every label in UI metadata is `{key, text}` with keys `<feature>.<Entity>.<field>`, `<feature>.<Entity>.<field>.<Value>` for enum values, `<feature>.pages.<Page>` and `<feature>.commands.<Command>`. Renderer-owned texts (validation messages, pager, buttons) are keyed too. Numbers and dates are formatted with the user's language through Intl.

### Consequences

* Good, because concerns that are expensive to retrofit are designed in from the start
* Bad, because multi-tenancy, offline and export are not available in MVP

## Pros and Cons of the Options

### MVP: audit trail, localisation-ready labels, row-level filter hook; later: multi-tenancy, offline, export

* Good, because it targets retrofit cost
* Bad, because deferred concerns are excluded from MVP

## More Information

* Source: design plan decision D18, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* The plan records no alternative scope options.
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/data-access/FINDINGS.md](../../spikes/data-access/FINDINGS.md) (filter hook) and [spikes/angular-renderer/FINDINGS.md](../../spikes/angular-renderer/FINDINGS.md) (labels).
