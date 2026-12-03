# Tasks: add-storage-mapping

Start after the decision-maker accepts ADR-0042 (`docs/adr/0042-storage-mapping-for-existing-databases.md`).

## Dependency overview

```text
wave 1:  1 Storage file loading, schema, codes and formatter (no dependency)
         2 Schema reader and the legacy-orders fixture SQL (no dependency)
wave 2:  3 Metamodel and builder (after 1)
         4 Storage rules and the legacy-orders model (after 1)
wave 3:  5 Reads (after 3)
         6 Writes, values and error mapping (after 3)
         7 DDL for mapped entities and references (after 3)
         8 API and UI metadata (after 3)
         9 Mapped schema check (after 2, 3, 4)
wave 4:  10 Save pipeline (after 5, 6)
         11 Migrations, startup and karu db verify (after 7, 9)
wave 5:  12 Scenario databases (after 7, 10, 11)
wave 6:  13 Sample integration, parity tests, CI and guide (after 8, 10, 11, 12)
wave 7:  14 Browser test on the legacy-orders runtime (after 13)
wave 8:  15 Integration only (after 14)
```

The groups of one wave own disjoint files and test files (design D18). Single owners per wave:
`src/Karu.Model/Diagnostics/Codes.cs`, `Schema/SchemaCheck.cs`, `Rules/ModelRules.cs` and `schemas/` (group 1);
`src/Karu.Model/MetamodelBuilder.cs` (group 3); `src/Karu.Data/Dialect/Contracts.cs` (group 2 in wave 1, group 6 in
wave 3); `src/Karu.Data/Query/QueryResolver.cs` (group 5); `src/Karu.Data/Records/SavePipeline.cs` (group 10);
`src/Karu.Runtime/ApiEndpoints.cs` (group 8); `src/Karu.Runtime/RuntimeHost.cs`, `src/Karu.Data/Migrations/
MigrationStatus.cs` and `src/Karu.Cli/Program.cs` (group 11); `src/Karu.Scenarios/ScenarioContext.cs` (group 12);
`samples/legacy-orders/fixtures/` (group 2), its model files (group 4), its scenarios (group 12), its README (group 13);
`web/` (group 14).

Shared rules for every group:
- Before starting, read AGENTS.md, proposal.md, design.md and the delta specs of this change, plus
  `docs/design/karu-brownfield-plan.md` (Design sections 1 and 4). Do not edit anything under `openspec/`.
- No new NuGet or npm package. Npgsql and Microsoft.Data.Sqlite are already referenced by their providers only.
- Commit as `add-storage-mapping: group <n>`.
- Greenfield stays byte-identical: `samples/backoffice` (model, snapshot, scripts), every existing golden SQL, DDL and
  JSON file. New behaviour gets new test files and new golden files; never regenerate an existing golden.
- With warnings as errors, new constructor parameters stay optional and last, and new interface members get default
  bodies. Adding an enum member needs a throwing arm in every exhaustive switch.
- PostgreSQL tests use `[PostgresFact]` and `PgSchema` of their test project (each test in its own `t_<guid>` schema)
  and skip without `KARU_TEST_POSTGRES`. Run with it set: start the `karu-postgres` podman container first
  (`src/Karu.Runtime/README.md`). PostgreSQL cases must run, not skip.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx`.
  Every group must leave the full suite green, not only its own project.
- Give `dotnet test`, `npm ci`, the Playwright run and git merges a timeout of 600 s (slow `/mnt/d` host); run long
  `dotnet test` in the background and wait on its log.
- Code-built or fixture models are the test inputs until group 13; only groups 2, 4, 9, 11, 12, 13 and 14 read
  `samples/legacy-orders`.
- A storage fixture must be valid under every rule of design D6 and D1 item 7 except the one its test exercises
  (complete mapping, each column once, a declared `dialect` when it has physical types). Parallel groups otherwise see
  each other's errors after the merge.

## 1. Storage file loading, schema, codes and formatter

Dependencies: none.

Files:
- `schemas/storage.schema.json` (new, design D2).
- `src/Karu.Model/Schema/SchemaCheck.cs` (`Storage` constant, schema list, `Containers` labels `entities`, `columns`).
- `src/Karu.Model/ModelLoader.cs` (`LoadedModel.Storage`, `infra/storage/*.yaml` discovery, KARU604 for other files).
- `src/Karu.Model/Diagnostics/Codes.cs` (KARU714 to KARU724 with doc comments, design D4).
- `src/Karu.Model/Rules/StorageRules.cs` (new: `CheckFileNames` with KARU714; empty `Check`),
  `src/Karu.Model/Rules/StorageWriteRules.cs` (new: empty `Check`), both registered in `Rules/ModelRules.cs`.
- `src/Karu.Model/Format/ModelFormatter.cs` (`ModelFileKind.Storage`, `KindOf`, section rules), `src/Karu.Cli/
  FormatCommand.cs` (`Files`, `Trees`, `Difference`).
- `docs/guide/reference/model-files.md` (the storage file: keys, values, which change adds which).
- Tests: `tests/Karu.Model.Tests/SchemaKeywordTests.cs` (10 files, names, embedded list), new
  `tests/Karu.Model.Tests/StorageSchemaTests.cs`, new `tests/Karu.Model.Tests/StorageLoadingTests.cs`,
  `tests/Karu.Model.Tests/ModelFormatterTests.cs` (`The_files_of_karu_fmt` row and a storage formatting test),
  `tests/Karu.Cli.Tests/FormatCommandTests.cs` (check and rewrite of a storage file); fixtures
  `tests/Karu.Model.Tests/fixtures/storage-*/` with `expected.txt`.

- [ ] 1.1 Schema per design D2. Verify in `StorageSchemaTests`: the design D2 example passes; "Unknown storage key"
      (`tableName`) lists the allowed keys; `generate: uuidv7` and a `kind: deleted` are refused; a column name with a
      dot is refused by the pattern; `SchemaKeywordTests` pass with 10 files.
- [ ] 1.2 Loading and codes. Verify in `StorageLoadingTests` and fixtures: "Storage file of a feature" (no
      diagnostics), "Storage file of an unknown feature" (KARU714 at the file), a `notes.txt` in `infra/storage/`
      (KARU604 warning), "No storage folder" (the pilot model's snapshot equals the committed
      `samples/backoffice/migrations/model-snapshot.json` and `golden/product-metadata.json` still passes), and every new
      constant present with a doc comment.
- [ ] 1.3 Formatter. Verify "Unformatted storage file": `karu fmt --check` exits 1 naming the file, `karu fmt` rewrites
      it, a second check passes, and comments are kept; the reference guide documents every key of design D2.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~Format"`,
then the backend gate.

## 2. Schema reader and the legacy-orders fixture SQL

Dependencies: none.

Files:
- `samples/legacy-orders/fixtures/sqlite.sql`, `samples/legacy-orders/fixtures/postgresql.sql` (new, design D15: the
  same logical schema, rows, the `product_sales` view; no schema prefix; PostgreSQL text `COLLATE "C"`).
- `src/Karu.Data/Schema/DatabaseSchema.cs` (new), `src/Karu.Data/Schema/ISchemaIntrospector.cs` (new),
  `src/Karu.Data/Dialect/Contracts.cs` (`IDialectProvider.Introspector` with a throwing default body).
- `src/Karu.Data.Sqlite/SqliteSchemaIntrospector.cs`, `src/Karu.Data.PostgreSql/PostgreSqlSchemaIntrospector.cs`
  (new), wired in `SqliteProvider.cs` and `PostgreSqlProvider.cs`.
- Tests: new `tests/Karu.Data.Sqlite.Tests/SchemaIntrospectorTests.cs`, new
  `tests/Karu.Data.PostgreSql.Tests/SchemaIntrospectorTests.cs` (each loads the fixture script itself: SQLite into a
  temp file, PostgreSQL into its `PgSchema`), plus one PostgreSQL test with a second named schema.

- [ ] 2.1 Fixture scripts. Verify both load without error on their engine and give the same tables, views and row
      counts.
- [ ] 2.2 Records and readers (design D12). Verify the schema-introspection scenarios on both providers: "Tables and
      views of the fixture", "Name with a quote", "PostgreSQL identity and numeric", "SQLite rowid key", "Foreign key
      of orders", "Unique index on category names", "Same families on both providers", "Read-only session"; plus the
      named second schema, a partial index predicate, a check expression, a trigger flag and a PostgreSQL sequence.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter SchemaIntrospector && dotnet test tests/Karu.Data.PostgreSql.Tests --filter SchemaIntrospector`
(with `KARU_TEST_POSTGRES` set), then the backend gate.

## 3. Metamodel and builder

Dependencies: after group 1.

Files:
- `src/Karu.Metamodel/EntityStorage.cs` (new), `EntityDef.cs`, `FieldDef.cs`, `Naming.cs`, `Access.cs` only if
  `StandardAction` must move (design D5).
- `src/Karu.Model/MetamodelBuilder.cs` (`BuildEntity`, `BuildField`, `BuildValueField`, reference targets),
  `src/Karu.Model/MetamodelBuilder.Storage.cs` (new, lenient reader).
- Tests: new `tests/Karu.Metamodel.Tests/EntityStorageTests.cs`, `tests/Karu.Metamodel.Tests/NamingTests.cs`
  (mapped names), `tests/Karu.Metamodel.Tests/LayerBoundaryTests.cs` (still green; extend only if it lists types), new
  `tests/Karu.Model.Tests/StorageMetamodelTests.cs` with fixture models under
  `tests/Karu.Model.Tests/fixtures/storage-metamodel-*/`, each with an empty `expected.txt` (the generic fixture test
  enumerates every fixture folder).

- [ ] 3.1 Types and names. Verify `EntityStorage` defaults (managed), `EnsureMappedName` (pattern, 63 bytes, `KARU_`
      prefix in any case, dot), `FieldDef.IntegerWidth` for `smallint`, `int4`, `integer`, `bigint` and none, and the
      lifted part-column prefix rule for mapped fields only.
- [ ] 3.2 `EntityDef` for mapped entities. Verify "Mapped entity in the metamodel", "Mapped product" (metamodel spec),
      "Mapped entity fields" (soft-delete spec: no `deletedAt`), `DeletedAt` throws for a mapped entity, `Allows`
      for read-only, delete-disabled, soft and hard entities, and that the pilot model's metamodel JSON is unchanged.
- [ ] 3.3 Builder. Verify on fixture models: table, schema, key column, field columns, value-object part columns,
      owner column, physical types, references carrying the target's schema, table and key column (mapped and
      managed targets), and the "Layer boundary" scenario.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests`,
then the backend gate.

## 4. Storage rules and the legacy-orders model

Dependencies: after group 1.

Files:
- `src/Karu.Model/Rules/StorageRules.cs` (`Check`: KARU715 to KARU722 and KARU724, design D6),
  `src/Karu.Model/Rules/StorageWriteRules.cs` (KARU723, design D1 item 7).
- `samples/legacy-orders/app.yaml`, `features/sales/sales.app.yaml`, `infra/datasources.yaml`,
  `infra/storage/sales.yaml` (new, design D15), formatted with `karu fmt`.
- Tests: new `tests/Karu.Model.Tests/StorageRuleTests.cs`, new `tests/Karu.Model.Tests/StorageWriteRuleTests.cs`,
  new `tests/Karu.Model.Tests/LegacyOrdersSampleTests.cs` (loads with no diagnostics; `karu fmt --check` clean),
  fixtures `tests/Karu.Model.Tests/fixtures/storage-rule-*/` with `expected.txt`.

- [ ] 4.1 Binding, names, completeness. Verify the storage-mapping scenarios "Managed entry with an override",
      "Entity of another feature", "Unknown field", "Computed field that is not stored", "Field not listed",
      "Value-object part not listed", "Missing table and id", "Child without owner", "Reserved prefix in another
      case", "Name with a dot", with codes, positions and the D4 message starts.
- [ ] 4.2 Columns, tables, dialect, keys, delete. Verify "Two fields on one column", "Ignored column also mapped",
      "Two entities on one table", a mapped table equal to a managed derived name, "Schema with a SQLite data
      source", "Physical type without dialect", "Schema on PostgreSQL only", a `sequence` with a SQLite data source,
      an undeclared `dialect`, "Assigned id refused" (and `none` accepted on a read-only entity), "Hard delete with
      soft delete", "Hard root with soft child", a mixed managed/mapped aggregate, `readOnly` on a child.
- [ ] 4.3 Read-only writers. Verify "Command on a read-only entity", "Write permission on a read-only entity",
      "Delete permission with delete disabled", a handler `data.creates` naming a read-only entity, a `kind: delete`
      command on a delete-disabled entity, and a UI form page on a read-only entity.
- [ ] 4.4 Sample model. Verify `samples/legacy-orders` loads with no errors and no warnings, builds a metamodel whose
      seven entities are mapped as design D15 says, and passes `karu fmt --check`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders`,
then the backend gate.

## 5. Reads

Dependencies: after group 3.

Files:
- `src/Karu.Data/Query/LiveCondition.cs` (new), `QueryResolver.cs`, `ChildQueries.cs`, `UserFilters.cs`, the resolved
  query records (schema on `ResolvedQuery`/`ResolvedJoin`, `RNotTrue`).
- `src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs`, `src/Karu.Data.SqlKata/PlatformQueryCompiler.cs`.
- `src/Karu.Scenarios/ScenarioRecordResolver.cs`.
- Tests: new `tests/Karu.Data.Tests/MappedQueryResolverTests.cs`; new
  `tests/Karu.Data.Sqlite.Tests/MappedGoldenSqlTests.cs` and `tests/Karu.Data.PostgreSql.Tests/MappedGoldenSqlTests.cs`
  with `golden/mapped_*.{sqlite,postgresql}.sql`; new `tests/Karu.Data.Sqlite.Tests/MappedReadTests.cs` and
  `tests/Karu.Data.PostgreSql.Tests/MappedReadTests.cs` (code-built mapped model, tables created by the test's own
  SQL).

- [ ] 5.1 Live condition and resolver (design D7). Verify in `MappedQueryResolverTests` that mapped entities never
      resolve `deleted_at` or `id` unless mapped, the flag, timestamp and none conditions, joins on the target key
      column, and the id tie-break on the key column.
- [ ] 5.2 Compilers and goldens. Verify the new goldens for list, get, join, lookup, count, the three live conditions,
      a schema-qualified table and the pending-approval EXISTS on both dialects, and that every existing golden test
      passes unchanged.
- [ ] 5.3 Execution. Verify on SQLite and PostgreSQL: "Flag hides a row" (with a null flag counted live), "Timestamp
      hides a row", "No soft delete", "Mixed case kept", "Join to a mapped target", "Product sales view" (read
      only), "Flagged mapped product not listed" (soft-delete spec), and a scenario-record lookup on a mapped entity.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Tests --filter Mapped && dotnet test tests/Karu.Data.Sqlite.Tests --filter "Mapped|GoldenSql" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "Mapped|GoldenSql"`,
then the backend gate.

## 6. Writes, values and error mapping

Dependencies: after group 3.

Files:
- `src/Karu.Data/Dialect/SqlIdentifiers.cs` (new), `src/Karu.Data/Dialect/Contracts.cs` (`IWriteBuilder.HardDelete`,
  `IDbErrorMapper.TryMapForeignKey`, default bodies).
- `src/Karu.Data.Sqlite/SqliteWriteBuilder.cs`, `SqliteValueConverter.cs`, `SqliteErrorMapper.cs`;
  `src/Karu.Data.PostgreSql/PostgreSqlWriteBuilder.cs`, `PostgreSqlValueConverter.cs`, `PostgreSqlErrorMapper.cs`.
- Tests: new `tests/Karu.Data.Sqlite.Tests/MappedWriteGoldenSqlTests.cs` and
  `tests/Karu.Data.PostgreSql.Tests/MappedWriteGoldenSqlTests.cs` (`golden/mapped_write_*.{sqlite,postgresql}.sql`);
  new `tests/Karu.Data.Sqlite.Tests/MappedValueTests.cs`, `tests/Karu.Data.PostgreSql.Tests/MappedValueTests.cs`.

- [ ] 6.1 Write builders (design D8). Verify goldens for insert with identity, default and sequence keys, update with
      each live condition, soft delete by timestamp and by flag, hard delete, all with schema-qualified mixed-case
      names; existing write goldens unchanged.
- [ ] 6.2 Values. Verify `short`, `int` and `long` id, reference and int values read on PostgreSQL, a 32-bit int field
      out of range refused, and the UTC round trip of a `timestamp` physical type ("UTC round trip").
- [ ] 6.3 Error mapping. Verify `TryMapForeignKey` on a real foreign-key violation on both providers, and that
      `TryMapUnique` still maps the pilot `ux_` indexes.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter Mapped && dotnet test tests/Karu.Data.PostgreSql.Tests --filter Mapped`,
then the backend gate.

## 7. DDL for mapped entities and references

Dependencies: after group 3.

Files:
- `src/Karu.Data.Sqlite/SqliteTypeMapper.cs`, `SqliteDdlGenerator.cs`; `src/Karu.Data.PostgreSql/PostgreSqlTypeMapper.cs`,
  `PostgreSqlDdlGenerator.cs` (design D9).
- Tests: new `tests/Karu.Data.Sqlite.Tests/MappedDdlTests.cs` and `tests/Karu.Data.PostgreSql.Tests/MappedDdlTests.cs`
  (`golden/mapped_create_*.{sqlite,postgresql}.sql`).

- [ ] 7.1 References. Verify "Managed note references a mapped order" at the DDL level (`REFERENCES "Orders"
      ("OrderID")`, schema-qualified when the target has a schema), and that `DdlTests`, `AggregateDdlTests` and
      `AlterDdlTests` pass unchanged.
- [ ] 7.2 Mapped `CREATE TABLE` for fixtures. Verify goldens for a smallint identity key, a bigint key, a flag and a
      timestamp soft-delete column, a schema with `CREATE SCHEMA IF NOT EXISTS`, and no `deleted_at` or partial index;
      execute each golden on its engine.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter "Ddl" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "Ddl"`,
then the backend gate.

## 8. API and UI metadata

Dependencies: after group 3.

Files:
- `src/Karu.Runtime/ApiEndpoints.cs` (405 per design D1 items 6 and 14, D11).
- `src/Karu.Ui/EffectiveUi.cs` (create action, create page, record actions), `src/Karu.Data/Commands/RecordActions.cs`
  (`_actions`).
- Tests: new `tests/Karu.Runtime.Tests/ReadOnlyEntityApiTests.cs` (a fixture model with mapped read-only and
  delete-disabled entities; the test creates their tables with plain SQL in its SQLite database, so the startup check
  that group 11 adds later still passes; the 405 paths answer before any SQL), new
  `tests/Karu.Ui.Tests/StorageActionsTests.cs`, new `tests/Karu.Data.Tests/StorageRecordActionsTests.cs` (or the
  existing record-actions test project if that is where `RecordActions` is tested; grep first).

- [ ] 8.1 API. Verify "Create a read-only employee", 405 on PUT and DELETE of a read-only entity, "Delete a customer"
      (`deleteDisabled`), 405 returned before 403 for a caller without permission, the pinned messages, and that the
      body is not read (malformed JSON still gives 405).
- [ ] 8.2 Metadata. Verify "Employee pages", "No create page for a read-only entity", "Customer pages", and that
      `tests/Karu.Ui.Tests/golden/product-metadata.json` and the `karu ui` tests pass unchanged.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Runtime.Tests --filter ReadOnlyEntity && dotnet test tests/Karu.Ui.Tests && dotnet test tests/Karu.Data.Tests --filter StorageRecordActions`,
then the backend gate.

## 9. Mapped schema check

Dependencies: after groups 2, 3 and 4.

Files:
- `src/Karu.Data/Migrations/MappedSchemaCheck.cs` (new, design D13).
- Tests: new `tests/Karu.Data.Sqlite.Tests/MappedSchemaCheckTests.cs`, new
  `tests/Karu.Data.PostgreSql.Tests/MappedSchemaCheckTests.cs` (load `samples/legacy-orders` and its fixture script,
  then break the database with `ALTER`/`DROP` per case; fixture models for cases the sample cannot show).

- [ ] 9.1 Every row of the mapped-schema-check spec on both providers: "Fixture matches the sample", "Missing
      column", "Incompatible type", "Declared type differs", "Declared type ignored on another dialect", "Shorter text
      column", "Undeclared timestamp column" (PostgreSQL), "Optional field on a not-null column", "Key is not unique",
      "Identity expected", "Missing sequence" (PostgreSQL), "Foreign key to another table", "Required unmapped
      column", "Ignored column", "Writable entity on a view", "Flag column of the wrong type", plus a required field
      on a nullable column (warning) and a missing foreign key (warning).
- [ ] 9.2 "Pilot model has nothing to check" at the check level: a model without mapped entities returns no findings
      and does not read the schema.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter MappedSchemaCheck && dotnet test tests/Karu.Data.PostgreSql.Tests --filter MappedSchemaCheck`,
then the backend gate.

## 10. Save pipeline

Dependencies: after groups 5 and 6.

Files:
- `src/Karu.Data/Records/SavePipeline.cs`, `AggregateWriter.cs`, `RecordService.cs`, `RecordReader.cs`,
  `CollectionActionStep.cs` (design D10).
- Tests: new `tests/Karu.Data.Sqlite.Tests/MappedRecordTests.cs` and `tests/Karu.Data.PostgreSql.Tests/
  MappedRecordTests.cs` (code-built mapped models, tables created by the test's own SQL).

- [ ] 10.1 Create, update, uniqueness, ranges. Verify "Identity key", "Sequence key" (PostgreSQL), "Update a mapped
      record", "Duplicate category name", "Deleted product name reused", "Reference out of range", "Smallint key read
      on PostgreSQL".
- [ ] 10.2 Delete strategies. Verify "Flag delete", "Hard delete", "Row referenced outside the model", the platform
      `referenced` check with a flag-deleted referencing row not counted, and a timestamp delete stamping UTC now.
- [ ] 10.3 Aggregates. Verify "Hard delete of a root with children", a soft cascade by each child's own column, and
      a child removal on a delete-disabled aggregate refused with 422 `deleteDisabled`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter MappedRecord && dotnet test tests/Karu.Data.PostgreSql.Tests --filter MappedRecord`,
then the backend gate.

## 11. Migrations, startup and karu db verify

Dependencies: after groups 7 and 9.

Files:
- `src/Karu.Data/Migrations/ModelSnapshot.cs` (skip mapped), `SnapshotDiff.cs` (creation order), `AlterDiff.cs`
  (`OldField`), `MigrationCheck.cs`, `MigrationRunner.cs`, `MigrationStatus.cs`, new `MappedEntities.cs` (design D14).
- `src/Karu.Runtime/RuntimeHost.cs` (pass the model, log warnings), `src/Karu.Cli/Program.cs` (`db`, usage,
  `migrations add` refusal), `src/Karu.Cli/DbCommand.cs` (new).
- `docs/guide/host/databases.md` (startup check, `karu db verify`, timestamps without time zone, collation),
  `docs/guide/reference/cli.md` (`karu db verify`), `docs/guide/build/migrations.md` (mapped entities are outside
  migrations; managed references to mapped tables).
- Tests: new `tests/Karu.Data.Tests/MappedSnapshotTests.cs`, new `tests/Karu.Cli.Tests/DbVerifyCommandTests.cs`, new
  `tests/Karu.Cli.Tests/MappedMigrationsTests.cs`, new `tests/Karu.Runtime.Tests/MappedStartupTests.cs`.

- [ ] 11.1 Snapshot and scripts. Verify "Stable snapshot" and the existing sample migration tests unchanged, "Mapped
      entities left out", "Managed note references a mapped order" through `karu migrations add`, "Managed brand
      turned mapped" and "Check refuses too" (no file under `migrations/` changes).
- [ ] 11.2 Models with only mapped entities. Verify "Legacy sample starts without migrations" (`karu migrate` and
      startup on the SQLite fixture create no `migrations/` folder) and "Managed entity without migrations".
- [ ] 11.3 Startup. Verify "Startup on a broken mapping" (exit 3 naming `Sales.OrderItem` and `order_items`),
      "Startup with warnings" (served, warning logged), and "Pilot model has nothing to check" (startup unchanged).
- [ ] 11.4 `karu db verify`. Verify "Verify the sample", "Verify a PostgreSQL data source", "Verify finds an error",
      "Usage error", and "Unreachable server" (no part of the connection string in the output); the guide's documented
      commands run as written.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Tests --filter MappedSnapshot && dotnet test tests/Karu.Cli.Tests --filter "DbVerify|MappedMigrations|MigrationsCheck" && dotnet test tests/Karu.Runtime.Tests --filter "MappedStartup|SampleMigration|DataSourceStartup"`,
then the backend gate.

## 12. Scenario databases

Dependencies: after groups 7, 10 and 11.

Files:
- `src/Karu.Data/Migrations/MappedFixture.cs` (new), `src/Karu.Scenarios/ScenarioContext.cs` (design D14).
- `samples/legacy-orders/features/sales/sales.scenarios.yaml` (new, design D15 cases).
- `docs/guide/build/scenario-tests.md` (mapped tables in scenario databases).
- Tests: `tests/Karu.Cli.Tests/ScenarioContextTests.cs` (mapped cases), new
  `tests/Karu.Cli.Tests/LegacyOrdersScenarioTests.cs`.

- [ ] 12.1 `MappedFixture` and the context. Verify a code-built mapped model gets its tables in reference order before
      migrations, the mapped check runs and passes, a model with only mapped entities needs no `migrations/`, and
      "SQLite only without touching deployment data" still holds.
- [ ] 12.2 Sample scenarios. Verify "Mapped tables in the scenario database": `karu test samples/legacy-orders`
      passes every case, and `karu test samples/backoffice` is unchanged.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Cli.Tests --filter "ScenarioContext|LegacyOrdersScenario|SampleScenario" && dotnet run --project src/Karu.Cli -- test samples/legacy-orders`,
then the backend gate.

## 13. Sample integration, parity tests, CI and guide

Dependencies: after groups 8, 10, 11 and 12.

Files:
- `tests/shared/MappedBehaviourScenarios.cs` (new), linked in `tests/Karu.Data.Sqlite.Tests` and
  `tests/Karu.Data.PostgreSql.Tests` csproj files, with a new `MappedBehaviourTests.cs` in each (fixture SQL plus the
  sample model).
- New `tests/Karu.Runtime.Tests/LegacyOrdersApiTests.cs` (the sample over HTTP on SQLite: lists, joins, 405s, deletes).
- `samples/legacy-orders/README.md` (new), `.github/workflows/ci.yml` (validate, `fmt --check`, `test`, and
  `db verify` after building the fixture with `python3`), `AGENTS.md` (validate line for legacy-orders).
- `docs/guide/build/existing-databases.md` (new: when to map, the storage file, completeness, keys, delete
  strategies, read-only entities and views, the check, what later changes add), `docs/guide/README.md` (link).

- [ ] 13.1 Parity. Verify "Legacy orders on both providers": list, sort (text with `COLLATE "C"`, nullable
      `shipCity`), filter, get, create, update and every delete strategy return the same records and statuses on SQLite
      and PostgreSQL, plus the D17 hazards table rows.
- [ ] 13.2 Sample over HTTP. Verify "Read a read-only employee", "Create a read-only employee", "Delete a customer",
      "Flag delete", "Hard delete" and "Join to a mapped target" on the sample.
- [ ] 13.3 CI and docs. Verify the CI steps run locally as written (`validate`, `fmt --check`, `test`, fixture build and
      `db verify` for `samples/legacy-orders`), and the README and guide commands run as written.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter MappedBehaviour && dotnet test tests/Karu.Data.PostgreSql.Tests --filter MappedBehaviour && dotnet test tests/Karu.Runtime.Tests --filter LegacyOrders && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders`,
then the backend gate.

## 14. Browser test on the legacy-orders runtime

Dependencies: after group 13.

Files:
- `web/e2e/serve.sh` (third runtime on 5182 over a temp copy of `samples/legacy-orders` with its SQLite database built
  from `fixtures/sqlite.sql` by `python3`, `karu db verify` before start, killed on exit), new
  `web/e2e/brownfield.spec.ts` (design D16).

- [ ] 14.1 Verify in `brownfield.spec.ts` on both viewport projects: order list with customer names, product detail,
      `ProductSales` list without a create button and detail without Save, `Customer` detail without Delete, and a
      hard delete of an order item the test created itself; every existing spec still passes.

Test: `cd web && npm ci && npm run build && npx playwright test`, then the backend gate.

## 15. Integration only

Dependencies: after group 14.

- [ ] 15.1 Run the full gate with `KARU_TEST_POSTGRES` set and confirm no PostgreSQL test was skipped:
      `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && openspec validate add-storage-mapping && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders && (cd web && npm ci && npm run build && npx playwright test)`.
- [ ] 15.2 Confirm greenfield is byte-identical: `git diff --stat origin/main -- samples/backoffice tests/*/golden` shows
      no changed file, only added `mapped_*` goldens.
- [ ] 15.3 By hand: build the SQLite fixture, run `karu db verify samples/legacy-orders`, start the runtime on it and
      click through orders, a product and the read-only `product_sales` view.

## Workflow follow-up

- Accept ADR-0042 (`status: accepted`) in the proposal pull request before apply.
- After apply and review, archive with `/openspec-archive-change add-storage-mapping` and tick C1 in
  `docs/karu-brownfield.md`.
