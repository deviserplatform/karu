---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# SqlKata compiles SQL, Dapper executes it, behind a query-compiler interface

## Context and Problem Statement

Queries are declared in YAML and must compile to parameterised SQL for each dialect: SQLite for MVP, PostgreSQL and SQL Server later. Developers may also point a query to a `.sql` file. The platform also persists its own typed models (audit entries, migration journal). Entities exist only in YAML, not as C# classes.

## Decision Drivers

* Dialect SQL for SQLite, PostgreSQL and SQL Server
* Table and column names come from the model at runtime
* Values always bound as parameters
* Open-source licences only
* Keep an exit if a library's maintenance stalls

## Considered Options

* SqlKata for SQL compilation and Dapper for execution and mapping, behind a platform query-compiler interface
* An own SQL translator

## Decision Outcome

Chosen option: "SqlKata and Dapper behind a platform query-compiler interface". SqlKata compiles YAML queries into parameterised dialect SQL, taking table and column names directly. Dapper executes all SQL, including developer-written `.sql` files, and maps the platform's own typed models. Rows of YAML-defined entities come back untyped and the runtime converts each value by its field type in the metamodel.

The query-compiler interface takes a validated, dialect-free resolved query (identifiers resolved from the metamodel, values already converted to storage form) and returns SQL plus a parameter dictionary. No SqlKata type crosses it; the library references SqlKata with `PrivateAssets="compile"`. Validation, joins for reference paths, LIKE escaping and the row-level filter happen before the interface, so a replacement compiler inherits them. ADR-0021 widens the interface into a per-database dialect provider.

### Consequences

* Good, because both libraries are open source (MIT and Apache 2.0)
* Good, because one execution path for compiled and hand-written SQL
* Good, because the interface keeps the option to replace SqlKata with an own translator
* Bad, because SqlKata's latest release is v4.0.1 (2025-02-01); the repository is active (commits through October 2026, an unreleased compiler refactor) but has no release cadence, about 130 open issues and only a net8.0 build. The Phase 0 spike showed an own SQLite translator behind the same interface is about 80 lines, so the exit is cheap for one dialect
* Bad, because the platform owns the conversion of untyped rows to field types
* Bad, because the platform owns per-dialect storage conventions. On SQLite: decimals bind as REAL (System.Decimal binds as TEXT and breaks comparisons with expressions), date-times are stored as fixed-width UTC text `yyyy-MM-dd HH:mm:ss.fff`, dates as `yyyy-MM-dd`, booleans as 0/1, and Dapper needs Guid and UTC DateTime type handlers registered once at startup

## Pros and Cons of the Options

### SqlKata for SQL compilation and Dapper for execution and mapping, behind a platform query-compiler interface

* Good, because dialect compilation exists already
* Good, because Dapper is a thin, well-known executor
* Bad, because SqlKata maintenance may stall

### An own SQL translator

* Good, because there is no external maintenance risk
* Bad, because dialect compilation would be built and maintained in-house; kept as the exit path

## More Information

* Source: design plan decision D3, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* SqlKata release information: https://dev.co/databases/open-source/querybuilder
* Phase 0 spike (SQLite only; PostgreSQL is out of MVP scope per the decision of 2026-10-27): [spikes/data-access/FINDINGS.md](../../spikes/data-access/FINDINGS.md).
* The plan records no other alternatives.
* Money precision, raised by the spike, is settled in the walking skeleton: SQLite stores decimals as REAL (see ADR-0021). REAL does inexact arithmetic in SQL (`SUM`), so revisit before the first money aggregate in SQL; scaled INTEGER is the alternative.
* Amended 2026-10-29 with the Phase 0 spike findings: interface contract, risk bullet, storage conventions.
