---
status: accepted
date: 2026-10-29
decision-makers: Karthick
---

# One dialect provider per database; engines stay database-neutral

## Context and Problem Statement

Karu targets SQLite for the MVP and PostgreSQL and SQL Server later. ADR-0003 already puts query compilation behind a platform interface, but the databases differ in more places than query SQL:

* storage of values: SQLite has no decimal, date, boolean or GUID type, so the platform must fix how each is stored (data-access spike);
* column types and precision in DDL;
* schema changes: SQLite needs table rebuilds for most column and foreign-key changes, the others use ALTER TABLE (ADR-0006);
* text matching: `contains` and `startsWith` must keep ADR-0002's meaning, but LIKE ignores case for plain ASCII on SQLite, is case-sensitive on PostgreSQL and follows the collation on SQL Server;
* returning a generated key after an insert (RETURNING or OUTPUT INSERTED);
* developer-written `.sql` files, which are always written for one database.

Without one boundary, every engine (query, command, migration diff, startup schema check) would need its own per-database branches. How should Karu keep the engines database-neutral while still using each database's native types?

## Decision Drivers

* Add PostgreSQL and SQL Server later without changing the query, command or migration engines
* Use each database's native types; do not design to SQLite's limits
* Keep the real database visible to people who write `.sql` files and review migrations
* Fit ADR-0003 (SqlKata and Dapper behind a query-compiler interface) and ADR-0006 (generated SQL scripts per dialect)
* Build only SQLite for the MVP, but catch SQLite assumptions leaking into the neutral layer early
* No new packages until a task needs a second database (AGENTS.md)

## Considered Options

* One dialect provider per database, behind one interface
* Per-concern switches on a provider enum (the Deviser Platform approach)
* A full persistence abstraction (EF Core, or generic repositories over a LINQ-style API)
* No abstraction now; write SQLite-specific code and refactor when a second database arrives

## Decision Outcome

Chosen option: "One dialect provider per database, behind one interface", because it is the only option that keeps every database difference in one place without hiding the database from the people who review SQL.

The engines work on database-neutral inputs: the resolved query (ADR-0003), the list of schema operations from the model diff (ADR-0006) and field values typed by the metamodel. A dialect provider turns those into what one database needs. It has these parts:

| Part | Responsibility | Exists today |
| --- | --- | --- |
| Connection factory | Opens a new connection per unit of work; no connection held between requests | No |
| Query compiler | ADR-0003's `IQueryCompiler`: resolved query to SQL plus parameters, including the dialect's LIKE and case rules for ADR-0002 operators | Yes, in the spike (SqlKata and a 77-line own SQLite compiler) |
| Value converter | Field value to storage form and back, per field type, precision and scale; registers the Dapper type handlers the dialect needs once at startup | Yes for SQLite, in the spike |
| Type mapper | Field type plus metamodel precision, scale and length to a column type | No |
| DDL generator | Schema operations to SQL statements, including SQLite's table rebuild (create new table, copy rows, drop old, rename) | No |
| Write builder | Insert, update and delete statements, including returning a generated key | No |
| Schema reader | Reads the applied schema for ADR-0006 step 6 (refuse to serve on drift) | No; added when step 6 is built |

Further rules:

* An application has one data source dialect in the MVP, named in the infrastructure model (`infra/datasources.yaml`). The runtime picks the provider at startup.
* A provider stores values in its database's native types. Conventions that exist only because of one database (for example SQLite dates as fixed-width UTC text) stay inside that provider.
* A developer-written query names its database in the file name: `<Query>.<dialect>.sql`, for example `CustomerRevenue.sqlite.sql`. The validator fails if the active dialect's file is missing.
* Only the SQLite provider is built for the MVP. A golden-SQL test compiles every test query with SqlKata's SQLite, PostgreSQL and SQL Server compilers and compares the output with stored files. No database server and no new package are needed. A real PostgreSQL run in CI starts with Phase 2, as the design plan's risk table already says.

### Consequences

* Good, because adding a database means writing one provider and its script set, with no engine changes
* Good, because each database uses its native decimal, date, boolean and GUID types
* Good, because the provider is the single place that defines how ADR-0002's text and null semantics map to each database, and shared tests check it
* Good, because migration scripts and `.sql` files stay plain SQL that people and agents can read
* Bad, because the neutral inputs (resolved query, schema operations) must be designed before a second provider exists, so SQLite habits can leak into them; the golden-SQL test reduces this but does not cover DDL or value storage
* Bad, because `.sql` files must be written once per supported database
* Bad, because Dapper type handlers are process-wide, so one process serves one dialect; serving several dialects at once would need a different approach

### Confirmation

* No engine project references a database driver or SqlKata; only provider projects do (checked by project references, as the spike did with `PrivateAssets="compile"`).
* The golden-SQL test runs in CI from Phase 1.
* The shared ADR-0002 semantics tests run against every built provider.

## Pros and Cons of the Options

### One dialect provider per database, behind one interface

* Good, because all differences for one database live together
* Good, because it extends ADR-0003's interface instead of replacing it
* Bad, because the interface has several parts to design up front

### Per-concern switches on a provider enum (the Deviser Platform approach)

Deviser Platform (`ISqlDialect`, `TypeMapper`, `DbConnectionFactory`, `DapperExtensions`, `DdlGeneratorV2`, `QueryGenerator`) supports SQL Server, PostgreSQL, SQLite and Oracle this way.

* Good, because it is proven to work across four databases
* Good, because it is simple to start
* Bad, because one database's rules are spread over six files, and adding a database means editing every `switch`
* Bad, because the same knowledge is duplicated (identifier quoting exists in both `ISqlDialect` and `TypeMapper`)

### A full persistence abstraction (EF Core, or generic repositories over a LINQ-style API)

* Good, because mature libraries already cover many databases
* Bad, because EF Core expects entity classes at compile time, and Karu's entities exist only in YAML
* Bad, because it hides the SQL that people and agents must review, and conflicts with ADR-0003 and ADR-0006
* Bad, because Karu's own engines are the only callers, so the extra generality buys nothing

### No abstraction now; write SQLite-specific code and refactor later

* Good, because it is the least work for the MVP
* Bad, because SQLite-only assumptions spread through every engine and are expensive to remove later
* Bad, because the spike already showed the SQLite storage rules are the hardest part, and they are exactly what must not leak

## More Information

* Extends ADR-0003 (query compiler becomes one part of a provider) and ADR-0006 (DDL generator per dialect). It does not change either decision.
* Evidence: [spikes/data-access/FINDINGS.md](../../spikes/data-access/FINDINGS.md) (SQLite storage rules, the own 77-line compiler, null and case semantics).
* Prior work: Deviser Platform, local repository `D:\Projects\DeviserPlatform` (commit 20bc6f1, `backend/src/Deviser.Core.Data/Internal/`).
  * Port: the per-database SQL in `ISqlDialect`, the type table in `TypeMapper`, the operation list shape and the PostgreSQL and SQL Server branches in `DdlGeneratorV2`, and `SchemaIntrospector` for the schema reader.
  * Do not port:
    * `QueryGenerator`: queries go through SqlKata. It also passes LIKE values unescaped and lets SQL-looking expressions skip identifier checks.
    * The fixed `DECIMAL(18,2)` and the free-format SQLite date `TEXT` in `TypeMapper`.
    * The stateful `Connect()` services.
    * The SQL Server `IdentitySelectSql`, which casts `SCOPE_IDENTITY()` to `uniqueidentifier`.
  * Deviser Platform has no LICENSE file. Settle its licence before ported code ships in an open-source Karu.
* Open points, not decided here:
  * SQLite money storage, REAL or scaled INTEGER (data-access spike, to decide in Phase 1 before the first migration).
    * Decided: SQLite decimals are stored as REAL (change add-walking-skeleton); SQL arithmetic on money stays inexact, so revisit before the first money `SUM`.
  * ~~Whether `.sql` queries are allowed on entities with a row-level filter (ADR-0018).~~ Settled 2026-11-15, see the last amendment below.
* Needed by: Phase 1. Built in the walking skeleton (change add-walking-skeleton): the SQLite provider's connection factory, value converter, type mapper, DDL generator, query compiler and write builder, with the golden-SQL test and a project-boundary test.
* Amended 2026-10-30: the PostgreSQL provider was built in change add-postgresql-dialect (project `Karu.Data.PostgreSql`, with the shared SqlKata compiler moved to `Karu.Data.SqlKata`).
  * An application declares named data sources in `infra/datasources.yaml`; one process serves one, selected by `--datasource`, else `KARU_DATASOURCE`, else `default`.
  * A postgresql data source names an environment variable (`connectionEnv`) that holds the connection string, so secrets stay out of the infrastructure model.
  * ADR-0002 text matching is kept: `contains` and `startsWith` fold ASCII letters only, through `translate()` on the column and an ASCII-lowered pattern (not `ILIKE` or `lower()`, which fold non-ASCII letters too).
  * Sort results equal SQLite's: the compiler emits `NULLS FIRST` ascending and `DESC NULLS LAST` descending, and text columns are `text COLLATE "C"` (byte order, like SQLite's BINARY) on any server image.
  * Driver: Npgsql 10.0.3 (PostgreSQL Licence), referenced only by the PostgreSQL provider.
* Amended 2026-11-15 with change add-sql-queries: `.sql` files per dialect are built.
  * A query declares `sql: <File>` and the SQL lives in `<File>.<dialect>.sql` next to the feature file, one per dialect that `infra/datasources.yaml` declares. The loader checks every declared dialect's file (one `SELECT`/`WITH`, `@name` parameters, tables in `reads`); the runtime checks the active dialect's result column names against `columns` at startup (KARU713). Parameters are bound by Dapper through the provider's `ToQueryParameter`, decimals as REAL on SQLite and numeric on PostgreSQL without imposing stored-field precision or scale on query thresholds.
  * The open point on `.sql` and row filters is settled: developer SQL is never filtered, it needs `unfiltered: true` when it reads a filtered entity and an explicit permission (ADR-0018). Soft-deleted rows are excluded by the developer's own conditions (ADR-0022).
  * Developer SQL runs in a read-only session on both providers: SQLite a read-only connection with `query_only`, PostgreSQL a `READ ONLY` transaction on a second data source created with `default_transaction_read_only=on`.
  * Still open: a separate read-only database login for developer SQL (a later optional `readOnlyConnectionEnv`; today the README advises a least-privilege role), SQL Server files, checking column types at startup (names only today), tables reached through database views or functions (the table check is lexical), and half-cent `AVG`/`SUM` rounding of SQLite REAL (ADR-0003 money storage).
* Amended 2026-12-03 with change add-storage-mapping (proposed, ADR-0042): the schema reader planned above exists as a provider part (`ISchemaIntrospector`), written fresh rather than ported. PostgreSQL reads `pg_catalog` (identity and key order are not in `information_schema`); SQLite reads `sqlite_schema` and the table, foreign-key and index pragmas. Its statements are fixed provider SQL with bound names, like the journal SQL.
* Accepted 2026-10-29.
