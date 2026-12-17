# Tasks: add-sqlserver-migrations

No new ADR. ADR-0047 gains an amendment in group 5. Apply groups do not edit anything under `openspec/`.

## Dependency overview

```text
wave 1:  1  SQL Server alter DDL and conversions (no server); CLI refusal test flipped         (none)
         2  Model: readOnlyConnectionEnv, T-SQL file scan, KARU727 kept for mapped only        (none)
wave 2:  3  Alter scripts on a server; Q9 message                                            (after 1)
         4  Read-only session, read-only login check, column check on SQL Server             (after 2)
wave 3:  5  Wiring: DataSources, runtime startup, error numbers, runtime tests, README, ADR  (after 2, 3, 4)
wave 4:  6  Integration only                                                                 (after every group)
```

That makes five build groups and one integration group, the plan's "about 5". Groups 1 and 2 share no file and run
in either order. Groups 3 and 4 also share no file. The apply loop runs one group at a time, so a wave only says what
may run after what.

### Single owners

Every file belongs to one group per wave:
- **`src/Karu.Data.SqlServer/`:**
  - `SqlServerDdlGenerator.cs`, `SqlServerTypeMapper.cs` and the new `SqlServerConversions.cs`: group 1 in wave 1,
    group 3 in wave 2 (fixes found on a server only).
  - `SqlServerProvider.cs`, `SqlServerConnectionFactory.cs` and the new `SqlServerReadOnlyCheck.cs`: group 4.
- **`tests/Karu.Data.SqlServer.Tests/`:**
  - The `.csproj`, `SharedSupport/TestDb.cs` and `SqlServerTestLogin.cs`: group 4.
  - Groups 1 and 3 only add new test files there; the project picks them up by its default glob.
- **`src/Karu.Data/`:** `Migrations/ScriptWriter.cs` belongs to group 3. `Dialect/Contracts.cs` and
  `Query/SqlQueries/SqlColumnCheck.cs` belong to group 4.
- **`tests/Karu.Data.Providers.Tests/`:** `PlanAllTests.cs` belongs to group 3, `DataSourcesTests.cs` to group 5.
- **`src/Karu.Runtime/`:** `RuntimeHost.cs`, `ApiEndpoints.cs` and `README.md` belong to group 5.

### Shared rules for every group

- **Read first.**
  - AGENTS.md.
  - This change's proposal.md, design.md (the decisions your group names) and `specs/`.
  - `docs/design/karu-sqlserver-plan.md` "Design 3" and "Spike findings" (F9, F11).
  - The PostgreSQL file you mirror. Mirror `src/Karu.Data.PostgreSql` and its tests file by file; do not redesign
    shared code.
- **No `openspec/` edits.** Commit as `add-sqlserver-migrations: group <n>`.
- **Packages.** No new NuGet or npm package.
- **SQLite and PostgreSQL byte-identical (Q8).** Their goldens, `samples/*/migrations/**`, snapshots and stored values
  must not change. Check before reporting; this must print nothing:
  `git diff --stat origin/main -- samples migrations src/Karu.Data.Sqlite src/Karu.Data.PostgreSql 'tests/Karu.Data.Sqlite.Tests/golden' 'tests/Karu.Data.PostgreSql.Tests/golden' 'tests/*/Migrations/golden'`
- **Public docs.** `README.md` and `docs/guide/` are not edited: SQL Server stays "being considered" until S5. Notes go
  in `src/Karu.Runtime/README.md` (group 5).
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

## 1. SQL Server alter DDL and conversions (no server)

Dependencies: none. Wave 1. Design D2, D3, D4.

Files:
- `src/Karu.Data.SqlServer/SqlServerDdlGenerator.cs`
- `src/Karu.Data.SqlServer/SqlServerConversions.cs` (new)
- `src/Karu.Data.SqlServer/SqlServerTypeMapper.cs`
- `tests/Karu.Data.SqlServer.Tests/AlterDdlTests.cs` (new)
- `tests/Karu.Data.SqlServer.Tests/DdlTests.cs`
- `tests/Karu.Data.SqlServer.Tests/golden/alter_product.sqlserver.sql` (new)
- `tests/Karu.Data.SqlServer.Tests/golden/alter_customers.sqlserver.sql` (new)
- `tests/Karu.Cli.Tests/SqlServerMigrationsAddTests.cs`

Test: `dotnet test tests/Karu.Data.SqlServer.Tests --filter "FullyQualifiedName~AlterDdlTests|FullyQualifiedName~DdlTests" && dotnet test tests/Karu.Cli.Tests --filter FullyQualifiedName~SqlServerMigrationsAddTests`

- [ ] 1.1 Add `SqlServerTypeMapper.StorageType(FieldDef)` (the type alone, collation included, no nullability or
  constraint; a reference gets its target key's type) and make the foreign key target text reusable. Verify: a
  `DdlTests` case per field type, including a string reference.
- [ ] 1.2 Write `SqlServerConversions.Expression(old, new, column)` with D3's table, throwing `NotSupportedException`
  for other pairs. Verify: `AlterDdlTests.Cast_expressions` (theory, one row per pair), and a refused pair (review kinds,
  decimal widening).
- [ ] 1.3 Render `AlterTable` in D2's order:
  - held indexes and foreign keys;
  - `sp_rename` for columns, indexes and `fk_` constraints;
  - `ALTER COLUMN` stating type, collation and nullability;
  - replacement for conversions to text and for review conversions;
  - added columns with fill and NOT NULL;
  - foreign keys added after the change;
  - indexes created last;
  - a `GO` line after every statement, `N'...'` literals.

  Remove the S2 refusal. Verify: `AlterDdlTests`, mirroring `tests/Karu.Data.PostgreSql.Tests/AlterDdlTests.cs` test by
  test. It covers the scenarios "Alter DDL for Product on SQL Server" (golden `alter_product.sqlserver.sql`, byte for
  byte) and "Review conversion shape on SQL Server", the golden `alter_customers.sqlserver.sql`, and the
  reference-column rename. It adds a held unique index around a required change, a held foreign key around a reference
  made required, `string` ↔ `enum` restated (D4), and every statement followed by `GO`.
- [ ] 1.4 `DdlTests`: replace the altered-table refusal test with one that checks `Render(AlterTable)` returns text. Keep
  the mapped-entity refusal (S4).
- [ ] 1.5 `SqlServerMigrationsAddTests`: the altered table is now written to every dialect folder, with the same number
  and name. The `sqlserver` script holds `GO` lines and the `sqlite` and `postgresql` scripts are unchanged. This is the
  scenario "Altered table written for every dialect". Keep "New table still written". Verify: the test command above.
- [ ] 1.6 Run the backend gate.

## 2. Model: readOnlyConnectionEnv, T-SQL file scan, KARU727 for mapped entities only

Dependencies: none. Wave 1. Design D7, D8.

Files:
- `schemas/datasources.schema.json`
- `src/Karu.Metamodel/DataSourceDef.cs`
- `src/Karu.Metamodel/SqlQueryDef.cs` (comment only)
- `src/Karu.Model/MetamodelBuilder.cs`
- `src/Karu.Model/Rules/DatasourceRules.cs`
- `src/Karu.Model/Rules/ModelRules.cs`
- `src/Karu.Model/Rules/SqlFileRules.cs`
- `src/Karu.Model/Sql/SqlText.cs`
- `src/Karu.Model/Diagnostics/Codes.cs` (KARU727 comment only)
- `tests/Karu.Model.Tests/SqlTextTests.cs`
- `tests/Karu.Model.Tests/SqlServerRuleTests.cs`
- `tests/Karu.Model.Tests/DatasourcePlatformSchemaTests.cs`
- `tests/Karu.Model.Tests/fixtures/sqlserver-sql-query-refused/` → `sqlserver-sql-query-without-read-only-login/`
  (`git mv`)
- `tests/Karu.Model.Tests/fixtures/sqlserver-sql-query-with-file/`
- new fixtures `sqlserver-sql-file-go/` and `postgresql-read-only-env/`

Test: `dotnet test tests/Karu.Model.Tests`

- [ ] 2.1 Add `readOnlyConnectionEnv` to the schema, to `DataSourceDef` (optional trailing parameter) and to
  `MetamodelBuilder`. Verify: scenario "Declared with sql queries" in `SqlServerRuleTests`, and the allowed-keys message
  in `DatasourcePlatformSchemaTests` updated to list five keys.
- [ ] 2.2 `DatasourceRules.Check(datasources, hasMappedEntity, hasSqlQuery, diags)`:
  - KARU704 for the key on sqlite or postgresql;
  - KARU202 at the data source for a sqlserver data source without the key when the model has sql queries.

  Use D7's messages. Verify: scenarios "Missing with sql queries", "Not needed without sql queries" and "Refused on
  PostgreSQL", through the fixtures and `SqlServerRuleTests`.
- [ ] 2.3 `SqlText.Scan(text, sqlServer: false)`:
  - `[name]` with `]]` as a quoted identifier, and `BatchSeparators` for `GO` lines (with or without a count), both
    only when `sqlServer` is set;
  - the default path unchanged.

  Verify: `SqlTextTests` for scenarios "Escaped bracket" and "Other dialects unchanged". Add `GO` inside a string, a line
  comment, a block comment and brackets (not a separator), `go` and `GO 2` on their own line (separators), and the same
  inputs with `sqlServer: false` giving today's result.
- [ ] 2.4 `SqlFileRules`:
  - remove the KARU727 sql-query branch and the `NotYet` skip, so sqlserver joins the per-dialect KARU327 loop;
  - scan `.sqlserver.sql` with `sqlServer: true`;
  - report KARU327 at each `GO` line.

  Update the KARU727 comment in `Codes.cs` and the `SqlQueryDef.Files` comment. Verify: scenarios "Bracketed table
  name" and "GO refused" (fixture `sqlserver-sql-file-go`). A missing `.sqlserver.sql` gives KARU327 naming the
  `sqlserver` data source. KARU727 for mapped entities is unchanged (`sqlserver-mapped-entity-refused` still passes).
- [ ] 2.5 Rework the fixtures as D8 says. Verify: `ModelLoaderTests.Fixture_reports_exactly_the_expected_diagnostics`
  for every fixture.
- [ ] 2.6 Run the backend gate.

## 3. Alter scripts on a server; Q9 message

Dependencies: after group 1. Wave 2. Design D2, D3, D4, D6, D12.

Files:
- `tests/Karu.Data.SqlServer.Tests/AlterExecutionTests.cs` (new)
- `tests/Karu.Data.SqlServer.Tests/Migrations/AlterRoundTripTests.cs` (new)
- `src/Karu.Data/Migrations/ScriptWriter.cs`
- `tests/Karu.Data.Providers.Tests/PlanAllTests.cs`
- fixes only: `src/Karu.Data.SqlServer/{SqlServerDdlGenerator,SqlServerConversions,SqlServerTypeMapper}.cs` and
  `tests/Karu.Data.SqlServer.Tests/{AlterDdlTests.cs,golden/alter_*.sqlserver.sql}`

Test: `dotnet test tests/Karu.Data.SqlServer.Tests --filter "FullyQualifiedName~Alter" && dotnet test tests/Karu.Data.Providers.Tests && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~CliTests|FullyQualifiedName~SqlServerMigrationsAddTests"`

- [ ] 3.1 `AlterExecutionTests`, mirroring `tests/Karu.Data.PostgreSql.Tests/AlterExecutionTests.cs`. Each generated
  script is applied through `MigrationRunner` on a `TestDb`, and its rows are read back. It covers:
  - int to decimal ("Int to decimal on SQL Server");
  - "Converted to string on SQL Server", with the datetime written as +01:00;
  - optional enum with a default made required;
  - "Required field added to rows";
  - optional to required with missing values, rolled back;
  - "Reference column renamed on SQL Server", checked in `sys.foreign_keys`/`sys.indexes`, with the foreign key still
    refusing a missing brand;
  - "Indexed reference made required";
  - "Value too long for the new column": the migrate result fails naming the script, rows are unchanged and nothing is
    journalled;
  - the golden `alter_product.sqlserver.sql` applied to the sample catalogue, keeping rows;
  - a text column's collation is still `Latin1_General_100_BIN2` after `ALTER COLUMN` (`sys.columns`).

  Verify: the test command above with `KARU_TEST_SQLSERVER` set, none skipped.
- [ ] 3.2 `Migrations/AlterRoundTripTests`, mirroring PostgreSQL's: rows kept after add, rename and unique, and a
  referenced table altered. Verify: same command.
- [ ] 3.3 Fix in the generator, the conversions or the goldens anything the server shows. Record every change against
  design D2/D3 in the report.
- [ ] 3.4 `MultiScriptPlan.AlignmentMessage` gets D6's text. `PlanAllTests` asserts the new full text, which is the
  scenario "PostgreSQL declared after SQLite scripts exist". `CliTests`' `Contains("Regenerate the migrations for all
  declared dialects")` stays green. Verify: the Providers and CLI test commands above.
- [ ] 3.5 Run the backend gate.

## 4. Read-only session, read-only login check, column check on SQL Server

Dependencies: after group 2. Wave 2. Design D9, D10 (the check itself), D11 (column check), D12.

Files:
- `src/Karu.Data/Dialect/Contracts.cs` (one default-bodied member)
- `src/Karu.Data/Query/SqlQueries/SqlColumnCheck.cs` (`LineOf`)
- `src/Karu.Data.SqlServer/SqlServerConnectionFactory.cs`
- `src/Karu.Data.SqlServer/SqlServerProvider.cs`
- `src/Karu.Data.SqlServer/SqlServerReadOnlyCheck.cs` (new)
- `tests/Karu.Data.SqlServer.Tests/Karu.Data.SqlServer.Tests.csproj`
- `tests/Karu.Data.SqlServer.Tests/SharedSupport/Dialect.Sql.cs` (new)
- `tests/Karu.Data.SqlServer.Tests/SharedSupport/TestDb.cs`
- `tests/Karu.Data.SqlServer.Tests/SqlServerTestLogin.cs`
- new in `tests/Karu.Data.SqlServer.Tests/`: `ReadOnlySessionTestsSpecific.cs`, `SqlColumnCheckTestsSpecific.cs`,
  `SqlQueryServiceTestsSpecific.cs`, `ReadOnlyLoginCheckTests.cs`

Test: `dotnet test tests/Karu.Data.SqlServer.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Sql" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Sql"`

- [ ] 4.1 Add `IDialectProvider.CheckReadOnlySession(string? dataSourceName = null) => []`. SQLite and PostgreSQL do not
  override it. Verify: build. No SQLite or PostgreSQL test changes.
- [ ] 4.2 The read-only connection string: in the `SqlServerProvider` and `SqlServerConnectionFactory` constructors,
  plus the internal `Func<string?>` overload. Validate it without echoing it, give it its own pool, clear both pools on
  `Dispose`, and implement `OpenReadOnly()`/`OpenReadOnlySession()` (D9). Verify: `SqlServerConnectionFactoryTests` gains
  "invalid read-only string names no value" and "no read-only string throws".
- [ ] 4.3 `SqlServerReadOnlyCheck` (D10): connect, compare the default schema, run the permission query, with D10's
  messages. `SqlServerProvider.CheckReadOnlySession` calls it. Verify: `ReadOnlyLoginCheckTests` with four logins.
  - `db_datareader` only, same default schema: no problem.
  - The test's own login: refused, naming a permission.
  - A reader with `GRANT INSERT ON catalogue_brand`: refused, naming `INSERT on catalogue_brand`.
  - A reader with another default schema: refused, naming both schemas.
  - A refused login with `Password=secret...`: the message holds no part of the connection string.
- [ ] 4.4 Test logins: `SqlServerTestLogin.CreateReader()` (a login and a user in `db_datareader` with the same default
  schema, dropped with the owner). `TestDb` creates it lazily, through the `Func<string?>` overload, only when a test
  opens a read-only session. Verify: `TestDbTests` gains "no reader login is created unless a read-only session is
  opened" and "the reader is dropped afterwards".
- [ ] 4.5 Link the shared sql-query tests:
  - remove the five "S3" `Compile Remove` lines from the `.csproj`;
  - add `SharedSupport/Dialect.Sql.cs` with T-SQL versions of PostgreSQL's members (`SqlServiceSeed`, `SqlProductSeed`,
    `SqlSessionSeed`, `StampColumn` = `datetimeoffset(3)`, `SqlDataSource()` with `readOnlyConnectionEnv`, and so on);
  - add the three `*Specific` classes mirroring PostgreSQL's, including the scenario "Delete through a CTE refused on
    SQL Server".

  Verify: the shared `ReadOnlySessionTests`, `SqlColumnCheckTests`, `SqlQueryServiceTests` and
  `QueryParameterParityReviewTests` run and pass on SQL Server. `SqlQueryKit` compiles.
- [ ] 4.6 Column check (D11). Check that `CommandBehavior.SchemaOnly` does not run the statement
  (`Dialect.SqlFailsWhenExecuted`). If it does, or if it fails, override `PrepareResultColumns` with
  `sp_describe_first_result_set` and say so in the report. `SqlColumnCheck.LineOf` reads `SqlException.LineNumber` by
  reflection. Verify: `SqlColumnCheckTestsSpecific` covers a misspelled column on line 3 reported at line 3, and a
  statement that fails only when run, which passes the check.
- [ ] 4.7 Run the backend gate.

## 5. Wiring: DataSources, runtime startup, error numbers, runtime tests, README, ADR

Dependencies: after groups 2, 3 and 4. Wave 3. Design D10 (selection and startup), D11 (error number), D13.

Files:
- `src/Karu.Data.Providers/DataSources.cs`
- `src/Karu.Runtime/RuntimeHost.cs`
- `src/Karu.Runtime/ApiEndpoints.cs`
- `src/Karu.Runtime/README.md`
- `docs/adr/0047-sql-server-provider.md`
- `tests/Karu.Data.Providers.Tests/DataSourcesTests.cs`
- `tests/Karu.Runtime.Tests/SqlServerLogin.cs`
- `tests/Karu.Runtime.Tests/SqlServerSqlQueryApiTests.cs` (new)

Test: `dotnet test tests/Karu.Data.Providers.Tests && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~SqlQuery|FullyQualifiedName~SqlServer"`

- [ ] 5.1 `DataSources.Select(..., bool readOnlySession = false)`: for sqlserver with the flag set, read
  `ReadOnlyConnectionEnv` and pass it to the provider. Unset or missing gives `ConnectionVariableUnset`; an invalid
  string gives `InvalidConnectionString` naming only the variable. CLI callers do not pass the flag. Verify:
  `DataSourcesTests` covers unset, invalid with `Password=secret` (absent from the message), "not read without the flag"
  (scenario "Migrate does not need the reader"), and postgresql and sqlite unaffected.
- [ ] 5.2 `RuntimeHost`:
  - pass `readOnlySession: model.SqlQueries.Any()`;
  - after `MigrationStatus.Check` and before `SqlColumnCheck`, run `provider.CheckReadOnlySession(active.Name)` when
    the model has sql queries;
  - problems exit 3.

  Verify: in `SqlServerSqlQueryApiTests`, the scenarios "Reader login accepted", "Login that can write refused" (exit
  3), "Read-only variable unset" (exit 2) and "Read-only secret kept" (neither the captured log nor the message holds
  `secret`).
- [ ] 5.3 `ApiEndpoints.SqlErrorMessage`: an exception whose type is named `SqlException` logs its `Number`, read by
  reflection, as `error code <n>`. Verify: scenario "Failure logged with the error number" (`error code 8134`). The
  existing SQLite and PostgreSQL runtime sql-query tests pass unchanged.
- [ ] 5.4 `SqlServerSqlQueryApiTests`:
  - a factory over a copy of `fixtures/sql-report` whose data source becomes `sqlserver`, with per-test
    `connectionEnv` and `readOnlyConnectionEnv` variables (reader from `SqlServerLogin`);
  - `.sqlserver.sql` files written into the copy;
  - migrated with `karu migrate` logic, as `PgSqlReportRuntimeFactory` does;
  - runs the shared `SqlQueryApiCases`.

  Verify: every shared case passes, none skipped with `KARU_TEST_SQLSERVER` set.
- [ ] 5.5 `src/Karu.Runtime/README.md` SQL Server section, per D13:
  - "Refused until later" keeps mapped entities and the size limits only;
  - new "Changing tables" with the D5 limit and its manual statement;
  - new "sql queries" with the login recipe and the startup checks;
  - the trailing-space note for `unique`, and the Q9 note.

  Verify: `grep -n "later Karu release" src/Karu.Runtime/README.md` names only mapped entities.
- [ ] 5.6 ADR-0047: add `## More Information` with D13's amendment bullet. Do not change its status. Verify: `git diff
  docs/adr` shows only the added section.
- [ ] 5.7 Run the backend gate.

## 6. Integration only

Dependencies: after every group. Wave 4.

Files: none planned. Small fixes only, in the file of the group that owns it, named in the report.

Test: the full gate of `docs/karu-sqlserver.md` with both `KARU_TEST_*` variables set, the frontend gate, and the
licence check.

- [ ] 6.1 Run `openspec validate add-sqlserver-migrations && dotnet build Karu.slnx && dotnet test Karu.slnx`, both
  `validate` commands, `(cd web && npm ci && npm run build && npx playwright test)` and `dotnet run
  tools/licence-check.cs`. Verify: everything passes, and no PostgreSQL or SQL Server test is skipped. Count the
  skipped tests in the trx or console summary.
- [ ] 6.2 Q8 check: the `git diff --stat origin/main -- ...` command of the shared rules prints nothing, and `git diff
  origin/main -- tests/Karu.Data.Sqlite.Tests tests/Karu.Data.PostgreSql.Tests` is empty. Verify: the command output in
  the report.
- [ ] 6.3 The manual check of `docs/karu-sqlserver.md` S3 "Verify":
  - Copy `tests/Karu.Runtime.Tests/fixtures/catalogue-views` to a temporary folder, make `sqlserver` its only data
    source, then `karu migrations add` and `karu migrate`.
  - Add rows through the API, then rename a field, make another one required and change a type.
  - Run `karu migrations add`, read the `sqlserver` script, and run `karu migrate`.

  Verify: the rows are still there and the runtime serves them.
- [ ] 6.4 The manual read-only check: the `sql-report` fixture on SQL Server with `readOnlyConnectionEnv` pointing at
  the `sa` connection string. Verify: the runtime exits 3 naming `sysadmin`, and the output holds no password.
