# Design: add-sqlserver-migrations

## Context

This is change S3 of `docs/design/karu-sqlserver-plan.md` ("Design 3", Q4, Q9). S2 (`add-sqlserver-provider`, archived
2026-12-17) added `src/Karu.Data.SqlServer`. That provider creates tables but refuses three things:
- `SqlServerDdlGenerator.Render(AlterTable)` throws "changing an existing table ... comes in a later Karu release". The
  CLI prints the message and exits 1.
- `SqlFileRules` reports KARU727 for every `kind: sql` query while a `sqlserver` data source is declared, and skips
  sqlserver in its per-dialect file loop.
- `tests/Karu.Data.SqlServer.Tests` excludes five shared sql-query files (`Compile Remove`, marked "S3").

What S2 already prepared for this change:
- **Named constraints.** `SqlServerTypeMapper.ColumnDefinition(field, table)` names every constraint: `pk_<t>`,
  `fk_<t>_<c>`, `ck_<t>_<c>`, `df_<t>_<c>`. `ck_` and `df_` exist only on the `id` column, which `AlterTable` never
  touches. So the constraints a column change must handle are `fk_<t>_<c>` and the indexes `ux_<t>_<c>`/`ix_<t>_<c>`.
- **Batches.** `IMigrationSessionSql.Batches` and `SqlServerMigrationSessionSql` split a script at `GO` lines. All
  batches run in one transaction, and the runner rolls back on a failing batch (F9).
- **Read-only session seam.** `IDialectProvider.OpenReadOnlySession()` exists, with a default that throws.
  `SqlColumnCheck` and `SqlQueryService` use it.

The shared model side (`AlterDiff`, `Conversions.Classify`, `SchemaOperation`) is dialect-neutral. It does not change:
the prompt says "do not add operations". `SnapshotColumn` records no `max` for strings, and Q8 freezes the snapshot
format (see D5).

Code read for this design:
- `src/Karu.Data.PostgreSql/PostgreSqlDdlGenerator.cs`, which this change mirrors, with the statement order of
  add-alter-migrations D8.
- `PostgreSqlConversions.cs`.
- `SqlServerTypeMapper.cs`.
- `ScriptWriter.PlanAll`.
- `SqlText.Scan`.
- `DatasourceRules`.
- `DataSources.SelectServer`.
- `RuntimeHost` (startup order: data source selection, migration status, then `SqlColumnCheck`).
- `SqlColumnCheck.LineOf`.
- `ApiEndpoints.SqlErrorMessage`.

## Goals / Non-Goals

**Goals:**
- Every `AlterTable` that PostgreSQL renders also renders on SQL Server and keeps rows. Conversions store the same text.
- `.sql` queries run on SQL Server through a login that can only read, and Karu checks that at startup.
- `.sqlserver.sql` files are scanned with T-SQL's `[name]` quoting, and `GO` is refused in them.
- SQLite and PostgreSQL output, and the scanning of their files, stay byte-identical (Q8).

**Non-Goals:**
- Mapped entities, `karu db verify` and `karu db import` on SQL Server (S4). KARU727 stays for mapped entities.
- New schema operations, and a snapshot that records `max` (D5).
- A command that fills in the scripts of a newly added dialect (Q9).
- The backoffice sample on SQL Server, CI and public docs (S5).

## Decisions

### D1. Settled points, confirmed

These come from the plan and the prompt, and are not reopened:
- **Q4.** A `sqlserver` data source names a second variable, `readOnlyConnectionEnv`, whose login can only read. The key
  is required when the model has `.sql` queries and refused on other dialects. Its value is never logged or shown.
- **Q8.** SQLite and PostgreSQL goldens, sample scripts, snapshots and stored values do not change.
- **Q9.** The rule that refuses dialect folders holding different scripts stays. Only its message changes (D6).
- **Operations.** Every `SchemaOperation` that PostgreSQL supports is supported, with the same converted text. No
  operation is added.
- **SQL files.** In `.sqlserver.sql` files, `GO` is refused and `[name]` is read with `]]` as its escape. Other dialects
  scan as before.
- **S2 refusals.** They go for `.sql` queries and altered tables, and stay for mapped entities.
- **Docs.** `README.md` and `docs/guide/` are not changed. The notes go in `src/Karu.Runtime/README.md`, and ADR-0047
  gets an amendment.

### D2. Rendering an altered table

`SqlServerDdlGenerator.Render(AlterTable)` writes the line `-- <Summary>`. Each statement after it is followed by a line
`GO`, and statements are separated by a blank line:

```sql
-- Catalogue.Product: ...
EXEC sp_rename N'[catalogue_product].[warranty_months]', N'warranty_period', N'COLUMN';
GO

ALTER TABLE "catalogue_product" ALTER COLUMN "price" decimal(15,2) NULL;
GO
```

**Why a batch per statement.** SQL Server compiles a whole batch before it runs any of it. A statement that uses a
column added or renamed earlier in the same batch fails with error 207 (F9). One batch per statement is always correct,
and simpler than finding the statements that need a break. The script's trailing `GO` also means that the next
operation of the script starts a new batch. The runner keeps all batches in one transaction (S2 D14).

**The sets the generator works out.** From the operation alone, without a database:
- **Changed column:**
  - an `AlterColumn` that needs a column statement on SQL Server: a `Cast`, a `Review`, a change of `required`, or a
    `Same` change between `string` and `enum` (D4);
  - every `DropColumn`.
- **Held indexes:** the `ux_`/`ix_` names of the old fields of changed columns. The old fields are rebuilt from the
  snapshot, so they carry `Unique` and `Type`. Names already in `DroppedIndexes` do not count. A held index is dropped
  under its old name, is left out of `RenamedIndexes`, and is created again under its new name when the new field
  still wants it (unique gives `ux_`, a reference gives `ix_`), unless `CreatedIndexes` already creates it.
- **Held foreign keys:** `fk_<t>_<old column>`:
  - for every changed column whose old field is a reference;
  - for every dropped reference column.

  Each is dropped before the change. It is added again as `fk_<t>_<new column>` after the change when the new field is a
  reference. The same applies to an added reference column and to a review conversion that ends in a reference.

**Statement order.** It mirrors add-alter-migrations D8, with the SQL Server steps around it:
1. Dropped indexes: `DROP INDEX "<ix>" ON "<t>";`, first `DroppedIndexes`, then held indexes in old field order.
2. Held foreign keys: `ALTER TABLE "<t>" DROP CONSTRAINT "fk_<t>_<c>";`.
3. Dropped columns: `ALTER TABLE "<t>" DROP COLUMN "<c>";`.
4. Renames of kept columns that have no review conversion:
   - the column: `EXEC sp_rename N'[<t>].[<old>]', N'<new>', N'COLUMN';`;
   - the renamed indexes that are not held: `EXEC sp_rename N'[<t>].[<old ix>]', N'<new ix>', N'INDEX';`;
   - the `fk_` constraints of renamed references that are not held: `EXEC sp_rename N'[fk_<t>_<old>]', N'fk_<t>_<new>',
     N'OBJECT';`.
5. Altered columns (D3, D4), then the unique flips that resize a column (below).
6. Added columns: `ALTER TABLE "<t>" ADD "<c>" <type> NULL;`, then the fill (`UPDATE "<t>" SET "<c>" = <fill>;`), then
   `ALTER TABLE "<t>" ALTER COLUMN "<c>" <type> NOT NULL;` when the field is required. No inline `REFERENCES`.
7. Foreign keys: `ALTER TABLE "<t>" ADD CONSTRAINT "fk_<t>_<c>" FOREIGN KEY ("<c>") REFERENCES <target> ("<key>");`, in
   new field order. The target is written as in `SqlServerTypeMapper.Target`. The default `WITH CHECK` validates
   existing rows, so a review fill that names a missing row fails the script.
8. Created indexes: first `CreatedIndexes`, then held indexes recreated, in the order of `SchemaOperation.Indexes`.
   They are rendered as for new tables, with the filtered `WHERE "deleted_at" IS NULL` on `ux_`.

**SQL Server rules the generator follows:**
- `ALTER COLUMN` always states the whole type and `NULL` or `NOT NULL`. A text type includes `COLLATE
  Latin1_General_100_BIN2`. Without them, SQL Server makes the column nullable and gives it the database's default
  collation.
- The type comes from a new `SqlServerTypeMapper.StorageType(FieldDef)`: the type alone, with no nullability and no
  constraint. A reference gets the target key's type.
- `sp_rename` parses its first argument itself, so the names in it are bracketed. The new name is written plain:
  brackets there would become part of the name. Names are already validated (`^[a-z][a-z0-9_]*$`). One-part names
  resolve in the connection's default schema, which holds the application's tables.
- String literals are `N'...'` with `''` escapes: enum fill values and `karu_review` reasons.
- `karu_review(N'<Entity.field>: <reason>'[, "<old column>"])` has the same shape as on PostgreSQL. The runner refuses
  it before running anything (add-alter-migrations D3).
- A changed table without any statement (a change SQL Server stores the same way) still writes the summary line.
- **Unique flips that resize (decided during apply).** The diff records a field gaining or losing `unique` only as a
  created or dropped `ux_` index, with no `AlterColumn`. For an enum, or a string without a storable `max`, the SQL Server
  type differs between the two forms (`nvarchar(850)` unique, `nvarchar(max)` otherwise): an `nvarchar(max)` column
  cannot be indexed (error 1919), and an `nvarchar(850)` one refuses longer values. So such a kept field is restated
  with `ALTER COLUMN "<c>" <new type> <NULL|NOT NULL>` in step 5, after its old `ux_` is dropped and before the new one
  is created, unless its `AlterColumn` already restates it. A string with a `max` writes no column statement. A model
  that declares a sqlserver data source never reaches this: KARU728 refuses a unique enum and a unique string without a
  `max` of 850 or less at load. Only code-built operations do, such as the Product golden, so the README does not
  describe it.

### D3. Conversions that store the same text

`SqlServerConversions` (new, beside `PostgreSqlConversions`) holds the expressions for the automatic (`Cast`) pairs of
`Conversions.Classify`. SQL Server has no `ALTER COLUMN ... USING`, and an implicit `ALTER COLUMN` to `nvarchar` would
store `1`/`0` for a bit and keep the offset of a `datetimeoffset`. So a conversion to text is a replacement, the same
shape as a review conversion:
1. `ADD "karu_new_<c>" <type> NULL`. When the column is also renamed, the new name is used instead.
2. `UPDATE "<t>" SET "karu_new_<c>" = <expression>`.
3. `ALTER COLUMN ... NOT NULL` when the field is required.
4. `DROP COLUMN "<c>"`.
5. `sp_rename` of `karu_new_<c>` to `<c>`.

A conversion to decimal is a single `ALTER TABLE "<t>" ALTER COLUMN "<c>" decimal(p,s) <NULL|NOT NULL>`. The implicit
conversion is exact when it widens, and an integer too large for the new precision fails with error 8115.

| From → to | Expression (`c` = quoted old column) |
| --- | --- |
| int, decimal → string | `CONVERT(nvarchar(max), c)` (decimal(p,s) prints exactly s digits: `19.90`) |
| bool → string | `CASE c WHEN 1 THEN N'true' WHEN 0 THEN N'false' END` |
| date → string | `CONVERT(nvarchar(10), c, 23)` |
| datetime → string | `CONVERT(nvarchar(23), CAST(SWITCHOFFSET(c, '+00:00') AS datetime2(3)), 121)` |
| int, decimal → decimal | none: `ALTER COLUMN` |

Any other pair throws `NotSupportedException`, as `PostgreSqlConversions.Using` does.

The expression yields `nvarchar(max)` and the new column is `nvarchar(<max>)`. A value longer than the field's `max`
therefore fails the `UPDATE` with error 2628 (`ANSI_WARNINGS` is on in SqlClient), and the script rolls back. This is
the spec's "a value the new column cannot hold". PostgreSQL's `text` has no length, so there the same change succeeds.
It is listed under Risks.

For nullability, the decimal `ALTER COLUMN` keeps `NOT NULL` only when the field was and stays required. When an
optional field becomes required, the fill (enum default only) and a second `ALTER COLUMN ... NOT NULL` follow, as
PostgreSQL's `SET NOT NULL`.

### D4. `string` ↔ `enum` restates the column (please review)

`Conversions.Classify` calls `string` ↔ `enum` `Same`, because both are text, and PostgreSQL writes no statement. On SQL
Server the two have different sizes:
- a string is `nvarchar(<max>)`;
- an enum is `nvarchar(max)` (`nvarchar(850)` if unique, which KARU728 refuses).

A later `unique` on a former enum would then fail with error 1919, since an `nvarchar(max)` column cannot be indexed.

So for such an `AlterColumn`, the SQL Server generator writes `ALTER COLUMN "<c>" <new text type> <NULL|NOT NULL>`.
Shrinking to a smaller `max` fails loudly when a value is longer. This is still inside the existing operation, and no
operation is added.

Rejected:
- Leaving the type alone: the later index fails.
- Restating every text column the script touches: that changes statements for no gain.

### D5. A change of `max` alone writes nothing (please review)

`SnapshotColumn` keeps `max` only for string ids, so `AlterDiff` sees no change when a string's `max` changes, and no
dialect writes a script. On PostgreSQL and SQLite the column has no length. On SQL Server the column keeps its old
`nvarchar(n)`:
- a larger `max` lets the API accept values that the column then refuses (error 2628, a 500);
- a smaller one is checked by Karu only.

The column is restated, and so resized, only by a later type or required change of that field (D3, D4).

Recording `max` in the snapshot would change every snapshot and sample snapshot, which Q8 forbids in this plan. Mapping
every non-unique string to `nvarchar(max)` would change S2's DDL. Both are listed as open questions. This change
documents the limit in `src/Karu.Runtime/README.md`, with the manual statement to run.

### D6. The Q9 message

`MultiScriptPlan.AlignmentMessage` keeps its first line and the per-dialect list, and its last sentence becomes:

```text
Regenerate the migrations for all declared dialects (delete the migrations folder and run `karu migrations add`), then recreate each database of this application and run `karu migrate`: the regenerated scripts do not match the journal of an existing database. To keep a database that holds data, remove the new data source from infra/datasources.yaml instead. If a script was deleted from one folder, restore it from version control.
```

The rule itself does not change. `CliTests` asserts `Contains("Regenerate the migrations for all declared dialects")`,
which stays true. `PlanAllTests` asserts the whole text and is updated.

### D7. `readOnlyConnectionEnv` in the infrastructure model

- **Schema.** `schemas/datasources.schema.json` gains `readOnlyConnectionEnv` (`"type": "string"`, the `connectionEnv`
  pattern), described as "sqlserver: name of the environment variable holding the connection string of a login that can
  only read; required when the model has sql queries". The schema's unknown-key message then lists five keys:
  `DatasourcePlatformSchemaTests` (`Allowed keys: dialect, file, connectionEnv, platformSchema`) is updated.
- **Metamodel.** `DataSourceDef` gains the optional trailing parameter `string? ReadOnlyConnectionEnv = null`, which
  `MetamodelBuilder` reads.
- **Rules.** `DatasourceRules.Check` gains a `bool hasSqlQuery` parameter, passed from `ModelRules` like
  `hasMappedEntity`, and `AllowedKeys` gains the key. Existing codes are reused:

| Case | Code | Position | Message |
| --- | --- | --- | --- |
| key on sqlite or postgresql | KARU704 `KeyOfOtherDialect` | the key | `'readOnlyConnectionEnv' belongs to a sqlserver data source; remove it from '<ds>'` |
| sqlserver, model has sql queries, key missing | KARU202 `MissingRequired` | the data source key | `a sqlserver data source needs 'readOnlyConnectionEnv' when the model has sql queries; add it to '<ds>', e.g. readOnlyConnectionEnv: KARU_SQLSERVER_READONLY` |

Without sql queries the key is allowed and not needed, and its variable is never read.

### D8. SQL file rules and the T-SQL scan

- **Signature.** `SqlText.Scan(string text, bool sqlServer = false)`. Every existing caller passes nothing, so
  `.sqlite.sql` and `.postgresql.sql` files, and `SqlTextTests`, scan exactly as before.
- **`[name]`.** When `sqlServer` is set, `[`...`]` is an identifier token (`Quoted: true`), with `]]` read as `]`. Like
  `"..."`, it starts a statement.
- **`GO`.** When `sqlServer` is set, a line holding only `GO` (any case, optionally followed by a count, with surrounding
  whitespace) outside strings, comments and quoted identifiers is recorded in a new `SqlScan` member,
  `BatchSeparators` (line and column), which defaults to empty. The scanner sees such a line as a word token, so the
  statement count alone would not catch it.
- **Unchanged.** `$tag$` quoting and the `@` rules stay as they are for every dialect. T-SQL has no dollar quotes, and
  the prompt limits the T-SQL changes to `[name]` and `GO`.
- **`SqlFileRules`.**
  - The KARU727 branch for sql queries and the `NotYet` skip go: `sqlserver` joins the KARU327 per-dialect loop
    ("missing for data source ...").
  - `CheckFile` scans with `sqlServer: dialect == "sqlserver"`, and reports KARU327 at each separator: `a sql query file
    is sent to SQL Server as one batch; remove the GO line`.
- **Comments.** The KARU727 comment in `Codes.cs` and the `SqlQueryDef.Files` comment are updated.
- **Fixtures.**
  - `sqlserver-sql-query-refused` becomes `sqlserver-sql-query-without-read-only-login` (`git mv`). It gains a
    `BrandSummary.sqlserver.sql`, so its only diagnostic is KARU202 at `sql` in `infra/datasources.yaml`.
  - `sqlserver-sql-query-with-file` gains `readOnlyConnectionEnv` and loads clean: its `expected.txt` becomes empty,
    which `ModelLoaderTests` reads as "no diagnostics" (as in `sqlserver-declared`).
  - New `sqlserver-sql-file-go` (a `GO` line, KARU327 at that line) and `postgresql-read-only-env` (KARU704 at the key).

### D9. The read-only session on SQL Server

- **Constructors.**
  - `SqlServerProvider(string? connectionString, string? platformSchema = null, string? readOnlyConnectionString =
    null)`.
  - `SqlServerConnectionFactory` validates the second string the way it validates the first: an invalid string throws
    `ArgumentException("The SQL Server read-only connection string is not valid.")` without its text.
  - An internal overload takes `Func<string?>` for tests (D12).
- **`OpenReadOnly()`.**
  - It opens a `SqlConnection` on the read-only string, which gets its own pool, and runs
    `BeginTransaction(IsolationLevel.ReadCommitted)`.
  - It returns `ReadOnlySession`. Disposing the session rolls back and closes the connection.
  - Without a read-only string it throws `InvalidOperationException("no read-only connection string")`. The runtime
    never reaches that: D10 checks first.
- **Protection.** SQL Server has no read-only transaction, so the login's permissions are the protection. The rollback
  makes sure nothing persists. `SnapshotReadTransaction` is not used on this pool.
- **Pools.** `Dispose()` clears both pools, so a test can drop both logins.

### D10. The startup check of the read-only login

**The new member.** `IDialectProvider` gains a default-bodied member, so SQLite and PostgreSQL do not change:
`IReadOnlyList<string> CheckReadOnlySession(string? dataSourceName = null) => [];`

**Runtime.** In `RuntimeHost`, when `model.SqlQueries.Any()`, the check runs after `MigrationStatus.Check` and before
`SqlColumnCheck`. Problems exit 3.

**Selection.** `DataSources.Select` gains `bool readOnlySession = false`. Only the runtime passes
`model.SqlQueries.Any()`. When it is true and the dialect is sqlserver:
- the variable named by `def.ReadOnlyConnectionEnv` is read;
- unset or empty is `ConnectionVariableUnset`, exit 2: `environment variable <VAR> for data source '<ds>' is not set`;
- an invalid string is `InvalidConnectionString`, exit 2, naming only the variable.

A code-built model without the key, which the loader would refuse, is `ConnectionVariableUnset`, naming
`readOnlyConnectionEnv`. The CLI (`migrate`, `migrations`, `db`) never reads the variable.

**The checks.** `SqlServerReadOnlyCheck.Check` (new file) runs in this order:
1. **Connect.** It opens a read-only connection. On a `SqlException` the message is `Data source '<ds>': the login of
   readOnlyConnectionEnv cannot connect (SQL Server error <Number>).` It carries the number only, never the driver's
   message, which can quote the login.
2. **Default schema.** It compares `SCHEMA_NAME()` on that connection with `SCHEMA_NAME()` on an application
   connection. When they differ: `Data source '<ds>': the read-only login's default schema is '<a>', but the
   application's tables are in '<b>'. Set it with: ALTER USER [<user>] WITH DEFAULT_SCHEMA = [<b>];`. Here `<user>` is
   `USER_NAME()` of the read-only connection, with `]` doubled.
3. **Permissions.** The first write permission, from one query on the read-only connection:

```sql
SELECT TOP (1) s, p FROM (
  SELECT N'server' AS s, N'sysadmin' AS p WHERE IS_SRVROLEMEMBER(N'sysadmin') = 1
  UNION ALL SELECT N'database', permission_name FROM fn_my_permissions(NULL, N'DATABASE')
  UNION ALL SELECT QUOTENAME(sc.name), x.permission_name FROM sys.schemas sc
    CROSS APPLY fn_my_permissions(QUOTENAME(sc.name), N'SCHEMA') x
    WHERE sc.schema_id < 16384 AND sc.name NOT IN (N'sys', N'INFORMATION_SCHEMA', N'guest')
  UNION ALL SELECT QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name), x.permission_name FROM sys.objects o
    CROSS APPLY fn_my_permissions(QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name), N'OBJECT') x
    WHERE o.is_ms_shipped = 0 AND o.type IN ('U', 'V', 'P', 'FN', 'IF', 'TF', 'SN') AND x.subentity_name = N''
) w
WHERE p NOT IN (N'CONNECT', N'SELECT', N'SHOWPLAN', N'REFERENCES') AND p NOT LIKE N'VIEW %'
ORDER BY CASE s WHEN N'server' THEN 0 WHEN N'database' THEN 1 ELSE 2 END, s, p;
```

   A row gives: `Data source '<ds>': the login of readOnlyConnectionEnv can write (<p> on <s>); sql queries need a
   login that can only read. Give its database user the role db_datareader and nothing else.` The securable is printed
   without brackets in the object case (`INSERT on catalogue_brand` in the default schema, `dbo.catalogue_brand`
   otherwise), so the spec scenario reads naturally.

**Please review.** This is an allow-list, not a deny-list. Any permission other than connect, read and view counts as
writing. That covers ownership, `ALTER`, `CONTROL`, `EXECUTE` (a procedure can write through ownership chaining) and
the `CREATE *` permissions (`SELECT ... INTO` creates a table).

Rejected:
- `HAS_PERMS_BY_NAME` for a fixed list: it misses permissions nobody listed.
- Trying a write and rolling it back: that needs a table, and it runs a write against a production database.

The tests pin it with four logins (D12).

The variable's value never reaches a message: the messages name the data source and say `readOnlyConnectionEnv`, and
`RuntimeHost` already prints only the message lines.

### D11. Column check and failure diagnostics on SQL Server

- **Column check.** `SqlColumnCheck` keeps the default path: `CommandBehavior.SchemaOnly` with typed NULL parameters,
  in the read-only session. SqlClient sends it as `SET FMTONLY ON`, and the statement is not run.
  - The shared test that runs a statement that fails only when executed (`Dialect.SqlFailsWhenExecuted`) checks this.
  - If it fails, group 4 overrides `PrepareResultColumns` with `sp_describe_first_result_set` (names from its `name`
    column, an empty string for an unnamed column), and records the change in its report.
- **Line numbers.** `SqlColumnCheck.LineOf` also reads the line from an exception whose type is named `SqlException`
  through its `LineNumber` property, by reflection, as it does for `PostgresException.Position`. Karu sends the file
  text unchanged (`@name` is native T-SQL), so the line is the file's line.
- **Error numbers.** `ApiEndpoints.SqlErrorMessage` uses, when the exception's type is named `SqlException`, its `Number`
  property (by reflection: `Karu.Runtime` has no SqlClient reference) in place of `DbException.ErrorCode`. SqlClient's
  `ErrorCode` is the same HRESULT for every error. The text stays `Database query failed (error code <n>).` SQLite and
  PostgreSQL keep their output.
- **Unquoted aliases.** `SqlColumnCheck`'s case-folding hint is PostgreSQL's only. SQL Server keeps an alias's case, so
  no hint is needed.

### D12. Tests

| Project | What |
| --- | --- |
| `tests/Karu.Data.SqlServer.Tests` (no server) | `AlterDdlTests.cs` mirrors the PostgreSQL class test by test: the golden `alter_product`/`alter_customers`, statement order, renamed reference, review shape, same-name review, added columns, the enum default, the expressions of D3, the unique-only change, the summary-only change. It adds the held index and foreign key cases, the `GO` after every statement, and `string` ↔ `enum` restated. Goldens go in `golden/alter_*.sqlserver.sql`. `DdlTests` loses its refusal test. |
| same (server) | `AlterExecutionTests.cs` and `Migrations/AlterRoundTripTests.cs` mirror PostgreSQL's, plus the spec's SQL Server scenarios: indexed reference made required, value too long, datetime with an offset. Each script is applied with `MigrationRunner` and its rows are read back. The FK, index and `NOT NULL` state is checked in `sys.foreign_keys`, `sys.indexes` and `sys.columns`. |
| same (server) | The five `Compile Remove` "S3" lines go. A new `SharedSupport/Dialect.Sql.cs` gives the T-SQL seeds and literals that PostgreSQL's file gives. `ReadOnlySessionTestsSpecific.cs`, `SqlColumnCheckTestsSpecific.cs` and `SqlQueryServiceTestsSpecific.cs` mirror PostgreSQL's. `ReadOnlyLoginCheckTests.cs` covers D10 with four logins: `db_datareader` only (accepted), the application's own login (refused), a reader with `GRANT INSERT ON` one table (refused, naming it), and a reader with another default schema (refused). |
| `tests/Karu.Model.Tests` | `SqlTextTests` (brackets, `]]`, `GO` in each form and inside strings and comments, other dialects unchanged), `SqlServerRuleTests`, `DatasourcePlatformSchemaTests` (allowed keys), the fixtures of D8, and a `readOnlyConnectionEnv` on postgresql (KARU704). |
| `tests/Karu.Cli.Tests` | `SqlServerMigrationsAddTests`: the altered table is now written to every dialect folder, and `sqlserver/` holds `GO` lines. |
| `tests/Karu.Data.Providers.Tests` | `PlanAllTests` (D6 text) and `DataSourcesTests` (read-only variable unset, invalid, not read when `readOnlySession` is false). |
| `tests/Karu.Runtime.Tests` | `SqlServerSqlQueryApiTests.cs`, over a copy of `fixtures/sql-report` whose data source becomes sqlserver with a per-test variable and a reader login. Its `.sqlserver.sql` files are written into the copy, not into the shared fixture, which would otherwise warn KARU604 for other tests. It runs the shared `SqlQueryApiCases` and the spec's startup scenarios: exit 2 unset, exit 3 writer, secret kept, `error code 8134`. |

Test logins:
- `SqlServerTestLogin` (data tests) and `SqlServerLogin` (runtime tests) gain a reader: a second login whose user is in
  `db_datareader`, with the same default schema, dropped with the first.
- `TestDb` creates the reader only when a test opens a read-only session, through the provider's internal
  `Func<string?>` overload, so that the other tests pay nothing (F10: about 35 ms per login).

Every server test runs when `KARU_TEST_SQLSERVER` is set and is reported as skipped otherwise.

### D13. Documentation

- **`src/Karu.Runtime/README.md`**, in its SQL Server section:
  - the "Refused until later" list keeps only mapped entities and the size limits;
  - a new "Changing tables" paragraph: batches per statement, held indexes and keys, and the D5 limit with an example
    `ALTER TABLE ... ALTER COLUMN` to resize by hand;
  - a new "sql queries" paragraph: `readOnlyConnectionEnv`, and how to create the login (`CREATE LOGIN`, `CREATE USER
    ... WITH DEFAULT_SCHEMA`, `ALTER ROLE db_datareader ADD MEMBER`), what the startup check refuses, and that the
    variable's value is never logged;
  - the Q9 note: adding SQL Server to an application with migrations needs regenerated folders and recreated databases.
- **`docs/adr/0047-sql-server-provider.md`** gains a `## More Information` section at the end (the form ADR-0001
  uses), with one bullet:
  - `Amended 2026-12-17 with change add-sqlserver-migrations: sql queries on SQL Server run as a second login named by
    readOnlyConnectionEnv, checked at startup to hold no write permission, in a transaction that is rolled back (plan
    Q4).`
  - Its status stays as the owner sets it.

## Risks / Trade-offs

- [A converted value longer than the string's `max` fails on SQL Server but not on PostgreSQL] → Accepted: the spec says
  a value the new column cannot hold fails the script. Covered by the "Value too long" scenario and documented.
- [`max` changes alone are not migrated on SQL Server (D5)] → Documented, with the manual statement. Listed as an open
  question.
- [Trailing spaces: making a column unique fails on SQL Server when two live rows differ only in trailing spaces (Q6),
  while PostgreSQL accepts them] → The script fails and rolls back. A note goes next to the existing Q6 note in the
  README.
- [Statistics on altered columns] → Statistics that SQL Server creates automatically are dropped by `ALTER COLUMN`, and
  Karu creates none by hand, so none block the change. Held indexes cover the rest.
- [`sp_rename` prints a caution message] → It is an informational message (severity 10). SqlClient raises no exception
  for it.
- [The permission allow-list refuses an exotic but harmless permission] → The message names the permission, so the host
  can revoke it. Group 4 pins the accepted set with a `db_datareader` login.
- [The column check uses deprecated `SET FMTONLY`] → D11 names the fallback.
- [Parity hazards from the skill's list] → NULL order: the query compiler is unchanged by this change. Collation:
  `ALTER COLUMN` restates BIN2 (D2), checked through `sys.columns.collation_name` in a server test. Precision: decimal
  widening is exact. Time zone: `SWITCHOFFSET` to UTC, tested with a +01:00 value. Identifier case: names are
  lower-case.

## Migration Plan

Nothing changes for SQLite or PostgreSQL applications.

For a SQL Server application created under S2:
- run `karu migrations add` after a model change; the `sqlserver` script holds `GO` lines;
- review any `karu_review` placeholders as on the other dialects, then run `karu migrate`;
- to add `.sql` queries: create the reader login (README), set `readOnlyConnectionEnv` and its variable, and add a
  `<Query>.sqlserver.sql` file per query.

Rollback is the previous Karu build, which refuses the new key and `.sqlserver.sql` queries at load.

## Open Questions

None block the specs or the task split. These are decided above and listed for review:
1. A change of a string's `max` alone is not migrated on SQL Server (D5). The alternatives are recording `max` in the
   snapshot (a format change against Q8) or making non-unique strings `nvarchar(max)` (a change to S2's DDL).
2. The read-only permission allow-list (D10).
3. `string` ↔ `enum` restates the column on SQL Server only (D4).
4. KARU202 and KARU704 are reused for `readOnlyConnectionEnv`, with no new code (D7).
