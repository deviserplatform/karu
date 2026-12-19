# Design: add-sqlserver-existing-databases

## Context

See proposal.md for the motivation. This is S4 of `docs/design/karu-sqlserver-plan.md`. The plan's Design 4, decisions
Q5, Q8 and Q9, and spike findings F2, F3, F6 and F11 are the specification. The decisions below confirm them and settle
what the plan leaves open; they do not reopen them. The user settled these points in the propose request:
- `dialect: sqlserver` takes PostgreSQL's keys and rules.
- A new dialect member reads the statement's own row count.
- Mapped columns get no `COLLATE`.
- `fixtures/sqlserver.sql` has the same schema as the other two fixtures.
- Trigger, rowversion and computed-column tests use a separate fixture.
- `karu test` stays on SQLite.
- The S2 refusal is removed.
- ADR-0048 is written as Proposed.

What already exists, so this change does not build it again:
- **Write builder.** `SqlServerWriteBuilder` (S2) handles mapped tables already. It quotes schema-qualified names, uses
  custom key columns, and handles uuid, string and composite keys. Inserts return keys through
  `OUTPUT INSERTED ... INTO @k`, which works on tables with triggers (F2). Update, soft and hard delete, and
  `KeyExists` are present. Only sequences throw.
- **Shared scenarios.** `tests/shared/` (S1) holds every mapped, record-key and composite-key scenario once. The SQL
  Server test project leaves out 13 shared files with `Compile Remove` lines tagged
  `S4 add-sqlserver-existing-databases`. The PostgreSQL and SQLite projects each supply `SharedSupport/Dialect.Mapped.cs`
  and thin wrapper classes.
- **Batches.** `IMigrationSessionSql.Batches` (S2) splits a script on `GO` lines. Its default is one batch.
- **Text matching.** `KataDialect.SqlServer` already compiles text matching with `TRANSLATE` and `[` escaped (S2). That
  holds for mapped columns too.
- **Unique pre-check.** `SavePipeline.CheckUnique` already runs a query pre-check for mapped unique fields, whatever the
  dialect.
- **Where the code assumes two dialects** (seam map from the planning inventory):
  - `StorageRules.cs:102-104` raises KARU727, and lines 123 and 147 hold the messages that say "needs PostgreSQL".
  - `DatasourceRules.cs:111` gives the KARU726 condition for `postgresql` only.
  - `ImportTypes.Map` has `pg = dialect switch { PostgreSql => true, Sqlite => false, _ => throw }`, and
    `ModelImporter.cs:42` throws for any other dialect.
  - `MappedSchemaCheck.cs:48` has `postgres = dialect == "postgresql"`, which drives name case, schemas, strict
    families, uuid columns, aliases, the timestamp rule and sequences.
  - `SqlServerProvider` has no `Introspector` (the default throws).
  - `SqlServerValueConverter` knows no physical type. It does not trim `char(n)`, rejects a `byte`, and rejects an
    Unspecified `DateTime`.
  - `SqlServerDdlGenerator.RenderMappedCreateTable` throws.

## Goals / Non-Goals

**Goals:**
- Existing SQL Server tables can be mapped, checked, imported, read and written with PostgreSQL's rules.
- One per-dialect lookup replaces each two-way branch. The values for SQLite and PostgreSQL reproduce today's behaviour
  exactly (Q8).
- Writes are correct on tables with triggers (F3).

**Non-Goals:**
- No change to the sample model. Its README's SQL Server section is S5's.
- `karu test` on SQL Server.
- Altering mapped tables.
- Detecting a mapped column's collation.
- Generated-column detection on PostgreSQL or SQLite.
- `time`, `xml`, `sql_variant`, spatial and binary SQL Server columns. They are ignored on import with a warning, as
  unsupported types are today.
- Public docs (`README.md`, `docs/guide/`), which change in S5.

## Decisions

### D1. Storage rules: PostgreSQL's keys, refused only next to SQLite; KARU727 retired (group 1)

`schema` and `generate.sequence` are already refused only when a SQLite data source is declared (`hasSqlite`). The rule
stays, and the two messages change:
- "SQLite has no schemas; 'schema' needs PostgreSQL or SQL Server data sources only"
- "sequences need PostgreSQL or SQL Server; a SQLite data source is declared"

The CLI usage message for `--schema` on SQLite (`DbImportCommand`) keeps its text.

**KARU727.** `CheckMapped` loses the `sqlServerSources` parameter and the KARU727 branch. After S3, mapped entities were
KARU727's only use, so the constant `Codes.NotYetOnDialect` is deleted. A comment in its place says "KARU727 (... on sqlserver yet) is
retired. Do not reuse it.", as `Codes.cs:219` does for KARU605.

**KARU726.** It applies to `postgresql` and `sqlserver` data sources. The condition changes, and the comment at
`DatasourceRules.cs:111` is removed. The message text is unchanged; it names no data source, and the warning is located
at the data source's key (amended during apply, approved by the decision-maker). The doc comment in `Codes.cs` names
both dialects.

**Fixture.** `tests/Karu.Model.Tests/fixtures/sqlserver-mapped-entity-refused/` is renamed to
`sqlserver-mapped-entity`. Its `expected.txt` becomes the one KARU726 warning line, at the data source.

Rejected: keeping KARU727 for future use. Codes are cheap, and an unused constant invites a stale refusal.

### D2. The sample model stays; tests use a SQL Server form of its storage file (groups 3, 6, 7; please review)

`samples/legacy-orders/infra/storage/sales.yaml` says `dialect: postgresql`. The check compares declared types only
when the storage dialect equals the data source's (`MappedSchemaCheck.Declared`). On SQL Server, the sample's
`type: timestamp` therefore does not count, and D5 makes the check refuse the three `datetime2` columns. That is the
same rule PostgreSQL applies to a SQLite-dialect file.

The user settled that the sample model does not change. Tests therefore run the sample on SQL Server with a **SQL Server
form** of the storage file. It is the committed text with exactly two replacements:
- `dialect: postgresql` becomes `dialect: sqlserver`;
- `type: timestamp` becomes `type: datetime2`, three times.

The other declarations (`smallint`, `char(8)`) are valid SQL Server types and stay. A test asserts both replacement
counts, so a later edit of the sample fails loudly.

The form is applied in two ways:
- `MappedBehaviourScenarios` (shared) gains an optional storage edit. With an edit, the scenario copies the sample to a
  temporary folder, applies the edit to `infra/storage/sales.yaml`, builds the model from the copy, and deletes the copy
  afterwards. Without an edit it behaves as today, so SQLite and PostgreSQL are unchanged.
- The CLI and runtime tests copy the sample themselves.

A spec scenario ("Unchanged sample on SQL Server") pins the refusal of the unchanged sample.

Rejected: changing the sample to `dialect: sqlserver`, which the user ruled out and which would break the PostgreSQL
`timestamp` declarations. Rejected: making the SQL Server converter read PostgreSQL's `timestamp` as "no time zone",
because on SQL Server `timestamp` means `rowversion` (ADR-0048).

### D3. The fixtures (group 2)

**`samples/legacy-orders/fixtures/sqlserver.sql`** has the same tables, columns, keys, view and rows as `postgresql.sql`,
in SQL Server types:

| PostgreSQL | SQL Server |
| --- | --- |
| `smallint`/`integer`/`bigint ... GENERATED BY DEFAULT AS IDENTITY` | the same width `IDENTITY(1,1)` |
| `serial` | `int IDENTITY(1,1)` |
| `varchar(n) COLLATE "C"` | `varchar(n) COLLATE Latin1_General_100_BIN2` (D9: the legacy database's own choice, mirroring `COLLATE "C"`) |
| `text COLLATE "C"` | `varchar(max) COLLATE Latin1_General_100_BIN2` |
| `char(8)` | `char(8)` |
| `numeric(10,2)` | `decimal(10,2)` |
| `boolean NOT NULL DEFAULT false` | `bit NOT NULL DEFAULT 0` |
| `timestamp` | `datetime2(3)` |
| `date` | `date` |
| `uuid DEFAULT gen_random_uuid()` | `uniqueidentifier DEFAULT NEWID()` |
| `"Customers"."RowVersion" integer NOT NULL DEFAULT 1` | `int NOT NULL DEFAULT 1` (same schema, not a rowversion) |

Other details:
- Mixed-case names are quoted with brackets (`[Customers]`), not double quotes. The script therefore also runs in
  tools that leave `QUOTED_IDENTIFIER` off, such as `sqlcmd` without `-I`.
- `CREATE VIEW` starts its own batch: a `GO` line before and after it (F9).
- Identity rows are inserted without ids in the same order, so ids start at 1.
- The three shipper uuids and the territory keys are the same literals.
- There is no schema prefix: the test login's default schema decides where the tables land.

**`tests/Karu.Data.SqlServer.Tests/fixtures/sqlserver-legacy-extras.sql`** is the separate test fixture. It has no
model, and holds:
- `stock`: `stock_id int IDENTITY PRIMARY KEY`, `code nchar(4)`, `qty tinyint NOT NULL`, `price money`,
  `small_price smallmoney`, `note nvarchar(max)`, `ratio float`, `stamp datetime`, `minute smalldatetime`,
  `at datetimeoffset(3)`, `Version rowversion`, `Total AS (qty * price)`;
- `stock_audit` and a trigger `stock_touch AFTER INSERT, UPDATE, DELETE` on `stock`, without `SET NOCOUNT ON`, that
  inserts three rows into `stock_audit` per statement;
- `cities` with `name varchar(40) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL UNIQUE` and key `code varchar(10)` in
  the same case-insensitive collation;
- a sequence `stock_seq START WITH 100`, and a table `seq_items` whose key has no default.

The reader, check and write tests use it. Data tests that need a model build their entities in code, as the PostgreSQL
mapped tests do.

The sample README gains one sentence that names `fixtures/sqlserver.sql` next to the other two. How to run the sample
on SQL Server is S5's.

### D4. Schema reader and the generated flag (group 2)

**Neutral record.** `SchemaColumn` gains a last positional parameter, `bool IsGenerated = false`. Because it has a
default, the SQLite and PostgreSQL readers and existing tests compile unchanged and report false. PostgreSQL `GENERATED
ALWAYS AS` columns stay unflagged, which is today's behaviour (Non-Goals).

**`SqlServerSchemaIntrospector`** mirrors `PostgreSqlSchemaIntrospector` (five fixed SQL constants, then stitching):
- **Tables and views:** `sys.tables` and `sys.views` joined to `sys.schemas`. `HasTriggers` is true when an enabled
  `sys.triggers` row has that object as its parent.
- **Columns:** `sys.columns` joined to `sys.types` (`user_type_id`, falling back to the system type for alias types).
  - `is_identity` sets identity.
  - `is_computed = 1` or the type `timestamp` (rowversion) sets `IsGenerated`, and the native type is reported as
    `rowversion`.
  - `collation_name` and nullability come from the column.
  - The default is `sys.default_constraints.definition`, with the enclosing parentheses SQL Server adds removed for as
    long as the whole text is wrapped (`((0))` becomes `0`, `(newid())` becomes `newid()`).
- **Native type text:**
  - `char(n)`, `varchar(n)`, `nchar(n)`, `nvarchar(n)` with n in characters (`max_length / 2` for the n-types), and
    `(max)` for -1;
  - `decimal(p,s)` and `numeric(p,s)`;
  - `datetime2(s)`, `datetimeoffset(s)` and `time(s)`;
  - other types bare.

  `Length` is the character count, null for `max`. `Precision` and `Scale` apply to decimal, numeric, money (19,4) and
  smallmoney (10,4).
- **Keys and indexes:** `sys.key_constraints`, `sys.indexes` and `sys.index_columns`, with `filter_definition` as the
  index predicate. Foreign keys come from `sys.foreign_keys` and `sys.foreign_key_columns`, checks from
  `sys.check_constraints`, and sequences from `sys.sequences`.
- **Schema:** with no schema named, the reader uses `SCHEMA_NAME()`.
- **Binding:** SQL Server has no array parameters. Each requested schema is bound as its own parameter. Table names in
  `SchemaFilter.Tables` are matched in C#, case-insensitively (ordinal ignore-case, as D9 compares catalog names; amended
  during apply, approved by the decision-maker), after reading, so no name is ever concatenated into SQL.

**Type families:**

| Family | SQL Server types |
| --- | --- |
| Integer | `tinyint`, `smallint`, `int`, `bigint` |
| Decimal | `decimal`, `numeric`, `money`, `smallmoney` |
| Real | `float`, `real` |
| Text | `char`, `varchar`, `nchar`, `nvarchar`, `text`, `ntext` |
| Boolean | `bit` |
| Date | `date` |
| DateTime | `datetime`, `datetime2`, `smalldatetime`, `datetimeoffset` |
| Uuid | `uniqueidentifier` |
| Binary | `binary`, `varbinary`, `image`, `rowversion` |
| Other | the rest (`time`, `xml`, `sql_variant`, `hierarchyid`, `geography`, `geometry`) |

`SqlServerProvider` sets `Introspector`. Group 2 owns that line in wave 1.

**Per-dialect lookup.** The lookup that replaces the two-way branches is `src/Karu.Data/Schema/SchemaDialect.cs`, new
in group 2. It is a record with one static instance per dialect and `SchemaDialect.For(string)`, which throws for an
unknown name. Groups 3 and 4 consume it. Its members:

| Member | sqlite | postgresql | sqlserver |
| --- | --- | --- | --- |
| `Names` (catalog name comparer) | OrdinalIgnoreCase | Ordinal | OrdinalIgnoreCase |
| `HasSchemas` | no | yes | yes |
| `StrictFamilies` (decimal, bool, date, datetime must match exactly) | no | yes | yes |
| `UuidColumn` (what a uuid key needs) | `text` | `uuid` | `uniqueidentifier` |
| `NoZoneTypes` (date-time types that must be declared) | none | `timestamp without time zone` → declare `timestamp` | `datetime`, `datetime2`, `smalldatetime` → declare the native type |
| `DeclaresKeyTypes` (import writes the native type of keys and references) | no | yes | yes |
| `FixedText` (`char(n)` forms kept as `type:`) | `char`/`character` | `char`/`character` | `char`/`nchar` |
| `Aliases` (for comparing declared types) | none | today's map | `integer`→`int`, `numeric`→`decimal`, `timestamp`→`rowversion`, `double precision`→`float` |
| `Sequences` | no | yes | yes |

The table is data only. Loops and branching stay in the check and the importer. The group writes a test that pins the
`sqlite` and `postgresql` rows to today's literal values.

### D5. The mapped schema check (group 3)

`MappedSchemaCheck` replaces `postgres` with `SchemaDialect.For(dialect)`:
- names use `Names`;
- grouping by schema uses `HasSchemas`;
- `KeyColumn` uses `UuidColumn`;
- `FamilyFits` uses `StrictFamilies`; on SQL Server `money` is decimal and `bit` boolean through the family;
- `BaseType` uses the dialect's `Aliases`, and SQL Server's `(max)` is normalised as a size;
- `CheckSequence` uses `Sequences`, and reads the entity's schema or the default schema.

**Time zone.** The timestamp rule becomes the dialect's `NoZoneTypes` rule. The PostgreSQL message is unchanged, byte
for byte. The SQL Server message reads "`<Entity>`: `<Column>` of `<table>` is `<native>` and has no time zone; the
mapping must declare `type: <base>` in a storage file with `dialect: sqlserver`". `<base>` is `datetime2`, `datetime` or
`smalldatetime`.

**Generated columns** (new). These checks run on every dialect, but only SQL Server reports generated columns:
- A field, owner, key or soft-delete column of a writable entity on a generated column is an error: "`<Entity>`:
  `<Column>` of `<table>` is generated by the database and cannot be written; map it on a `readOnly` entity or list it
  in `ignore`".
- `CheckUnmapped` and the optional-field check skip generated columns.

Identity on SQL Server is `IsIdentity`. The `nextval(` default test stays PostgreSQL-only, through the dialect's
`Sequences` and its existing literal.

Tests are a new `tests/Karu.Data.SqlServer.Tests/MappedSchemaCheckTests.cs` mirroring the PostgreSQL file, and
`MappedKeyTypeCheckTests.cs`. They run over `sqlserver.sql` with the SQL Server storage form and over the extras
fixture. Messages are asserted exactly.

### D6. Import (group 4)

`ImportTypes` and `ModelImporter` take a `SchemaDialect` in place of the `pg` boolean. On SQL Server, `Map` follows
PostgreSQL's strict branch:
- `bigint` becomes `int` with the wide-integer warning;
- decimal without a precision from 1 to 28 is ignored;
- `float` and `real` are ignored with today's PostgreSQL message;
- text keeps `max` from `Length`, with no `max` for `(max)`;
- fixed text (`char(n)`, `nchar(n)`) keeps its native type as `type:`;
- the three date-time types without a time zone carry their native type (`datetime2(3)`);
- `datetimeoffset` carries none.

**Keys.** `KeyPhysicalType` returns the native integer type when `DeclaresKeyTypes` is set. `ModelImporter.cs:42`
accepts `sqlserver`.

**Generated columns.** These columns get no field. They go to `ignore:` with a **note**, using the existing `ImportSeverity.Note`. They do not count as required, so
they never make an entity read-only.

**Key defaults.** A key with a `NEXT VALUE FOR` default, or any other default, becomes `generate: default`. Only an
`IsIdentity` key becomes `identity`. The importer never writes `generate: sequence`, as on PostgreSQL.

**`DbImportCommand`.**
- It accepts `--schema` on SQL Server. Only SQLite is refused, and that message is unchanged.
- It adds `platformSchema: karu_platform` to a `sqlserver` data source as well. `karu_platform` is not a reserved SQL
  Server name.

**Server-free tests.** Import goldens for SQL Server are built from a hand-made `DatabaseSchema` in
`tests/Karu.Data.Tests/Import`, as the existing cases are (`legacy-orders-sqlserver`, `sqlserver-types`). The
SQLite and PostgreSQL goldens must not change.

### D7. The statement's own row count (group 5)

`IDialectProvider` gains a default member in `src/Karu.Data/Dialect/Contracts.cs`:

`int AffectedRows(DbConnection connection, CompiledSql statement, DbTransaction? transaction) =>
connection.Execute(statement.Sql, RecordReader.Params(statement), transaction);`

`SavePipeline` calls it at the four sites that read a count today:
- root update (`:258`);
- command update (`:641`);
- soft delete (`:343`);
- hard delete (`:350`).

SQLite and PostgreSQL inherit the default, so they send the same SQL and call the same Dapper method as before.
`SqlServerProvider` overrides it with `ExecuteScalar<int>(statement.Sql + ";\nSELECT @@ROWCOUNT;", ...)` (F3). The
suffix is added at execution, so the write builders and their goldens do not change.

The SQL Server override applies to managed tables too. Their writes take the same path, a DBA can add triggers to
Karu's tables, and the result is identical where no trigger exists. Rejected: branching on `entity.IsMapped` in
`SavePipeline`, which would add a second path for no gain. `AggregateWriter`'s child writes ignore the count today and
stay unchanged.

A unique or foreign key violation inside the statement must still raise. SqlClient raises the error token before the
`SELECT`. A test pins this: an update that breaks a unique index answers 422 `unique`, not 404.

### D8. Values, sequences, DDL and errors on SQL Server (group 5)

**`SqlServerValueConverter`:**
- **Integers:** `FromDb` accepts `byte` for int, id and reference values.
- **Fixed-length text:** string and string-key values are trimmed of trailing spaces when `field.FixedLength`, as on
  PostgreSQL.
- **No-time-zone columns:** `IsNoZone(physicalType)` is the base name in {`datetime`, `datetime2`, `smalldatetime`},
  case-insensitive with the size ignored. When it holds:
  - `ToDb` and `ToQueryParameter` return a small `SqlServerDateTimeParameter`, a Dapper
    `SqlMapper.ICustomQueryParameter` holding the UTC time with Kind Unspecified. It binds as `DbType.DateTime2` for
    `datetime2` and as `DbType.DateTime` for `datetime` and `smalldatetime` (F11).
  - `ToSoftDeleteDb` does the same for `entity.SoftDelete.PhysicalType`.
  - `FromDb` relabels an Unspecified `DateTime` as UTC.

  Otherwise datetime stays a `DateTimeOffset` at offset 0. PostgreSQL's `timestamp` is not in the set (D2).
- **Money:** `money` and `smallmoney` come back as `decimal`. `AtScale` keeps the field's scale, so a `money` column
  mapped with scale 4 keeps all four digits.

**`FieldDef`** (group 1, D10) supplies `tinyint` ranges and `nchar` fixed length.

**Sequences.** `SqlServerWriteBuilder` supports `KeyGeneration.Sequence`. The statement begins with
`DECLARE @seq_key bigint = NEXT VALUE FOR <quoted>;`, where `<quoted>` is the sequence name quoted per part with
brackets, like the table (`[Sales].[things_seq]`). The key column is then inserted as `@seq_key` through the usual
`OUTPUT ... INTO @k`. A sequence name cannot be a parameter in T-SQL. It is safe because the loader validates it as a
name (`StorageRules`) and every part is bracket-quoted with `]` doubled. The golden file is
`mapped_write_insert_sequence.sqlserver.sql`.

**DDL.** `SqlServerDdlGenerator.RenderMappedCreateTable` is used for test fixtures only and mirrors
`PostgreSqlDdlGenerator`'s:
- It starts with `IF SCHEMA_ID(N'<s>') IS NULL EXEC(N'CREATE SCHEMA [<s>]');` when the entity has a schema, with the
  name escaped as a literal and as an identifier.
- Declared physical types are used as given. Otherwise the type mapper's column type is used **without** `COLLATE`
  (Q5): a new `SqlServerTypeMapper.ColumnType(field, collate: false)` overload, so Karu tables keep their DDL
  byte-identical.
- Keys are `IDENTITY(1,1)` for identity, `DEFAULT NEWID()` for a uuid default, and a primary key over every key part.
- A flag soft delete is `bit NOT NULL DEFAULT 0`, and a timestamp soft delete is its declared type or
  `datetimeoffset(3)`, nullable.

The S2 test `A_mapped_entity_cannot_be_created_until_a_later_release` is replaced by golden DDL tests.

**`SqlServerErrorMapper`.** For a duplicate-key error (2627/2601) whose constraint is not a `ux_`/`pk_` name Karu
writes, it asks the catalog whether that constraint is the primary key of the entity's key column. The query joins
`sys.key_constraints` and `sys.index_columns`, runs on its own connection, and is cached per schema, table and
constraint, mirroring `PostgreSqlErrorMapper.IsPrimaryKeyOf`. The mapper therefore takes the connection factory in its
constructor, and group 5 owns `SqlServerProvider.cs` in wave 2. Foreign key violations on mapped tables follow
PostgreSQL's existing mapped behaviour (`409 referenced` on a hard delete).

### D9. Text comparison (ADR-0048; groups 5 and 7)

Nothing adds `COLLATE` for mapped columns. The compiled SQL is the shared `KataDialect.SqlServer` output, and the
mapped test DDL has no collation (D8).

**Parity hazards** for the cross-provider promise, each with its test:

| Hazard | Where it bites | Handling and test |
| --- | --- | --- |
| Case-insensitive collation | `eq`/`ne`/`in`, unique pre-check, key lookup | The legacy-orders SQL Server fixture uses BIN2, so the shared scenarios hold. `MappedTextComparisonTests` (group 5) pins the CI behaviour on the `cities` table: an `eq` filter matches `berlin`, the unique pre-check refuses `chai`, and a key read of `na-east` returns `NA-EAST`. These cases are documented, not prevented |
| Trailing spaces (F6) | equality and unique on every collation | A test on `cities`: `'Berlin '` is a duplicate of `'Berlin'` |
| Sort order | BIN2 sorts by UTF-16 code unit; CI collations sort linguistically | The shared sort scenarios hold on BIN2 (ASCII data). A `uniqueidentifier` key sorts in SQL Server's byte order, which S2 already documented |
| NULL ordering | none: SQL Server sorts NULL first like SQLite, and the compiler matches PostgreSQL (S2) | Covered by the shared `Sorts_agree_on_text_and_nulls` |
| Numeric precision | `money` 4 digits, `decimal(p,s)` | A round trip of `price money` = `12.3456` in the extras fixture |
| Time zones | `datetime2`, `datetime`, `smalldatetime` | D8 with the UTC round-trip scenarios. They write offsets other than zero (`+01:00`, `-05:00`) and read the raw column with a plain query, so a shift by any zone fails |
| Identifier case | catalog names compared case-insensitively on SQL Server | A check test maps `customers` against table `Customers`. It passes on SQL Server, as on SQLite |

**Where the database and in-memory text comparison can differ.** These are the list in ADR-0048 ("Where the database
and memory can differ"). Group 7 copies it to `src/Karu.Runtime/README.md` under the SQL Server section as "Existing
tables".

### D10. Integer ranges and fixed length in the metamodel (group 1)

`FieldDef.IntegerWidth` stays for its current callers. A new `FieldDef.IntegerRange`, a `(long Min, long Max)` tuple
(`[JsonIgnore]`), gives:
- (0, 255) for `tinyint`;
- the signed 16-bit range for `smallint`/`int2`;
- the signed 32-bit range for `integer`/`int`/`int4`;
- the `long` range otherwise.

`FieldRules` (both range checks, `:201` and `:260`) uses it. The `outOfRange` message and code are unchanged. The
`FixedLengthType` regex adds `nchar`. No existing model declares `tinyint` or `nchar`, so SQLite and PostgreSQL
behaviour is unchanged.

### D11. `karu test` stays on SQLite (group 7)

The SQLite mapped DDL ignores physical types. The scenario run checks the mapping against SQLite, so a
`dialect: sqlserver` storage file's declarations are not compared. No code change is expected. A CLI test runs
`karu test` on a copy of the sample with the SQL Server storage form and a `sqlserver` data source. If it fails, the
group fixes the cause in the scenario runner without opening a SQL Server connection.

### D12. Shared tests enabled on SQL Server (group 6)

Group 6 makes these changes in the SQL Server test project:
- It deletes the 13 `Compile Remove` lines tagged `S4`.
- It adds `SharedSupport/Dialect.Mapped.cs`:
  - `MappedReadTablesDdl` in SQL Server types, with BIN2 text;
  - `BoolLiteral` as `1`/`0`;
  - `MappedWriteSchema = "Sales"`;
  - `MappedStampDelete` with physical type `datetime2`;
  - `MappedWriteRow` with a `DateTime` value of Kind Unspecified.
- It adds wrappers mirroring the PostgreSQL project's:
  - `MappedBehaviourTests` and `MappedRecordTests`;
  - `RecordKey{Read,Write,Aggregate,Command}Tests`;
  - `CompositeKey{Read,Write,Aggregate}Tests`.
- It adds the `mapped_*.sqlserver.sql` golden files, generated once and then reviewed: they contain no `COLLATE`.

**`MappedBehaviourScenarios`.**
- It runs the fixture through `Provider.MigrationSession.Batches(script)` and executes each batch. The default is one
  batch, so SQLite and PostgreSQL behave as before.
- It gains the storage edit of D2.
- The SQL Server wrapper's `A_null_flag_counts_as_live` edit replaces the `bit NOT NULL DEFAULT 0` text.

**Inline `CREATE TABLE` text** in shared scenario files that is PostgreSQL/SQLite-only moves behind new `Dialect`
members, in a new partial file per project, never `#if`.

**Documented differences.** A shared scenario that fails on SQL Server only because of a difference ADR-0047 or
ADR-0048 documents is not weakened. Its SQL Server form goes into a `*Specific` class, with the documented assertion,
and the group's report names it. The project file's remaining `Compile Remove` lines all give a reason; none names a
later change.

**Decided during apply (approved by the decision-maker).** One SQL Server form in `RecordKeyTestsSpecific` has no
ADR-0047/0048 basis: a managed `nvarchar(n)` column counts UTF-16 units while Karu counts characters, so a string key or
field near its max that holds supplementary characters passes validation and the database refuses it (a 500). This has been
so since S2. The test pins today's behaviour; the fix (DDL or validation) is a follow-up for a later change.

## Risks / Trade-offs

- [The `ICustomQueryParameter` value reaches code that inspects parameter values (golden printers, the parameter
  counter)] → Group 5 runs the full SQL Server suite. The golden printer prints the wrapper's inner `DateTime` with
  `(DateTime2)`/`(DateTime)`. If Dapper's dictionary path does not honour the interface, the group binds a
  `DateTimeOffset` at offset 0 instead. That is correct but cannot use an index on the column, and the group reports
  it.
- [A shared scenario fails on SQL Server for an undocumented reason] → It is a bug for group 5 or 6 to fix in product
  code. Only an ADR-0047/0048 difference may move a test to `*Specific`.
- [Catalog names compared case-insensitively pass the check on a case-sensitive catalog, where the SQL then fails] →
  This is rare. It is noted in the README, and startup surfaces it on the first query.
- [Rows written by other applications in local time] → They are read as UTC (ADR-0048). This is documented.
- [Sequences on SQL Server go beyond the plan's Design 4 list] → They are included because the user settled "the same
  keys and rules as PostgreSQL". Listed for review.
- [Known PostgreSQL `lock_timeout` flake in full gates] → Rerun `ApprovalTransactionTests` and
  `ApprovalWriterGateApiTests` alone. Never widen the asserted range.

## Migration Plan

No data or schema migration, and no change to stored values on SQLite or PostgreSQL. Models that S2 refused with
KARU727 now load, and may get warning KARU726. Rollback is a revert of the branch.

## Open Questions

None that change the specs or tasks. The review items are listed in the proposal summary: D2 (sample storage form),
sequences on SQL Server, `datetimeoffset`, `smallmoney` and `nchar` beyond the plan's type list, the row count on
managed tables (D7), and the retirement of KARU727.
