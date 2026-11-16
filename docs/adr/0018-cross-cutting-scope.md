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
* Amended 2026-11-11 with change add-conditions-audit-row-filter: the audit trail and the row-level filter hook are built. The command engine writes one entry per written record (and per command) into the platform tables `karu_audit_entry` and `karu_audit_change` in the same transaction as the write, with who (a persisted user, `System` only for a platform-run approval completion, otherwise unidentified), when, the command, the model commit and the changed fields (old and new value); a failed command leaves no entry. The row filter is a contract of kind `rowFilter` (`rowFilter:` on an entity; the sample's `ProductsForRole`) returning a condition or none; it is ANDed after the soft-delete condition into lists, counts, lookups and compiled queries, and a hidden record answers 404 on read, update, delete and commands. Still open: purge or anonymise of personal data and keeping erased values out of the trail, an audit read API and history view, retention, and whether developer-written `.sql` queries are allowed on filtered entities (they are not filtered; pilot-model README question 7, Phase 4).
* Amended 2026-11-15 with change add-sql-queries (pilot-model question 7 settled): developer-written `.sql` queries are built and stay unfiltered. The platform never adds the row filter or the soft-delete condition to them. A sql query that reads an entity with a `rowFilter` must say `unfiltered: true` (KARU822; the sample's `BrandSummary` reads Product, whose filter is `ProductsForRole`), and it always needs an explicit permission entry `<Query>: [<roles>]` (deny by default, KARU823), so only named roles run it; the sample allows Manager only. Still open: a row-filter-aware sql variant (the filter's condition passed to the SQL as parameters), and purge or anonymise of personal data from the audit trail.
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/data-access/FINDINGS.md](../../spikes/data-access/FINDINGS.md) (filter hook) and [spikes/angular-renderer/FINDINGS.md](../../spikes/angular-renderer/FINDINGS.md) (labels).
