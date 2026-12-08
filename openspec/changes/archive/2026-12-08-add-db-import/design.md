# Design: add-db-import

## Context

See proposal.md for the why, and [docs/design/karu-brownfield-plan.md](../../../docs/design/karu-brownfield-plan.md)
(decisions B7, B10, B11, B13; Design section 3; change C3) for the settled decisions. This design confirms them and
settles how they land in the code.

What the code does today:

- **Schema reader (C1).** `IDialectProvider.Introspector` (`src/Karu.Data/Dialect/Contracts.cs:170`) returns a
  `DatabaseSchema` (`src/Karu.Data/Schema/DatabaseSchema.cs`): `SchemaTable(Schema, Name, IsView, Columns, PrimaryKey,
  ForeignKeys, Indexes, Checks, HasTriggers)`, `SchemaColumn(Name, NativeType, Family, Length, Precision, Scale,
  Nullable, Default, IsIdentity, Collation)`. PostgreSQL reports `NativeType` through `format_type` (`integer`,
  `character(8)`, `character varying(40)`, `numeric(10,2)`, `timestamp without time zone`); a serial column is
  `IsIdentity` with a `nextval(` default. SQLite reports the declared text verbatim (`VARCHAR(40)`, `CHAR(8)`, empty
  for view expressions, family `Other`), reads only `main`, and marks a rowid `INTEGER PRIMARY KEY` as identity.
  `SchemaFilter(Schemas, Tables)` takes exact names only.
- **Mapped schema check (C1).** `MappedSchemaCheck` accepts `FieldType.Id`/`Ref`/`Int` only on family Integer
  (`FamilyFits`, `MappedSchemaCheck.cs:238`), requires the key column to be the single primary key or a single-column
  unique index (`CheckKey`), errors on a PostgreSQL `timestamp without time zone` column unless `type: timestamp` is
  declared, and compares a declared `type` with aliases (`char`/`bpchar` → `character`, `int4` → `integer`, ...).
- **Physical types.** `FieldDef.PhysicalType` holds the storage `type:` and is set only for mapped fields
  (`MetamodelBuilder.cs:431,447`). `FieldDef.IntegerWidth` reads `smallint`/`integer`/`int` as 16/32 bits, any other
  text as 64; the range check uses it on ids and references.
- **Formatter (ADR-0036).** `ModelFormatter.Format(text, ModelFileKind)` formats YAML text, keeps comments and key
  order, and has kinds `Application`, `Ui`, `Scenarios`, `Infrastructure` and `Storage` (`infra/storage/<f>.yaml`).
  It does not reorder keys, so the writer must emit them in the canonical order.
- **CLI.** `src/Karu.Cli/DbCommand.cs` exists since C1 and handles only `verify` ("db needs a subcommand: verify");
  `Program.cs` routes `db` to it. Tests run `Program.Run(args, stdout, stderr)` in process
  (`tests/Karu.Cli.Tests/DbVerifyCommandTests.cs`, collection `CliCollection`).
- **Projects.** `Karu.Data` references `Karu.Metamodel` but not `Karu.Model` (which owns YamlDotNet and the
  formatter). `Karu.Cli` references both. `tests/Karu.Data.Tests` references `Karu.Data` and `Karu.Model`.
- **Converter.** `PostgreSqlValueConverter.FromDb` (`src/Karu.Data.PostgreSql/PostgreSqlValueConverter.cs:49`) returns a
  string column as stored (line 60). Every read path (`RecordReader`, `RecordService`, `SnapshotReader`, `SavePipeline`,
  `WriteAudit`, scenario expectations) goes through `IDialectProvider.Values.FromDb`.

## Goals / Non-Goals

**Goals:**
- One command turns a schema into a model that builds, formats cleanly and passes `karu db verify` on that database.
- The importer is a pure function, golden-tested without a database, and its output is deterministic.
- `char(n)` values read the same on PostgreSQL as on SQLite.

**Non-Goals:**
- Guessing intent: no singular/plural, no prefix stripping, no soft-delete detection (`is_deleted` stays a `bool`
  field), no enums from check constraints, no value objects, no permissions, no UI file. The user edits the output.
- Re-importing into an edited feature (merge). `--force` replaces both files.
- uuid, string and composite keys (C4, C5), several schemas per run, SQL Server.

## Decisions

### D1. Settled decisions, confirmed

B7 (`platformSchema` written by import; its value amended to `karu_platform`, D9), B10 (names), B11 (complete mapping) and B13 (`char(n)` trimming on
PostgreSQL, no setting) are applied as written in the brownfield plan, with the CLI shape and the "one schema per run,
no prefix stripping" rule of the C3 prompt. Three places where the settled text cannot hold literally are recorded as
decisions, reviewed and agreed on 8 December 2026: D5 (no id `type` on SQLite), D6 (tables left out instead of
read-only) and D13 (what "matching the sample" compares). Two settled points were amended in the same review:
`--feature` is required (D3) and the platform schema written is `karu_platform` (D9); the brownfield plan, its C3
prompt and ADR-0043 were updated to match.

### D2. Where the code lives

| Piece | File | Notes |
| --- | --- | --- |
| Importer | `src/Karu.Data/Import/ModelImporter.cs` | `public static ImportResult Import(DatabaseSchema schema, ImportOptions options)`. Pure: no I/O, no clock, no environment |
| Records | `src/Karu.Data/Import/ImportModel.cs` | `ImportOptions(string Feature, string Dialect, string? Schema, IReadOnlyList<string> TableGlobs)`; `ImportResult(string AppText, string StorageText, IReadOnlyList<string> Entities, IReadOnlyList<ImportDiagnostic> Diagnostics)`; `ImportDiagnostic(ImportSeverity Severity, string Table, string? Column, string Message)` with `ToString()` = `warning: Orders.CustomerID: <message>` (column part omitted when null); `ImportSeverity { Warning, Note }` |
| Names | `src/Karu.Data/Import/ImportNames.cs` | word splitting, PascalCase, camelCase, reference stripping, suffixing (D3) |
| Type table | `src/Karu.Data/Import/ImportTypes.cs` | per-dialect table (D4) |
| YAML writer | `src/Karu.Data/Import/ImportYaml.cs` | emits both files in the model style (D8) |
| Manifest and data source edits | `src/Karu.Model/Format/ModelEdits.cs` | `AddFeature(string appYaml, string feature)`, `AddPlatformSchema(string datasourcesYaml, string dataSource, string schema)` (D9) |
| Command | `src/Karu.Cli/DbImportCommand.cs` | `Run(string[] args, TextWriter stdout, TextWriter stderr, Func<string, string?>? env = null)` (D10) |
| Dispatch | `src/Karu.Cli/DbCommand.cs` | `import` → `DbImportCommand.Run`; the unknown-subcommand message names `verify` and `import`; `UsageError` made `internal` and shared |
| Usage | `src/Karu.Cli/Program.cs` | one `db import` line and one footnote line in `Usage` |
| `char(n)` | `src/Karu.Metamodel/FieldDef.cs`, `src/Karu.Data.PostgreSql/PostgreSqlValueConverter.cs` | D11 |

The C3 prompt says "a new `src/Karu.Cli/DbCommand.cs`". That file already exists (C1, `db verify`), so the import goes in
a new `DbImportCommand.cs` beside it and `DbCommand.cs` only dispatches.

`ModelImporter` cannot call `ModelFormatter` (`Karu.Data` does not reference `Karu.Model`, and adding that reference
would invert the layers). It therefore writes text that is already in the model style, and the command passes each
generated file through `ModelFormatter.Format` with kind `Application` (feature file) and `Storage` (storage file) as a
safety net. The importer's tests assert that formatting their output changes nothing, so the net never rewrites.

Import findings are command output, not model diagnostics: they have no KARU code, because they describe the database,
not a model file position.

### D3. Names (B10)

- **Words.** A name splits into words at every character that is not an ASCII letter or digit (`_`, `-`, space,
  `$`, non-ASCII), at a lowercase-or-digit to uppercase change (`orderDate` → `order`, `Date`), and before the last
  capital of an uppercase run followed by a lowercase letter (`HTTPStatus` → `HTTP`, `Status`). Digits stay with the
  word before them.
- **Entity** = every word with its first letter upper-cased and the rest lower-cased, joined (`order_items` →
  `OrderItems`, `Customers` → `Customers`, `ORDERS` → `Orders`). **Field** = the same with the first word all
  lower-case (`CompanyName` → `companyName`, `unit_price` → `unitPrice`, `CustomerID` → `customerId`).
- **Leading digit or empty.** A name that would start with a digit gets the prefix `Table` (entity) or `column`
  (field), and a name with no letter or digit left becomes `Table`/`column`; each with a warning.
- **References.** The column loses a trailing `_id` in any letter case, else a trailing `ID` or `Id` that follows a
  lowercase letter or a digit (`CustomerID`, `customerId`, `category_id`); then it is camel-cased. A lowercase `id` with
  no underscore (`paid`) is not stripped. If nothing is left, the full column name is used.
- **Reserved field names.** `id` and `deletedAt` (KARU304, KARU307) are treated as taken.
- **Collisions.** Entities are named in table order (D8), fields in column order. A name equal (ordinal) to one already
  taken in the same scope gets the smallest free suffix from 2 (`OrderItems2`, `id2`) and a warning naming both
  sources.
- **Feature.** `--feature` is required (amended: a default from the schema name gives `public` or `main`, which end up
  in API routes). It must match the feature folder pattern `^[a-z][a-z0-9]*(-[a-z0-9]+)*$` (exit 2 otherwise).

### D4. Type table per dialect

Columns map by `SchemaColumn.Family`, refined by the native type. Anything not listed goes to `ignore:` with a warning
that names the column and its native type.

| Family | PostgreSQL | SQLite |
| --- | --- | --- |
| Integer | `int` | `int` |
| Decimal with precision 1–28 | `decimal`, `precision`, `scale` | `decimal`, `precision`, `scale` |
| Decimal without precision (`numeric`, `money`) or above 28 | ignored | `decimal` with the model default (15, 2), warning |
| Real | ignored (the check refuses decimal on float columns) | `decimal` with the model default, warning that the column holds floating-point values |
| Text | `string`, `max` = length when the type has one | `string`, `max` = length when declared |
| Boolean | `bool` | `bool` |
| Date | `date` | `date` |
| DateTime | `datetime`; `timestamp without time zone` adds `type: timestamp` | `datetime` |
| Uuid, Binary, Json, Other | ignored | ignored (including view expression columns with no declared type) |

- **SQLite type names (amended during apply after review).** SQLite classifies a declared type by affinity, so
  `DATETIME2`, `TIME` or `POINT` get numeric or integer affinity while the column keeps text, and a read as `decimal`
  or `int` fails. On SQLite the Integer row applies only to integer type names (`INT`, `INTEGER`, `TINYINT`,
  `SMALLINT`, `MEDIUMINT`, `BIGINT`, `UNSIGNED BIG INT`, `INT2`, `INT4`, `INT8`) and the Decimal rows only to
  `NUMERIC`, `DECIMAL`, `NUMBER` and `MONEY`; every other declared type is ignored with the unsupported-type warning.
  The same rule picks integer keys, view ids and references. The schema reader keeps its affinity families.
- **`bigint` (amended during apply after review).** A PostgreSQL `bigint`/`int8` column that is not a key or reference
  becomes `int` with a warning: the model's `int` is 32 bits, so a larger value fails to read.
- **Required** = `NOT NULL`, no default, not identity. Optional otherwise. The rule matches `MappedSchemaCheck`
  (an optional field on a `NOT NULL` column needs a default).
- **Unique** = a unique index without predicate whose only column is this non-key column.
- An ignored `NOT NULL` column without default and not identity makes the entity read-only, with a warning (creates
  would fail, and the check does not report ignored columns).
- A column whose name fails `Naming.MappedNameProblem` (spaces, more than 63 bytes, `karu_` prefix) cannot be listed,
  not even in `ignore`; it is left unlisted with a warning, and makes the entity read-only under the same `NOT NULL`
  rule. A table with such a name is left out with a warning. Tables named `karu_*` (platform tables in the same SQLite
  file or schema) are left out with a note.
- Default expressions and check constraints are not carried over.

### D5. Keys

Decided per table, in this order:

1. **View.** Read-only; the id is its first column of family Integer, with a warning asking to confirm that it
   identifies one row. No integer column: left out with a warning.
2. **One primary key column of family Integer.** The default id with `id.column`. `generate: identity` when the column
   is identity (identity, serial, rowid); `generate: default` when its default calls a function (`nextval(...)`, an
   expression such as `(random() * 1000)::bigint`; amended during apply after review: a constant default such as
   `DEFAULT 0` would give every created row the same key, so it counts as no default); otherwise the entity is
   read-only with a warning that add-record-keys will make assigned integer keys writable.
3. **One primary key column of another family, or several primary key columns.** Left out (D6).
4. **No primary key.** A unique index without predicate on one `NOT NULL` integer column (first by index name, ordinal)
   becomes the id of a read-only entity, with a warning. Otherwise left out (D6).

Read-only entries carry no `generate` (it is not used, as on the sample's `Employee`).

**Physical type of the id (agreed 8 December 2026).** On PostgreSQL the id always carries the native type (`smallint`,
`integer`, `bigint`); references carry theirs too, so the range check of C1 applies. On SQLite the id and references
carry no `type`: SQLite integer columns hold 64-bit values whatever their declaration, and `type: INTEGER` would make
`FieldDef.IntegerWidth` apply a 32-bit range check to a rowid. Rejected: writing the declared type on SQLite too (the
literal reading of the prompt), for that reason.

### D6. Tables the current model cannot map (agreed 8 December 2026)

The prompt says that uuid or string keys, composite keys and tables without a primary key make the table `readOnly`
with a warning. A read-only mapped entity still has the platform `id` field, a 64-bit integer: `MappedSchemaCheck`
refuses it on a non-integer column (`FamilyFits`), `CheckKey` refuses a key column that is neither the primary key nor
covered by a unique index, and the engine reads ids as `long`. Such an entry would build, but `karu db verify` would
exit 1 and the runtime would refuse to start (exit 3), which the C3 review focus forbids ("tables made writable without
a usable key"; generated YAML that fails `karu validate`).

Decision: these tables are **left out** of both files, each with a warning naming the table and the change that will
map it: `add-record-keys` (uuid or string key), `add-composite-keys` (composite key), or "no column identifies one row"
(no key). A table without a primary key but with a single integer unique index is still imported read-only (D5, rule
4), which is as much of "no primary key → readOnly" as the model can express today. Foreign keys pointing at a
left-out table become plain fields (D7). C4 (group "import, uuid and string fixture tables") and C5 turn them into
entities.

Rejected: writing the read-only entries anyway (they break startup); writing them as YAML comments (they rot, and the
formatter would have to keep them in a fixed place); relaxing the check for read-only entities (the engine still cannot
read the key).

### D7. References

A foreign key becomes a reference when it has one column, its target table is imported (selected, not left out, same
schema) and its target column is the target entity's id column. The field is the stripped column name (D3), short form
`Target` or `Target?` (required rule of D4), and its storage entry is the column name, or `{ column, type }` on
PostgreSQL. Otherwise each column of the foreign key stays a plain field with a warning: "target `X` is not imported",
"targets column `c`, not the key of `X`", or "has N columns". When one column carries two qualifying foreign keys, the
first by (target table, name) wins and the other gets a warning. A foreign key on the id column itself is not a
reference. Self-references are references.

### D8. Generated files and order

- **Order.** Tables and views in ordinal order of name (`StringComparer.Ordinal`), fields in column order as read,
  diagnostics grouped by table in that order, then by column order, then in the order the rules run. Left-out tables
  produce diagnostics only.
- **Application file.** `entities:` only. Each entity is `Name:` with `fields:`; entities are separated by one blank
  line, as in the samples. A field is short (`int`, `string?`, `Customers`) when it has no extra key; otherwise a flow
  map with keys in the order `type, required, unique, max, precision, scale`
  (`{ type: string, required: true, unique: true, max: 60 }`). An entity whose only column is its key is `Name:` with `fields: {}` (amended during apply, approved by the decision-maker: `Name: {}` fails the build with KARU202, missing `fields`).
- **Storage file.** `dialect` (the data source's), then `entities:`. Each entry holds, in this order, `mode: mapped`,
  `schema` (only with `--schema`), `table`, `id` (flow map `column, generate, type`), `columns` (one line per field:
  the column name, or `{ column, type }`), `ignore` (flow list in column order), `readOnly: true`. No `delete`,
  `softDelete` or `owner` keys: deletes stay disabled (the C1 default) until the user chooses.
- **Quoting.** Plain scalars except where YAML 1.2 needs quotes (`true`, `false`, `null`, `~`, numbers); a mapped name
  cannot start with a digit, so table and column names are almost always plain.
- **`char(n)`** columns carry `type:` with the native text (`character(8)` on PostgreSQL, `CHAR(8)` on SQLite), so B13
  applies when the storage file is later run on PostgreSQL. PostgreSQL `timestamp without time zone` columns carry
  `type: timestamp`, the exact text the converter and the check expect.

### D9. Edits to `app.yaml` and `infra/datasources.yaml`

`ModelEdits` parses with YamlDotNet only to find positions, then splices text, so comments and every other line stay.

- `AddFeature`: a flow `features: [a]` becomes `[a, f]` (`[]` becomes `[f]`); a block list gains `- f` after its last
  item at the same indent. A listed feature is left alone.
- `AddPlatformSchema`: on the named entry, a flow map gains `, platformSchema: <schema>` before `}`; a block map gains a
  `platformSchema: <schema>` line at the entry's key indent. An entry that is SQLite or already has `platformSchema`
  is left alone. The schema written is `karu_platform` (B7 as amended): `karu` collides with a database role named
  `karu`, because the default search_path `"$user", public` resolves to it and ADR-0043's guard then refuses startup.
  Rejected: `karu` (the original B7 value, for that reason).

Both results go through `ModelFormatter.Format` (`Application`, `Infrastructure`). Both functions are pure and unit
tested in `tests/Karu.Model.Tests/ModelEditsTests.cs`.

### D10. Command flow

1. Parse options. Usage errors exit 2: no folder, no `--datasource`, no `--feature`, unknown option, repeated
   `--datasource`, `--schema` or `--feature`, an invalid `--feature`.
2. Build the folder's model (`MetamodelBuilder.Build(root, DataSources.Known)`); errors are printed to stderr, exit 1.
3. `DataSources.Select(model, root, name, null, env)`; its errors exit 1 (an undeclared name lists the declared ones),
   as in `db verify`. `--schema` on SQLite exits 2 ("SQLite has no schemas"). A missing SQLite file exits 1 without
   creating it (as `db verify`).
4. Refuse existing files now (step 8 rule), before connecting.
5. Open with `MigrationStatus.TryOpen` and read `Introspector.Read(connection, new SchemaFilter(schema, null))`. Open
   failure: `Data source '<name>' cannot be reached.`; read failure: `The schema could not be read from data source
   '<name>'.`; exit 1. Driver messages are never printed.
6. Run `ModelImporter.Import`. Each glob that matched nothing is a
   warning; no entity at all exits 1 with `no table or view was selected from data source '<name>'`.
7. Format the two files; edit `app.yaml` and `infra/datasources.yaml` (D9).
8. Unless `--force`: when `features/<f>/<f>.app.yaml` or `infra/storage/<f>.yaml` exists, exit 1 with `<path> already
   exists; use --force to overwrite it` (each path, `/`-separated, relative to the folder).
9. Copy `app.yaml`, `features/`, `infra/` and `themes/` to `Path.GetTempPath()/karu-import-<guid>` (as
   `FormatCommand.Difference` does), write the four texts there, `ModelLoader.Load` and `MetamodelBuilder.Build` it.
   Errors are printed with their file paths relative to the model and exit 1; the copy is deleted in `finally`.
10. Print the import diagnostics to stdout, one per line in D8 order. With `--dry-run`, print each changed file as
    `--- <relative path>` followed by its full text (feature file, storage file, then `app.yaml` and
    `infra/datasources.yaml` when changed) and stop. Otherwise write the files (directories created) and print
    `wrote <relative path>` per file, then `imported <n> of <m> tables and views into feature <f>`.

Exit codes: 0 success (warnings allowed), 1 database, model, build or refusal problem, 2 usage.

### D11. `char(n)` trimming (B13)

`FieldDef` gains `[JsonIgnore] public bool FixedLength`, derived from `PhysicalType` like `IntegerWidth`: true when it
matches `^\s*(char|character)\s*\(\s*\d+\s*\)\s*$`, case-insensitive. `character varying(n)`, `varchar(n)`, bare
`char` and `bpchar` are false. The metamodel thus selects the fields: only mapped fields carry a `PhysicalType`, so
managed entities never trim, and the metamodel JSON is unchanged. `PostgreSqlValueConverter.FromDb` returns
`s.TrimEnd(' ')` for `FieldType.String` when `field.FixedLength`; `ToDb`, `ToQueryParameter` and the SQLite converter
are unchanged.

Parity on PostgreSQL, each with a test in group 5: an equality filter binds a `text` parameter, and `bpchar = text`
compares after PostgreSQL drops the padding, so `customerCode eq BLAUS` matches; text matching uses
`translate(col, ...)`, whose `bpchar` → `text` cast also drops padding; sorting `bpchar` ignores trailing spaces;
display text, reference snapshots, audit values and scenario expectations all read through `FromDb`. Named SQL queries
(`SqlValues`) convert only dates and keep padding; that stays out of scope and is documented.

A storage file whose `dialect` is `sqlite` but runs on PostgreSQL would also trim a `char(n)` declaration. That is the
declared meaning of the type, so it is accepted.

### D12. Sample and fixtures

Both fixtures gain `"CustomerCode" char(8)` (nullable, after `"RowVersion"`) on `"Customers"`, with `ALFKI`, `ANATR`,
`AROUT` and `BERGS` in the inserts, so PostgreSQL stores them padded. The sample gains `customerCode: { type: string,
max: 8 }` as the last field of `Customer` and `customerCode: { column: CustomerCode, type: char(8) }` in its storage
entry; the storage file's `dialect: postgresql` means SQLite does not compare the type. Tests that pin Customer JSON or
columns are updated in the same group (`tests/shared/MappedBehaviourScenarios.cs` lines with `"companyName"`, and any
other hit of `grep -rn "contactName\|CustomerCode\|RowVersion" tests web/e2e`). The `samples/legacy-orders/README.md`
table names the column.

### D13. What "matching the committed sample" means (agreed 8 December 2026)

The prompt asks the fixture import to match "the committed sample mapping apart from labels". The model has no labels,
and B10 rules out the sample's hand-chosen names (`Customer` for `Customers`, `name` for `product_name`), its value
object `place`, its soft-delete columns and its `ignore: [RowVersion]`. The golden test therefore compares the
**physical** mapping, entity by entity on the same table:

- every table and view of the sample is imported, with the same id column;
- every column the sample lists (field, reference, value-object part, soft-delete column, ignore) is listed or ignored
  in the import, and every sample reference column is an import reference to the same table;
- `karu validate` and `karu db verify` report no errors on the fixture database.

Known differences are asserted as such, so a change in either side is noticed: `RowVersion` becomes `rowVersion: int?`;
`City`/`Country` are two string fields; `is_deleted` and `CancelledAt` are fields; `Employees` is writable (identity);
on SQLite `unit_price REAL` is `decimal` with the default precision and `product_sales.units_sold` (no declared type) is
ignored. The generated files themselves are committed goldens.

### D14. Tests

- **Group 1/2, pure** (`tests/Karu.Data.Tests/Import/`): `ImportNamesTests` (table-driven), `ImportTypesTests` (both
  dialects), `ModelImporterTests` over hand-built `DatabaseSchema` values, with goldens in
  `tests/Karu.Data.Tests/Import/golden/<case>/{app.yaml,storage.yaml,diagnostics.txt}`; each golden is also checked to
  be a fixed point of `ModelFormatter.Format` and to build with `MetamodelBuilder` in a temp folder.
- **Group 3, command** (`tests/Karu.Cli.Tests/DbImportCommandTests.cs`): a small SQLite database built in the test,
  usage errors, refusal, `--force`, `--dry-run` leaving the folder byte-identical, build failure writing nothing, the
  unreachable PostgreSQL data source with a password in the connection string, `ModelEdits` effects.
- **Group 4, fixtures** (`tests/Karu.Cli.Tests/DbImportFixtureTests.cs`): goldens in
  `tests/Karu.Cli.Tests/golden/db-import/{sqlite,postgresql}/`, D13 comparison, `validate`, `fmt --check` and
  `db verify` on the result, and a second import being byte-identical. PostgreSQL uses `[PostgresFact]` and `PgSchema`
  of Karu.Cli.Tests, passes `--schema <PgSchema.Name>`, and replaces that name with `TEST_SCHEMA` before comparing.
- **Group 5, `char(n)`**: `ValueConverterTests` (`FixedLength` true/false cases, trim only for String),
  `tests/Karu.Metamodel.Tests` (`FixedLength` derivation), shared mapped behaviour (create, read, filter on
  `customerCode`) on both providers, a managed-entity PostgreSQL read keeping trailing spaces.

### D15. ADR-0044 and the Phase 5 line

ADR-0044 is written with this proposal as Proposed (`docs/adr/0044-generate-the-model-from-an-existing-database.md`,
row in `docs/adr/README.md`). The Phase 5 plan's out-of-scope `scaffold` entry gets a pointer to it in the same commit.
The ADR is accepted in the proposal pull request before apply.

## Risks / Trade-offs

- [Generated model fails to build or differs between runs] → build on a temporary copy before writing; ordinal ordering;
  goldens on both dialects; byte-identical second run.
- [A user imports into a feature they have edited] → refused without `--force`; the docs say to commit first.
- [A database role named `karu_platform`] → the same search-path collision is possible but unlikely; C2's guard
  refuses it at startup with its message, and the guide says to rename the schema. Tests that start the runtime set
  their own platform schema in their copy.
- [Tables silently missing from the model] → each left-out table is a warning on every run, and the summary line says
  `n of m`.
- [Trimming hides meaningful trailing spaces] → only `char(n)`, where PostgreSQL itself treats them as insignificant.
- [Large schemas] → one pass over the schema, no per-table catalog query; the build check runs once.

## Migration Plan

Nothing to migrate: no model format, snapshot, script or golden changes. `samples/legacy-orders` gains one nullable
column; developers rebuild its SQLite database and reload the PostgreSQL fixture (both are rebuilt from the fixture
scripts already).

## Open Questions

- None.
