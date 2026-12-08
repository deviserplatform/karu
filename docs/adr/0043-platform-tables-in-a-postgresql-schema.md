---
status: accepted
date: 2026-12-04
decision-makers: Karthick
---

# Platform tables in a configurable PostgreSQL schema

## Context and Problem Statement

Karu creates its platform tables (users, approvals, audit, notifications, jobs, command requests) and both migration
journals under unqualified `karu_*` names, so they land in the connection's current schema. With mapped entities
(ADR-0042) that schema usually belongs to an existing application. How does Karu keep its own tables apart, without
moving the tables of existing installs?

## Decision Drivers

* Karu's history tables must not appear among a legacy application's tables
* Existing installs must not move or change unless they opt in
* The embedded platform scripts and their checksums must not change (ADR-0021 journal)
* Every platform statement must name its table visibly, so reviewers and DBAs see where it goes
* Connection poolers such as PgBouncer must not break it

## Considered Options

* `platformSchema` on a PostgreSQL data source, with names qualified in Karu's SQL and `SET LOCAL search_path` only
  while the platform scripts run
* A connection-level `Search Path` in the connection string
* Rewriting the platform scripts with a schema placeholder
* A fixed schema `karu` for every install

## Decision Outcome

Chosen option: **`platformSchema` with qualified names**, because it leaves existing installs and scripts untouched and
keeps every statement explicit.

* `infra/datasources.yaml` accepts `platformSchema: <name>` on a `postgresql` data source (`^[a-z_][a-z0-9_]*$`, not
  `pg_*`). It is refused on SQLite. If it is absent, names stay unqualified, as before. A model with mapped entities
  and no `platformSchema` gets a warning. `karu db import` (ADR-0044) writes `platformSchema: karu_platform` (amended on 8 December 2026: `karu` collides with
  a database role named `karu`; see the search-path rule below).
* `PlatformNames` is the one place that spells platform table and journal names. Every store, query, the registry
  sync and both journals use it. A test fails the build on a platform name in a string literal elsewhere in `src/`.
* The platform initialization transaction runs `CREATE SCHEMA IF NOT EXISTS` and `SET LOCAL search_path`, so scripts
  `0001`–`0006` run unchanged. `karu migrate` creates the schema before its journal.
* When platform tables already exist in the connection's current schema and `platformSchema` names another, startup
  (exit 3) and `karu migrate` (exit 1) refuse, and print the `ALTER TABLE … SET SCHEMA` steps.
* Startup and `karu migrate` also refuse a `platformSchema` that the connection's search_path resolves to (for example
  `"$user"` with a role named like the schema), since application tables would then be created in it.

### Consequences

* Good, because legacy schemas stay clean and the platform schema can be granted, backed up and dropped as one unit
* Good, because existing installs, scripts, checksums and goldens are unchanged
* Good, because a misconfiguration is refused before anything is written
* Bad, because removing `platformSchema` from an install that used it is not detected: the old schema is no longer
  known, and Karu would start a fresh history in the current schema (documented in the upgrade guide)
* Neutral, because managed application tables still follow the connection's search path

### Confirmation

The change add-platform-schema lands the setting, `PlatformNames`, schema creation, the guard and the source check.
PostgreSQL tests run approvals, audit, notifications, jobs and idempotent commands end to end with a platform schema
while the current schema holds no platform tables, and all existing goldens stay byte-identical.

## Pros and Cons of the Options

### `platformSchema` with qualified names

* Good, because each statement shows where its table is
* Good, because `SET LOCAL` ends with the transaction and never leaks to pooled connections
* Bad, because every platform statement had to move to `PlatformNames` (a one-time change, then guarded by a test)

### Connection-level `Search Path`

* Good, because no SQL changes
* Bad, because PgBouncer in transaction mode can drop it
* Bad, because managed `CREATE TABLE` statements would follow it into the platform schema
* Bad, because reviewers would not see real table names

### Schema placeholder in the platform scripts

* Good, because scripts would name the schema
* Bad, because the script text depends on configuration, so the same script would have different checksums per install

### A fixed schema `karu` for every install

* Good, because there is nothing to configure
* Bad, because existing installs would have to move their tables on upgrade

## More Information

* Source: [../design/karu-brownfield-plan.md](../design/karu-brownfield-plan.md), decision B7, Design section 5, change C2
  (add-platform-schema).
* Relies on ADR-0021 (dialect providers, platform journal), ADR-0025 (approval tables) and ADR-0032 (command request
  table). Platform table layout: [../design/platform-tables.md](../design/platform-tables.md).
