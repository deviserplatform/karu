---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Generate SQL migrations from the model diff; people or agents review

## Context and Problem Statement

Entity changes in YAML require schema changes. Schema changes are pure SQL scripts under `migrations/<dialect>/`, verified or altered by developers or AI agents. Who writes them?

## Decision Drivers

* DDL per entity change is boilerplate, which answer 5 assigns to configuration
* Scripts are pure SQL and reviewable
* Drift between model and schema must be caught early
* Renames are ambiguous in a diff

## Considered Options

* Platform generates SQL from the model diff; people or agents review
* Hand-written migrations only

## Decision Outcome

Chosen option: "Platform generates SQL from the model diff; people or agents review". Flow: (1) someone changes an entity in YAML; (2) the CLI compares the model with the last committed model snapshot; (3) it writes a SQL script per target dialect, e.g. `migrations/sqlite/0007_add_order_priority.sql`; (4) a developer or agent reviews it and adds data migration by hand; (5) a runner applies scripts in order and records them in a journal table; (6) at startup the runtime refuses to serve if model and applied schema disagree. YAML gets a `renamedFrom:` hint and the generator flags guesses.

### Consequences

* Good, because boilerplate DDL is generated, review stays human or agent
* Good, because model/schema drift is caught before serving
* Good, because pure SQL scripts allow a separate script set per dialect
* Bad, because generated scripts still need review, and data migrations are manual
* Bad, because SQLite's limited ALTER TABLE forces table rebuilds other dialects do not need

## Pros and Cons of the Options

### Platform generates SQL from the model diff; people or agents review

* Good, because DDL is boilerplate
* Good, because review still happens
* Bad, because renames need a `renamedFrom:` hint

### Hand-written migrations only

* Bad, because slower and error-prone
* Bad, because drift is caught only at startup

## More Information

* Source: design plan decision D6, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 1.
* MVP keeps one script set for SQLite; PostgreSQL and SQL Server get their own later.
* Migration runner candidate: DbUp (not decided).
* Related: ADR-0015 (CLI rename adds the `renamedFrom:` hint).
* Amended 2026-11-01: alter migrations and the `renamedFrom:` field option are built (change add-alter-migrations). `karu migrations add` now also writes scripts for changes to existing entities: fields added, dropped, renamed through `renamedFrom` (column, indexes and foreign key follow the new name), changed in type, `required`, decimal precision or scale, or reference target, and index changes. Each dialect gets its own script with the same number and name: SQLite rebuilds the table (copying every row with its id), PostgreSQL uses `ALTER TABLE`. Where the generator cannot know a value (step 4), it writes a `karu_review(...)` placeholder that `karu migrate` refuses until a reviewer replaces it with SQL, and the CLI flags dropped data and possible renames without a hint (the flagged guesses). The hint is not stored in the snapshot and can be deleted once the rename is migrated. Still open: dropping and renaming entities (and their tables), an entity-level `renamedFrom`, and the CLI rename command of ADR-0015.
* Amended 2026-11-20: `karu migrations check <folder>` (change add-ci-and-governance) makes drift visible before runtime. It validates the model as `migrations add` does, then compares the model with `migrations/model-snapshot.json` (entities, tables and fields, and the snapshot's exact generated text), aligns the scripts of every declared dialect by number and name, and refuses `karu_review(` placeholders left in any of them. It exits 1 with one line per difference and 0 with `migrations match the model`. It is read-only (no file written, no database opened, no data source selected), and the CI workflow runs it on the sample.
* Amended 2026-12-03 with change add-storage-mapping (proposed, ADR-0042): mapped entities (existing tables named in `infra/storage/<feature>.yaml`) are outside the snapshot and the generated scripts, and the runtime checks them against the live database instead. Turning an entity that is in the snapshot into a mapped one is refused by `karu migrations add` and `karu migrations check`. A model with only mapped entities needs no `migrations/` folder. The snapshot format stays 2.
