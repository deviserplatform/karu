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

### Consequences

* Good, because both libraries are open source (MIT and Apache 2.0)
* Good, because one execution path for compiled and hand-written SQL
* Good, because the interface keeps the option to replace SqlKata with an own translator
* Bad, because SqlKata's latest release is v4.0.1 from February 2025, a maintenance risk
* Bad, because the platform owns the conversion of untyped rows to field types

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
* Phase 0 spike: SqlKata and Dapper on SQLite and PostgreSQL behind the interface.
* The plan records no other alternatives.
