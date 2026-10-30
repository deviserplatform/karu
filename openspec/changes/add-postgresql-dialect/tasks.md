# Tasks: PostgreSQL dialect

Dependency overview (a wave is every group whose dependencies are done):

- Group 1: no dependency
- Group 2: no dependency
- Group 3: after group 1
- Group 4: after group 3
- Group 5: after groups 2 and 3
- Group 6: after group 5
- Group 7: after group 5
- Group 8: after groups 4, 6 and 7

Waves: {1, 2}, {3}, {4, 5}, {6, 7}, {8}.

Shared rules for every group: read proposal.md, design.md and the delta specs first; follow AGENTS.md; the only
new package allowed is `Npgsql` 10.0.3 (group 3); never edit `openspec/`; `TreatWarningsAsErrors` is on; keep
existing constructors and method signatures source-compatible (new parameters optional, old overloads kept) so
projects outside the group compile untouched. Tests that copy model folders or create PostgreSQL schemas clean
up on teardown. Never print or commit a connection string other than the documented development one. Commit as
`add-postgresql-dialect: group <n>`.

PostgreSQL test server: the podman container `karu-postgres` (design D8). Start it with
`podman start karu-postgres` (create it with the design D8 command if missing). Groups that list
`KARU_TEST_POSTGRES` in their test command must run their tests with it set and report in their notes how many
PostgreSQL tests ran and how many were skipped.

Backend gate for every group: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test Karu.slnx`.

## 1. Shared provider parts out of the SQLite project

Files: new `src/Karu.Data.SqlKata/{Karu.Data.SqlKata.csproj,SqlKataQueryCompiler.cs}` (moved from
`src/Karu.Data.Sqlite/SqlKataQueryCompiler.cs`); `src/Karu.Data.Sqlite/{Karu.Data.Sqlite.csproj,SqliteProvider.cs,SqliteValueConverter.cs}`;
delete `src/Karu.Data.Sqlite/ValueConversionException.cs`; new `src/Karu.Data/Dialect/{StorageValues,ValueConversionException}.cs`;
`Karu.slnx`; `tests/Karu.Data.Sqlite.Tests/{Karu.Data.Sqlite.Tests.csproj,GoldenSqlTests.cs,ValueConverterTests.cs,ProjectBoundaryTests.cs}`.
No behaviour change: every golden file stays byte-identical.

Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests && git diff --exit-code -- tests/Karu.Data.Sqlite.Tests/golden tests/Karu.Data.Sqlite.Tests/Migrations/golden`, then the backend gate.

- [x] 1.1 Create `Karu.Data.SqlKata` (references `SqlKata` 4.0.1 `PrivateAssets="compile"` and `Karu.Data`), move `SqlKataQueryCompiler` and `KataDialect` there as public types in namespace `Karu.Data.SqlKata` (design D1), point `Karu.Data.Sqlite` at it and drop its SqlKata reference, add the project to `Karu.slnx`; verify `GoldenSqlTests` pass unchanged against the moved compiler
- [x] 1.2 Move `ValueConversionException` to `Karu.Data.Dialect` and extract `StorageValues` (design D2) from `SqliteValueConverter`; verify `ValueConverterTests` pass with only `using` changes
- [x] 1.3 Rewrite `ProjectBoundaryTests` as the package → allowed-project table of design D1 (including `Npgsql` → `Karu.Data.PostgreSql`, which does not exist yet) and require `PrivateAssets="compile"` or `all` on every allowed driver/SqlKata reference; verify with the existing synthetic-csproj test plus two new ones: `Npgsql` added to `Karu.Data.Sqlite` is reported, and `SqlKata` without `PrivateAssets` in `Karu.Data.SqlKata` is reported

## 2. Infrastructure model: named data sources

Files: `schemas/datasources.schema.json`; `src/Karu.Metamodel/{DataSourceDef,AppModel}.cs`;
`src/Karu.Model/{DialectLimits,ModelLoader,MetamodelBuilder}.cs`, `src/Karu.Model/Rules/{DatasourceRules,FieldRules,ModelRules}.cs`,
`src/Karu.Model/Diagnostics/Codes.cs`, `src/Karu.Model/Schema/SchemaCheck.cs` (only if needed for readable
`oneOf` messages); `tests/Karu.Model.Tests/**` (fixtures under `fixtures/`; change `rule-dialect-not-sqlite` to
an unknown dialect), `tests/Karu.Metamodel.Tests/**`. Do not change `samples/backoffice`, `src/Karu.Cli` or
`src/Karu.Runtime`.

Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [x] 2.1 Extend the datasources schema to named entries with the sqlite and postgresql shapes (design D6); verify `SchemaKeywordTests` still pass and a fixture with `connection:` gives an unknown-key error at `connection` listing `dialect` and `connectionEnv`
- [x] 2.2 Update `DatasourceRules`: unknown dialect (KARU702, message lists `sqlite, postgresql`), keys of the other dialect (KARU704), missing `default` (KARU705); verify with one fixture per model-loading "Datasource declaration" scenario, including "SQLite and PostgreSQL declared" loading with no diagnostics
- [x] 2.3 Add `DataSourceDef.ConnectionEnv` and `AppModel.DataSources` (declaration order; `DataSource` stays the `default` entry) and build them in `MetamodelBuilder`; verify with a Model test that the two-entry fixture yields both definitions in order
- [x] 2.4 Add `DialectLimits.PostgreSql` (28) and the `IReadOnlyList<DialectLimits>` loader/builder overloads (old single-limits overloads kept as wrappers), checking precision against every declared dialect (design D6); verify with the three "Dialect limits checked at load" scenarios

## 3. PostgreSQL provider without a server (after group 1)

Files: new `src/Karu.Data.PostgreSql/{Karu.Data.PostgreSql.csproj,PostgreSqlProvider,PostgreSqlConnectionFactory,PostgreSqlTypeMapper,PostgreSqlDdlGenerator,PostgreSqlValueConverter,PostgreSqlWriteBuilder,PostgreSqlErrorMapper,PostgreSqlJournalSql}.cs`;
`src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs` (PostgreSQL text match, design D5); `Karu.slnx`; new
`tests/Karu.Data.PostgreSql.Tests/{Karu.Data.PostgreSql.Tests.csproj,TestSupport.cs,PostgresFactAttribute.cs,PgSchema.cs,DdlTests.cs,GoldenSqlTests.cs,ValueConverterTests.cs}`
and `tests/Karu.Data.PostgreSql.Tests/golden/`; move `tests/Karu.Data.Sqlite.Tests/golden/*.postgresql.sql` there and
drop the PostgreSQL cases from `tests/Karu.Data.Sqlite.Tests/GoldenSqlTests.cs`.

Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.PostgreSql.Tests && dotnet test tests/Karu.Data.Sqlite.Tests`, then the backend gate.

- [x] 3.1 Create the project with `Npgsql` 10.0.3 `PrivateAssets="compile"` and the provider parts of design D3 and D4 (type mapper, DDL generator, value converter, write builder, error mapper, journal SQL, connection factory over `NpgsqlDataSource`, provider with limits 65535/28 and a no-op `RegisterTypeHandlers`); verify the boundary test from group 1 passes with the new project
- [x] 3.2 Add the PostgreSQL `contains`/`startsWith` rendering (`translate` + ASCII-lowered pattern, design D5) to `SqlKataQueryCompiler`; move the PostgreSQL goldens, regenerate them with `KARU_UPDATE_GOLDEN=1`, and check that only `brand_lookup.postgresql.sql` and `product_join_query.postgresql.sql` changed and only in their text-match clause; verify `GoldenSqlTests` in both test projects
- [x] 3.3 Golden DDL for Product (`golden/create_product.postgresql.sql`) built from the same code-built catalogue model as the SQLite `DdlTests`; verify the postgresql-dialect "Create-table DDL for Product" scenario
- [x] 3.4 `ValueConverterTests` for `ToDb` of every field type (types bound per design D3, decimal scale and digit rejection, enum check, datetime as offset-0 `DateTimeOffset`) and `FromDb` from the driver's types (`long`, `int`, `decimal`, `bool`, `DateOnly`, `DateTime` for date, UTC `DateTime`); verify without a server
- [x] 3.5 Add `[PostgresFact]`/`[PostgresTheory]` (skip when `KARU_TEST_POSTGRES` is unset) and the `PgSchema` fixture (design D8) with one smoke test that opens a connection in a fresh schema; verify it is reported as skipped without the variable and passes with it

## 4. PostgreSQL provider against a server (after group 3)

Files: `tests/Karu.Data.PostgreSql.Tests/**` only (new `QueryAndWriteTests.cs`, `JournalTests.cs`,
`Records/RecordServiceTests.cs`, `Records/ReferenceRecordServiceTests.cs`, `Migrations/MigrationRunnerTests.cs`,
`TextMatchTests.cs`); production fixes inside `src/Karu.Data.PostgreSql/` if a test exposes a bug.

Test command: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test tests/Karu.Data.PostgreSql.Tests`, then the backend gate (with and without the variable).

- [x] 4.1 Port the database-touching cases of the SQLite `QueryAndWriteTests` and `JournalTests` to PostgreSQL (design D8), plus the injection, two-inserts, duplicate-SKU and soft-deleted-SKU scenarios; verify with the server
- [x] 4.2 Port `Records/RecordServiceTests` and `Records/ReferenceRecordServiceTests` (paging, sort, conditions, references, lookups, live rows only), plus the decimal-28-digits, decimal-scale and UTC-datetime round-trip scenarios; verify with the server
- [x] 4.3 `TextMatchTests` for the three "ASCII-only case folding" scenarios through the record service lookup; verify with the server
- [x] 4.4 Port `Migrations/MigrationRunnerTests` (apply, twice, failing script rolled back, hand-edited script with seed row) and add a test that a PostgreSQL insert with a datetime succeeds after `SqliteProvider.RegisterTypeHandlers()` in the same process; verify with the server

## 5. Provider selection and migrations for several dialects (after groups 2 and 3)

Files: new `src/Karu.Data.Providers/{Karu.Data.Providers.csproj,DataSources.cs}`; `src/Karu.Data/Migrations/{MigrationStatus,MigrationRunner,ScriptWriter}.cs`;
`Karu.slnx`; new `tests/Karu.Data.Providers.Tests/**`; `tests/Karu.Data.Sqlite.Tests/Migrations/{MigrationStatusTests,ScriptWriterTests,MigrationRunnerTests}.cs`.
Do not touch `src/Karu.Cli`, `src/Karu.Runtime` or `samples/`.

Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Providers.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Migrations"`, then the backend gate.

- [x] 5.1 Create `Karu.Data.Providers.DataSources` with `Known`, `Select` and `Probe` (design D6); verify with tests for: default selected, `KARU_DATASOURCE` and explicit name precedence, unknown name listing declared names, unset `connectionEnv` variable named in the message, `--database` refused for postgresql, SQLite file resolved against the model root
- [x] 5.2 Add `ScriptWriter.PlanAll` with the alignment check (design D7); verify with tests for: two dialects get the same number and name, only-SQLite declared writes one script, PostgreSQL folder missing next to SQLite `0001` is refused naming the script, nothing changed gives no scripts
- [x] 5.3 `MigrationStatus.Check` reports `Unreachable` when the connection cannot be opened (design D7) and skips the journal checks; verify with a test using a PostgreSQL provider pointing at `Host=127.0.0.1;Port=1;Timeout=2` that exactly one problem names the data source and that the message contains no `Password=` text
- [x] 5.4 Make `UnknownScriptMessage` dialect-aware (SQLite text unchanged; PostgreSQL "drop and recreate the database") and have `MigrationRunner` pass the dialect; verify the existing SQLite tests unchanged plus a unit test of the PostgreSQL text

## 6. CLI: --datasource and every declared dialect (after group 5)

Files: `src/Karu.Cli/{Karu.Cli.csproj,Program.cs}`; `tests/Karu.Cli.Tests/**` (copy-based fixtures; do not
change `samples/backoffice`).

Test command: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test tests/Karu.Cli.Tests`, then the backend gate.

- [ ] 6.1 Reference `Karu.Data.Providers` instead of building `SqliteProvider` directly; `validate` and every command load with `DataSources.Known`; usage text lists `--datasource <name>` for `migrate`; verify the existing CLI tests and a validate test on a fixture declaring both dialects
- [ ] 6.2 `migrations add` uses `PlanAll` over the declared dialects' probes and prints every script path then the snapshot path; verify the schema-migrations "First migration for the pilot" scenario on a copied sample whose `infra/datasources.yaml` adds the `postgres` entry and whose `migrations/` is deleted, plus "Only SQLite declared" and the alignment refusal
- [ ] 6.3 `migrate` takes `--datasource`, falls back to `KARU_DATASOURCE`, refuses `--database` on postgresql (exit 2) and reports unknown names and unset variables (exit 1); verify each scenario of "Apply pending scripts with a journal", with "Migrate a PostgreSQL database" as a `[PostgresFact]` in a fresh schema (the test sets the data source's `connectionEnv` variable to the schema's connection string)

## 7. Runtime: --datasource and PostgreSQL startup (after group 5)

Files: `src/Karu.Runtime/{Karu.Runtime.csproj,RuntimeOptions.cs,RuntimeHost.cs}`; `tests/Karu.Runtime.Tests/**`
(fixtures copy-based; do not change `samples/backoffice`).

Test command: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test tests/Karu.Runtime.Tests`, then the backend gate.

- [ ] 7.1 `RuntimeOptions` parses `--datasource` / `KARU_DATASOURCE`; `RuntimeHost` selects the provider through `DataSources.Select`, registers its type handlers, runs `MigrationStatus.Check` with the data source name and logs the dialect; startup option errors exit 2, migration problems (including unreachable) exit 3; verify option-parsing tests and the "Server unreachable" scenario (no server needed)
- [ ] 7.2 `TestSupport.GenerateMigrations` uses `DataSources.Probe` for each declared dialect; verify the existing runtime tests unchanged
- [ ] 7.3 `[PostgresFact]` API tests: a copied fixture with a `postgres` entry, migrated into a fresh schema, serves list, create (201, then for a duplicate SKU the same status and error body as the SQLite API test), named query and lookup with the same JSON as the SQLite tests, and the start-up log names dialect `postgresql`; plus "Connection string with a password": a refused login exits non-zero and neither log nor message contains the password; verify with the server

## 8. Sample backoffice on both databases, docs (after groups 4, 6 and 7)

Files: `samples/backoffice/infra/datasources.yaml`; new `samples/backoffice/migrations/postgresql/0001_create_catalogue.sql`;
new `tests/Karu.Data.PostgreSql.Tests/Migrations/{golden/0001_create_catalogue.sql,SampleMigrationTests.cs}`;
`tests/Karu.Model.Tests/PilotModelTests.cs`; `tests/Karu.Cli.Tests/CliTests.cs`, `tests/Karu.Runtime.Tests/**` (only
sample-based assertions that change); `docs/adr/0021-database-dialect-provider.md`, `docs/design/karu-design-plan.md`,
`src/Karu.Runtime/README.md`, `AGENTS.md` (Build and test section only).

Test command: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && git diff --exit-code -- samples/backoffice/migrations/sqlite samples/backoffice/migrations/model-snapshot.json`, then `cd web && npm ci && npm run build && npx playwright test`.

- [ ] 8.1 Add the `postgres` entry to the sample (design D9) and generate `migrations/postgresql/0001_create_catalogue.sql` as design D9 describes; copy it byte for byte to the new golden; verify the SQLite script and snapshot are unchanged (`git diff --exit-code`) and `karu validate samples/backoffice` prints `model is valid`
- [ ] 8.2 `PilotModelTests` asserts both data sources; `SampleMigrationTests` checks the sample's PostgreSQL script equals the golden and, as a `[PostgresFact]`, that `karu migrate --datasource postgres` on a copy applies it to a fresh schema and the runtime then starts on it; verify with the server
- [ ] 8.3 Docs (design D10): amend ADR-0021, update the design plan, add "Run on PostgreSQL" (podman command, `KARU_POSTGRES_CONNECTION`, migrate, run, the hand-verification curl list) and `--datasource` to `src/Karu.Runtime/README.md`, and add the optional `KARU_TEST_POSTGRES` line to `AGENTS.md`; verify by following the README section by hand against the podman container and recording the curl results in the group notes
- [ ] 8.4 Full run with `KARU_TEST_POSTGRES` set: backend gate, model validation and Playwright all green, and the test output shows zero skipped PostgreSQL tests; verify with the test command above
