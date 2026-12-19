# Tasks: add-sqlserver-existing-databases

ADR-0048 is written as Proposed in this proposal. Group 7 adds an amendment to ADR-0042. Apply groups do not edit
anything under `openspec/`.

## Dependency overview

```text
wave 1:  1  Model: storage rules, KARU727 retired, KARU726 on sqlserver, tinyint/nchar     (none)
         2  Schema reader, SchemaDialect lookup, fixtures                                 (none)
wave 2:  3  Mapped schema check per dialect, generated columns                            (after 1, 2)
         4  Import per dialect                                                            (after 2)
         5  Writes: row count member, values, sequences, mapped DDL, error mapper         (after 1, 2)
wave 3:  6  Shared mapped/key tests enabled on SQL Server                                 (after 3, 5)
         7  CLI and runtime on SQL Server, karu test, README, ADR-0042 amendment          (after 3, 4, 5)
wave 4:  8  Integration only                                                              (after every group)
```

There are seven build groups and one integration group. That is two more than the plan's "about 5": the check
(group 3) and the importer (group 4) each replace a two-way branch across large files. The shared test enabling
(group 6) and the CLI/runtime tests (group 7) touch disjoint test projects, and together they would exceed one Sonnet
session. Groups in the same wave share no file. The apply loop runs one group at a time, so a wave only says what may
run after what.

### Single owners

Every file belongs to one group per wave:
- **`src/Karu.Data.SqlServer/`:**
  - `SqlServerProvider.cs`: group 2 in wave 1 (the `Introspector` line), group 5 in wave 2.
  - The new `SqlServerSchemaIntrospector.cs`: group 2.
  - `SqlServerValueConverter.cs`, `SqlServerWriteBuilder.cs`, `SqlServerDdlGenerator.cs`, `SqlServerTypeMapper.cs`,
    `SqlServerErrorMapper.cs` and the new `SqlServerDateTimeParameter.cs`: group 5.
- **`src/Karu.Data/`:**
  - `Schema/DatabaseSchema.cs` and the new `Schema/SchemaDialect.cs`: group 2.
  - `Migrations/MappedSchemaCheck.cs`: group 3.
  - `Import/*`: group 4.
  - `Dialect/Contracts.cs` and `Records/SavePipeline.cs`: group 5.
  - `Records/FieldRules.cs`: group 1.
- **`src/Karu.Model/`, `src/Karu.Metamodel/FieldDef.cs`:** group 1.
- **`src/Karu.Cli/DbImportCommand.cs`:** group 4.
- **`tests/Karu.Data.SqlServer.Tests/`:**
  - The `.csproj` and `SharedSupport/`: group 6.
  - `DdlTests.cs`: group 5.
  - Groups 2, 3 and 5 only add new test files. The project picks them up by its default glob.
- **`tests/shared/`:** group 6.
- **`tests/Karu.Cli.Tests/`:**
  - `DbImportCommandTests.cs` and the server-free import tests: group 4.
  - `DbVerifyCommandTests.cs`, `DbImportFixtureTests.cs`, `LegacyOrdersScenarioTests.cs` and `golden/db-import/sqlserver/`:
    group 7.
- **`tests/Karu.Runtime.Tests/`, `src/Karu.Runtime/README.md`, `docs/adr/0042-*.md`:** group 7.
- **`samples/legacy-orders/`:** `fixtures/sqlserver.sql` and one README sentence belong to group 2. No other sample file
  changes.

### Shared rules for every group

- **Read first.**
  - AGENTS.md.
  - This change's proposal.md, design.md (the decisions your group names) and `specs/`.
  - `docs/adr/0048-mapped-sqlserver-text-and-time.md`.
  - `docs/design/karu-sqlserver-plan.md`: "Design 4" and "Spike findings" (F2, F3, F6, F11).
  - The PostgreSQL file you mirror. Mirror `src/Karu.Data.PostgreSql` and its tests file by file; do not redesign
    shared code.
- **No `openspec/` edits.** Commit as `add-sqlserver-existing-databases: group <n>`.
- **Packages.** No new NuGet or npm package.
- **SQLite and PostgreSQL byte-identical (Q8).** Their goldens (query, write, DDL, import), `samples/*/migrations/**`,
  snapshots and stored values must not change. Check before reporting; this must print nothing:
  `git diff --stat origin/main -- samples/backoffice samples/legacy-orders/infra samples/legacy-orders/features samples/legacy-orders/app.yaml migrations src/Karu.Data.Sqlite src/Karu.Data.PostgreSql 'tests/Karu.Data.Sqlite.Tests/golden' 'tests/Karu.Data.PostgreSql.Tests/golden' 'tests/*/Migrations/golden' tests/Karu.Data.Tests/Import/golden/legacy-orders-sqlite tests/Karu.Data.Tests/Import/golden/legacy-orders-postgresql tests/Karu.Cli.Tests/golden/db-import/sqlite tests/Karu.Cli.Tests/golden/db-import/postgresql`
- **The sample model does not change.** SQL Server tests use the SQL Server form of its storage file (design D2).
- **Public docs.** `README.md` and `docs/guide/` are not edited: SQL Server stays "being considered" until S5. Notes go
  in `src/Karu.Runtime/README.md` (group 7).
- **Containers.**
  - `podman start karu-postgres karu-sqlserver`.
  - The database `karu` must exist: `podman exec karu-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P 'Karu-dev-2019' -Q "IF DB_ID('karu') IS NULL CREATE DATABASE karu"`.
  - Server tests must run, not skip.
  - Known PostgreSQL flake: `lock_timeout` sometimes fires at 3.9–4.4 s in `ApprovalTransactionTests` and
    `ApprovalWriterGateApiTests`. Rerun those alone, and never widen the asserted range.
- **Long runs.** Run `dotnet test` in the background with a 600 s timeout and wait on its log.
- **Environment for every test command below** (development-only passwords):
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && export KARU_TEST_SQLSERVER="Server=localhost,1433;User Id=sa;Password=Karu-dev-2019;Database=karu;TrustServerCertificate=true"`
- **Backend gate**, before reporting done:
  `dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders`.
- **Report.**
  - Files changed.
  - Pass, fail and skip counts per touched test project, with `KARU_TEST_SQLSERVER` set.
  - Every place you differed from design.md, with the reason.

## 1. Model: storage rules, KARU727 retired, KARU726 on sqlserver, tinyint and nchar

Dependencies: none. Wave 1. Design D1, D10.

Files:
- `src/Karu.Model/Rules/StorageRules.cs`
- `src/Karu.Model/Rules/DatasourceRules.cs`
- `src/Karu.Model/Diagnostics/Codes.cs`
- `src/Karu.Metamodel/FieldDef.cs`
- `src/Karu.Data/Records/FieldRules.cs`
- `tests/Karu.Model.Tests/SqlServerRuleTests.cs`
- `tests/Karu.Model.Tests/StorageRuleTests.cs`
- `tests/Karu.Model.Tests/DatasourcePlatformSchemaTests.cs`
- the fixture folder `tests/Karu.Model.Tests/fixtures/sqlserver-mapped-entity-refused/`, renamed to `sqlserver-mapped-entity/`
- `tests/Karu.Metamodel.Tests/FixedLengthTests.cs`
- new `tests/Karu.Metamodel.Tests/IntegerRangeTests.cs`
- new `tests/Karu.Data.Tests/IntegerRangeRuleTests.cs`

Test: `dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Data.Tests`

- [x] 1.1 Remove the KARU727 branch and the `sqlServerSources` parameter from `StorageRules.CheckMapped`. Delete
      `Codes.NotYetOnDialect` and leave the retirement comment (D1). Replace
      `Every_mapped_entity_is_refused_with_KARU727_and_nothing_else` with a test that `legacy-orders` plus a `sqlserver`
      data source loads with no KARU727 (spec sqlserver-dialect "Legacy orders with a SQL Server data source"). Rename
      the fixture folder and set its `expected.txt` to the KARU726 warning line.
- [x] 1.2 Change the two KARU720 messages to name PostgreSQL or SQL Server (D1). Update the pinned messages in
      `StorageRuleTests.cs:30,32`, and add the scenario "Sequence with a SQLite data source" (spec storage-mapping
      "Dialect-specific storage keys").
- [x] 1.3 KARU726 for `sqlserver` data sources. Flip `A_mapped_model_with_only_a_sqlserver_platform_schema_missing_gets_no_KARU726`
      and add "Mapped model on SQL Server without a platform schema" (spec platform-schema). Update the doc comment in
      `Codes.cs`.
- [x] 1.4 `FieldDef.IntegerRange` and `nchar(n)` in `FixedLengthType` (D10), and `FieldRules` using `IntegerRange`.
      Tests: `tinyint` refuses 256 and -1 with `outOfRange` and accepts 0 and 255; the `smallint`/`integer` ranges are
      unchanged; `nchar(4)` is fixed length (spec storage-mapping "Tinyint reference out of range").
- [x] 1.5 Run the backend gate.

## 2. Schema reader, SchemaDialect lookup, fixtures

Dependencies: none. Wave 1. Design D3, D4.

Files:
- `src/Karu.Data/Schema/DatabaseSchema.cs`
- new `src/Karu.Data/Schema/SchemaDialect.cs`
- new `src/Karu.Data.SqlServer/SqlServerSchemaIntrospector.cs`
- `src/Karu.Data.SqlServer/SqlServerProvider.cs` (the `Introspector` member only)
- new `samples/legacy-orders/fixtures/sqlserver.sql`
- `samples/legacy-orders/README.md` (one sentence)
- new `tests/Karu.Data.SqlServer.Tests/fixtures/sqlserver-legacy-extras.sql`
- new `tests/Karu.Data.SqlServer.Tests/SchemaIntrospectorTests.cs`
- new `tests/Karu.Data.Tests/SchemaDialectTests.cs`

Test: `dotnet test tests/Karu.Data.SqlServer.Tests --filter "FullyQualifiedName~SchemaIntrospector" && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~SchemaDialect"`, then the backend gate.

- [x] 2.1 Add `SchemaColumn.IsGenerated` as a last positional parameter with default `false`. The SQLite and PostgreSQL
      readers stay unchanged (existing `SchemaIntrospectorTests` pass in both projects).
- [x] 2.2 `SchemaDialect` with the three rows of the D4 table, and `For(string)` that throws for an unknown name. The
      test pins every `sqlite` and `postgresql` value to today's literal values (the alias map and the timestamp text
      copied from `MappedSchemaCheck.cs`).
- [x] 2.3 Write `samples/legacy-orders/fixtures/sqlserver.sql` per D3, with `GO` around `CREATE VIEW`. Write the extras
      fixture per D3. Add the README sentence that names the new fixture.
- [x] 2.4 `SqlServerSchemaIntrospector` per D4, set on `SqlServerProvider`. Tests on SQL Server, mirroring the
      PostgreSQL `SchemaIntrospectorTests.cs`:
      - "Tables and views on SQL Server";
      - "Name with a quote" (a table name with `'` and `]`);
      - "SQL Server identity, rowversion and computed columns" over the extras fixture;
      - "Same families on both providers" for `Orders` on SQL Server;
      - native type text and lengths (`nvarchar(40)` length 40, `nvarchar(max)` length null);
      - defaults without their wrapping parentheses;
      - the trigger flag on `stock`;
      - `stock_seq` among the sequences;
      - reading writes nothing.
- [x] 2.5 Run the backend gate.

## 3. Mapped schema check per dialect, generated columns

Dependencies: after groups 1 and 2. Wave 2. Design D2, D5, D9.

Files:
- `src/Karu.Data/Migrations/MappedSchemaCheck.cs`
- new `tests/Karu.Data.SqlServer.Tests/MappedSchemaCheckTests.cs`
- new `tests/Karu.Data.SqlServer.Tests/MappedKeyTypeCheckTests.cs`
- new `tests/Karu.Data.SqlServer.Tests/SqlServerSampleStorage.cs`, a helper that produces the SQL Server storage form
  and asserts both replacement counts; group 6 and group 7 reuse its two literals

Test: `dotnet test tests/Karu.Data.SqlServer.Tests --filter "FullyQualifiedName~MappedSchemaCheck|FullyQualifiedName~MappedKeyTypeCheck"`, then `dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Mapped"` and `dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Mapped"` unchanged, then the backend gate.

- [x] 3.1 Replace every `postgres` branch with `SchemaDialect` (D5). The PostgreSQL and SQLite messages stay byte for
      byte; the existing check tests in both projects pass untouched.
- [x] 3.2 The SQL Server no-time-zone rule and its message. Tests:
      - "Undeclared datetime2 column";
      - "Unchanged sample on SQL Server": exactly the three errors;
      - "Declared timestamp on SQL Server".
- [x] 3.3 Generated columns (D5). Tests over the extras fixture with code-built entities:
      - "Writable field on a computed column";
      - "Read-only entity on a computed column" (check part);
      - "Unmapped rowversion column" (check part).
- [x] 3.4 SQL Server families, aliases, keys and sequences. Tests:
      - "Fixture matches the sample" on SQL Server with the storage form;
      - "Declared type differs on SQL Server";
      - "SQL Server type families";
      - "SQL Server identity";
      - "Missing sequence";
      - a `uniqueidentifier` key accepted and a uuid key on `nvarchar` refused;
      - "Fixture with uuid and string keys";
      - `customers` mapped against table `Customers` (D9).
- [x] 3.5 Run the backend gate.

## 4. Import per dialect

Dependencies: after group 2. Wave 2. Design D6.

Files:
- `src/Karu.Data/Import/ImportTypes.cs`
- `src/Karu.Data/Import/ModelImporter.cs`
- `src/Karu.Data/Import/ImportModel.cs` (only if needed)
- `src/Karu.Cli/DbImportCommand.cs`
- `tests/Karu.Data.Tests/Import/ModelImporterTests.cs`
- `tests/Karu.Data.Tests/Import/ImportTypesTests.cs`
- new golden folders `tests/Karu.Data.Tests/Import/golden/legacy-orders-sqlserver/` and `.../sqlserver-types/`
- `tests/Karu.Cli.Tests/DbImportCommandTests.cs`

Test: `dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~Import" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~DbImportCommand"`, then the backend gate.

- [x] 4.1 `ImportTypes` and `ModelImporter` take `SchemaDialect`; `sqlserver` is accepted. Every existing golden case
      (SQLite and PostgreSQL) passes unchanged.
- [x] 4.2 The SQL Server type mapping per D6. Add `ImportTypesTests` rows for every type in the D4 family table,
      including "SQL Server types" (spec model-import "Field types per dialect") and "Bigint column" on SQL Server.
- [x] 4.3 Generated columns are ignored with a note and never make an entity read-only (spec model-import "Rowversion
      and computed column"). A key default (`NEXT VALUE FOR`, `newid()`) gives `generate: default`.
- [x] 4.4 Add the golden cases `legacy-orders-sqlserver`, a hand-built `DatabaseSchema` with the native types of
      `fixtures/sqlserver.sql`, and `sqlserver-types`. Check them: "Datetime2 without time zone", `char(8)` kept as
      `type: char(8)`, key types declared, and an output that is a formatter fixed point and builds.
- [x] 4.5 `DbImportCommand`: `--schema` accepted on SQL Server, and `platformSchema: karu_platform` added to a
      `sqlserver` data source. Server-free CLI tests with a fake reader where they exist, mirroring the PostgreSQL ones
      ("Manifest and data source updated").
- [x] 4.6 Run the backend gate.

## 5. Writes: row count member, values, sequences, mapped DDL, error mapper

Dependencies: after groups 1 and 2. Wave 2. Design D7, D8, D9.

Files:
- `src/Karu.Data/Dialect/Contracts.cs`
- `src/Karu.Data/Records/SavePipeline.cs`
- `src/Karu.Data.SqlServer/SqlServerProvider.cs`
- `src/Karu.Data.SqlServer/SqlServerValueConverter.cs`
- new `src/Karu.Data.SqlServer/SqlServerDateTimeParameter.cs`
- `src/Karu.Data.SqlServer/SqlServerWriteBuilder.cs`
- `src/Karu.Data.SqlServer/SqlServerDdlGenerator.cs`
- `src/Karu.Data.SqlServer/SqlServerTypeMapper.cs`
- `src/Karu.Data.SqlServer/SqlServerErrorMapper.cs`
- `tests/Karu.Data.SqlServer.Tests/DdlTests.cs`
- new files in `tests/Karu.Data.SqlServer.Tests/`: `MappedDdlTests.cs`, `MappedValueTestsSqlServer.cs`,
  `TriggerRowCountTests.cs`, `MappedTextComparisonTests.cs`, `MappedSequenceTests.cs`, and
  `golden/mapped_write_insert_sequence.sqlserver.sql`

Test: `dotnet test tests/Karu.Data.SqlServer.Tests --filter "FullyQualifiedName~Mapped|FullyQualifiedName~TriggerRowCount|FullyQualifiedName~Ddl|FullyQualifiedName~ValueConverter|FullyQualifiedName~ErrorMapper"`, then the backend gate.

- [x] 5.1 Add `IDialectProvider.AffectedRows` with its default, and the four `SavePipeline` call sites (D7). Add the SQL
      Server override. Prove that the SQLite and PostgreSQL goldens and suites are unchanged.
- [x] 5.2 `TriggerRowCountTests` over the extras `stock` table with its trigger, through `RecordService` and a
      code-built mapped entity:
      - an update of an existing row succeeds;
      - an update of a missing row is not found and writes no `stock` row;
      - a hard delete twice gives success, then not found;
      - a soft delete on a mapped flag gives the same;
      - an update that breaks a unique index is `unique`, not not-found (D7);
      - a create on `stock` succeeds although `Version` (rowversion) and `Total` (computed) are unmapped, and a
        read-only entity mapping `Total` reads the computed value (spec mapped-schema-check "Generated columns").
- [x] 5.3 The converter per D8. Tests:
      - `byte` reads;
      - `nchar`/`char` trimmed;
      - "UTC round trip on datetime2";
      - "datetime keeps its own precision";
      - `smalldatetime` UTC;
      - "Filter on a datetime2 column" (a parameter bound as `DateTime2`);
      - "Timestamp soft delete";
      - `money` 12.3456 and `smallmoney` kept;
      - the raw column read with a plain query.
- [x] 5.4 Sequence keys (D8). Tests: "Insert with a sequence key" on `seq_items`/`stock_seq`, and "Sequence golden
      SQL". Names with `]` are escaped.
- [x] 5.5 Mapped DDL without `COLLATE` (D8). Replace `A_mapped_entity_cannot_be_created_until_a_later_release` in
      `DdlTests.cs` with golden DDL tests mirroring the PostgreSQL `MappedDdlTests.cs`, including "Mapped test table
      without collation". The Karu-table DDL goldens are unchanged.
- [x] 5.6 The error mapper's legacy primary-key lookup (D8). Tests: a duplicate assigned key on a table whose primary
      key has a SQL Server-generated name answers `"<Label> <key> already exists."`, and an unrelated constraint is
      not mapped.
- [x] 5.7 `MappedTextComparisonTests` on the CI `cities` table:
      - "Case-insensitive column in a list filter";
      - "Unique check on a case-insensitive column";
      - a key read of `na-east` returning `NA-EAST` ("Key lookup on a case-insensitive SQL Server column");
      - the trailing-space duplicate;
      - the in-memory condition (an evaluated `eq` condition on the record) not matching `berlin`, which pins
        ADR-0048 point 1.
- [x] 5.8 Run the backend gate.

## 6. Shared mapped and key tests enabled on SQL Server

Dependencies: after groups 3 and 5. Wave 3. Design D2, D12.

Files:
- `tests/Karu.Data.SqlServer.Tests/Karu.Data.SqlServer.Tests.csproj`
- new `tests/Karu.Data.SqlServer.Tests/SharedSupport/Dialect.Mapped.cs`
- new wrappers in `tests/Karu.Data.SqlServer.Tests/`: `MappedBehaviourTests.cs`, `MappedRecordTests.cs`,
  `RecordKey{Read,Write,Aggregate,Command}Tests.cs` and `CompositeKey{Read,Write,Aggregate}Tests.cs`
- new `tests/Karu.Data.SqlServer.Tests/golden/mapped_*.sqlserver.sql`
- `tests/shared/MappedBehaviourScenarios.cs`
- other `tests/shared/*.cs` files only to move dialect-specific SQL behind new `Dialect` members
- new `SharedSupport/Dialect.MappedTables.cs` partial files in all three provider projects, if needed

Test: `dotnet test tests/Karu.Data.SqlServer.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests && dotnet test tests/Karu.Data.Sqlite.Tests`, then the backend gate.

- [x] 6.1 Before editing, record `dotnet test --list-tests` for the PostgreSQL and SQLite projects with
      `KARU_TEST_POSTGRES` set. After the group, both lists are unchanged.
- [x] 6.2 `MappedBehaviourScenarios`: batches through `Provider.MigrationSession.Batches`, and the optional storage
      edit (D2, D12). The SQLite and PostgreSQL wrappers do not change.
- [x] 6.3 Delete the 13 `S4` `Compile Remove` lines. Add `Dialect.Mapped.cs` and the wrappers, and generate and review
      the `mapped_*.sqlserver.sql` goldens (no `COLLATE`). This covers the scenarios "Legacy orders on SQL Server",
      "Legacy orders on both providers", "Same value on both providers", "Uuid key with a database default", "String
      key with a slash and a comma" and "Sort by string key" on SQL Server.
- [x] 6.4 Every shared mapped, record-key and composite-key test passes on SQL Server. Any test that fails only through
      an ADR-0047 or ADR-0048 difference goes into a `*Specific` class with its documented assertion, and is listed in
      the report (D12). Any other failure is fixed in product code.
- [x] 6.5 Check that the remaining `Compile Remove` lines all give a reason and none names a later change (spec
      postgresql-dialect "Left-out tests are named").
- [x] 6.6 Run the backend gate.

## 7. CLI and runtime on SQL Server, karu test, README, ADR-0042 amendment

Dependencies: after groups 3, 4 and 5. Wave 3. Design D2, D9, D11.

Files:
- `tests/Karu.Cli.Tests/DbVerifyCommandTests.cs`
- `tests/Karu.Cli.Tests/DbImportFixtureTests.cs`
- new `tests/Karu.Cli.Tests/golden/db-import/sqlserver/`
- `tests/Karu.Cli.Tests/LegacyOrdersScenarioTests.cs`
- `tests/Karu.Cli.Tests/SqlServerMigrationsAddTests.cs`
- new `tests/Karu.Runtime.Tests/SqlServerLegacyOrdersApiTests.cs`
- `tests/Karu.Runtime.Tests/MappedStartupTests.cs`
- `src/Karu.Runtime/README.md`
- `docs/adr/0042-storage-mapping-for-existing-databases.md`

Test: `dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~DbVerify|FullyQualifiedName~DbImportFixture|FullyQualifiedName~LegacyOrders" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~LegacyOrders|FullyQualifiedName~MappedStartup"`, then the backend gate.

- [x] 7.1 `karu db verify` on SQL Server. Tests: "Verify a SQL Server data source" exits 0 on a copy with the storage
      form, and the unchanged sample exits 1 with the three date-time errors. Neither prints the connection string.
- [x] 7.2 `karu db import` on SQL Server, mirroring the PostgreSQL fixture test. Test: "SQL Server fixture round trip",
      with the generated files equal to `golden/db-import/sqlserver/` once the test schema name is replaced, then
      verify and validate on the result.
- [x] 7.3 `karu test` on a copy with the storage form and a `sqlserver` data source (spec scenario-tests "Storage file
      for SQL Server", D11). It passes without a SQL Server connection, with `KARU_TEST_SQLSERVER` unset in the child
      process. Also test "Migrations leave mapped tables alone" in `tests/Karu.Cli.Tests/SqlServerMigrationsAddTests.cs`:
      `karu migrations add` on a copy with a managed entity added writes a `sqlserver` script that names no mapped table.
- [x] 7.4 Runtime on SQL Server. On the legacy-orders fixture with the storage form, add the triggers of the spec's
      "Update on a table with a trigger" through the fixture edit. Tests:
      - "Update on a table with a trigger";
      - "Missing row with a trigger";
      - "Delete with a trigger";
      - a list with a `shipCity` sort;
      - a `Territory` create and read by `EU%2FWEST%2C2`;
      - a `Shipper` create returning a lowercase uuid;
      - a `PUT` of order 1 with its details.

      Also add a startup test: the unchanged sample refuses to start (exit 3) naming the three columns.
- [x] 7.5 `src/Karu.Runtime/README.md`, SQL Server section:
      - remove the mapped-entities bullet from "Refused until later" and reword that heading for the bullet that
        stays;
      - add "Existing tables": the storage keys, the date-time declaration rule with an example, generated columns,
        triggers and the row count;
      - add the five ADR-0048 comparison differences, and a note that a binary collation on the column gives the
        other databases' results.

      Then add a dated amendment to ADR-0042, saying `schema` and sequences also work on SQL Server (ADR-0048).
- [x] 7.6 Run the backend gate.

## 8. Integration only

Dependencies: after every group. Wave 4.

Test: the full gate of `docs/karu-sqlserver.md` with both `KARU_TEST_*` variables set, the frontend gate and
`dotnet run tools/licence-check.cs`.

- [x] 8.1 Run `openspec validate add-sqlserver-existing-databases`, then the backend gate with both variables set. No
      PostgreSQL or SQL Server test may be skipped; list the skip counts per project to prove it.
- [x] 8.2 Frontend gate: `cd web && npm ci && npm run build && npx playwright test` (no web change is expected; it
      must stay green). Then run `dotnet run tools/licence-check.cs`.
- [x] 8.3 The Q8 check from the shared rules prints nothing, and `git diff --stat origin/main -- README.md docs/guide`
      prints nothing.
- [x] 8.4 Do the manual run from the plan: load `fixtures/sqlserver.sql` into an empty schema, run `karu db import`
      into a temporary folder, run `karu db verify` on the result, start the runtime on it, and edit an order on a
      table that has a trigger. Record the commands and their output in the report.
