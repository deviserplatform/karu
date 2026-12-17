# Proposal: add-sqlserver-migrations

## Why

After `add-sqlserver-provider` (S2), a new application can be created and run on SQL Server. However, two things stop it
on SQL Server:
- its model cannot change: `karu migrations add` refuses any change to an existing table;
- it cannot have developer-written `.sql` queries: the loader refuses them with KARU727.

This change is S3 of `docs/design/karu-sqlserver-plan.md` ("Design 3", Q4, Q9). It removes both refusals, with the same
results as PostgreSQL.

## What Changes

- **Altered tables on SQL Server.** `SqlServerDdlGenerator` renders `AlterTable`, and supports every column and index change
  that PostgreSQL supports, with no new `SchemaOperation`:
  - add, drop and rename columns;
  - automatic conversions and review conversions;
  - required to optional and optional to required, with the enum-default fill;
  - dropped, renamed and created `ux_`/`ix_` indexes.

  The SQL Server specifics:
  - SQL Server refuses to alter or drop a column that an index or a constraint uses, so the generator drops the named
    `ux_`/`ix_` indexes and `fk_<table>_<column>` constraints around such a change and recreates them afterwards.
  - Renames use `sp_rename`, for the column, its indexes and its `fk_` constraint.
  - Each statement of an altered table is its own batch, followed by a `GO` line. Otherwise a statement would use a
    column that an earlier statement of the same batch added or renamed (spike F9).
- **Same converted text.** A new `SqlServerConversions` stores exactly what SQLite and PostgreSQL store:
  - bool as `true`/`false`;
  - decimal with the field's scale;
  - date as `yyyy-MM-dd`;
  - datetime as UTC `yyyy-MM-dd HH:mm:ss.fff`;
  - NULL kept.

  A conversion to text is rendered as: add a new column, fill it, drop the old one, rename. A widening to decimal is an
  `ALTER COLUMN`.
- **Developer SQL on SQL Server.**
  - A `sqlserver` data source takes a new key, `readOnlyConnectionEnv`: the name of a second environment variable, whose
    login can only read (Q4). The key is required on a `sqlserver` data source when the model has `kind: sql`
    queries, and refused on `sqlite` and `postgresql` data sources.
  - `.sql` queries run in a session opened with that login. Their transaction is always rolled back.
  - At startup, Karu refuses to serve (exit 3) in two cases. One is a read-only login that can write: it is a
    sysadmin, or it holds a database, schema or object permission other than the read, view and connect ones. The
    other is a read-only login whose default schema differs from the application's.
  - The value of the variable never appears in a log or an error.
- **SQL file scanning.** In `.sqlserver.sql` files only:
  - `[name]` is a quoted identifier, with `]]` as its escape;
  - a `GO` line is refused with KARU327.

  The scanning of `.sqlite.sql` and `.postgresql.sql` files does not change.
- **S2 refusals removed.**
  - KARU727 no longer refuses `kind: sql` queries. It still refuses mapped entities until S4.
  - `karu migrations add` no longer refuses an altered table on SQL Server.
  - The shared sql-query tests that S2 kept out of the SQL Server test project are linked in.
- **Q9 message.** The refusal for dialect folders that hold different scripts keeps the rule. Its message now says what
  to do:
  - regenerate the migrations and recreate every database;
  - or remove the new data source;
  - or restore a deleted script.
- **Diagnostics.** On SQL Server, a failed sql query is logged with SQL Server's error number instead of the driver's
  constant HRESULT. The startup column check names the line from the error's line number.
- **Docs.** `src/Karu.Runtime/README.md` explains how to create the read-only login (`db_datareader`, nothing else, and
  the same default schema). ADR-0047 gains an amendment for the read-only login. `README.md` and `docs/guide/` are not
  changed: they keep saying SQL Server is "being considered" until S5.

No new NuGet or npm package. SQLite and PostgreSQL output stays byte-identical: goldens, sample scripts, snapshots and
stored values (Q8).

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `sqlserver-dialect`: the S2 refusal requirement is replaced by a requirement that refuses only mapped entities. New
  requirements cover altered tables on SQL Server, conversions that store the same text, and the read-only login for
  sql queries.
- `sql-queries`: the read-only session gains a SQL Server scenario. A new requirement covers the SQL Server file syntax
  (`[name]`, `GO` refused).
- `model-loading`: a new requirement declares `readOnlyConnectionEnv`.
- `schema-migrations`: "Dialect script sets stay aligned" now says what to do.

## Impact

- **Decisions relied on:**
  - ADR-0021 (dialect provider);
  - ADR-0006 (generated SQL migrations);
  - ADR-0047 (SQL Server provider; amended for the read-only login);
  - `docs/design/karu-sqlserver-plan.md` Q4, Q8, Q9, Design 3 and spike findings F9 and F11.

  No new ADR.
- **Models touched:**
  - Infrastructure model: `infra/datasources.yaml` gains `readOnlyConnectionEnv`, through its JSON Schema,
    `DataSourceDef` and the loader rules.
  - The application and UI models do not change. A `kind: sql` query is accepted on SQL Server, but its keywords do not
    change.
- **Code:**
  - `src/Karu.Data.SqlServer/`: the DDL generator, a new conversions file, the type mapper, the connection factory, the
    provider and a read-only login check.
  - `src/Karu.Data/Dialect/Contracts.cs`: one default-bodied `IDialectProvider` member.
  - `src/Karu.Data/Migrations/ScriptWriter.cs`: the Q9 message.
  - `src/Karu.Data/Query/SqlQueries/SqlColumnCheck.cs`: the line number.
  - `src/Karu.Data.Providers/DataSources.cs`.
  - `src/Karu.Runtime/{RuntimeHost,ApiEndpoints}.cs`.
  - `src/Karu.Model/{Sql/SqlText,Rules/SqlFileRules,Rules/DatasourceRules,Rules/ModelRules,MetamodelBuilder}.cs`.
  - `src/Karu.Metamodel/{DataSourceDef,SqlQueryDef}.cs`.
  - `schemas/datasources.schema.json`.
- **Tests:**
  - `tests/Karu.Data.SqlServer.Tests` gains alter, conversion, read-only and sql-query tests. Its project file stops
    excluding the five shared sql-query files.
  - Updates in `tests/Karu.Model.Tests`, `tests/Karu.Cli.Tests`, `tests/Karu.Data.Providers.Tests` and
    `tests/Karu.Runtime.Tests`.
- **Docs:** `src/Karu.Runtime/README.md` and `docs/adr/0047-sql-server-provider.md`.
- **Known limit, documented:**
  - The snapshot does not record a string's `max`, and Q8 keeps the snapshot format as it is.
  - So on SQL Server, a change of `max` alone writes no script and the `nvarchar(n)` column keeps its size.
  - A later type or required change of that field restates the column, and then applies the new size.
