# Tasks: add-sqlserver-provider

ADR-0047 (Proposed) is written with this proposal. Apply groups do not edit it or anything under `openspec/`.

## Dependency overview

```text
wave 1:  1  Project, packages, licence exception, release bundle terms                  (alone)
wave 2:  2  Provider core: connections, types, DDL, values, test project scaffold  (after 1)
         3  Compiler: TRANSLATE folding, `[` escape, parameter limit               (after 1)
         4  Model: sqlserver data source, platformSchema, KARU727/KARU728          (after 1)
wave 3:  5  Writes, errors, write gate, read snapshot                              (after 2, 3)
         6  Script batches on GO and the placeholder seam; journal SQL             (after 2)
wave 4:  7  Platform tables, sign-in, database checks and schema guards            (after 5, 6)
wave 5:  8  Shared provider tests on SQL Server                                    (after 7)
         9  Wiring: DataSources, CLI refusal, 422 tooManyValues, runtime test, README (after 3, 4, 7)
wave 6: 10  Integration only                                                       (after every group)
```

That makes nine build groups and one integration group, against the "about 8" target. The provider is split into
groups 2, 5 and 7 so that no group needs more than one Sonnet session (150 turns). The apply loop runs one group at a
time, so a wave only says what may run after what.

### Single owners

Every file belongs to one group per wave:
- `src/Karu.Data.SqlServer/SqlServerProvider.cs`:
  - Group 2 creates it and wires every member. Members later groups fill point at stub classes in their own files,
    which throw `NotSupportedException("add-sqlserver-provider group <n>")` or return `[]`.
  - Group 5 owns it in wave 3. Group 7 owns it in wave 4, only if needed. Group 8 owns it in wave 5, for fixes.
- Group 2 creates the stub files listed under each later group, and that later group fills them:
  - `SqlServerMigrationSessionSql.cs` and `SqlServerJournalSql.cs`: group 6.
  - `SqlServerPlatformSql.cs` and `SqlServerDatabaseChecks.cs`: group 7.
  - `SqlServerWriteBuilder.cs` and `SqlServerErrorMapper.cs`: group 5.
- `Karu.slnx`: group 1 adds the src project; group 2 adds the test project.
- `tests/Karu.Data.SqlServer.Tests/Karu.Data.SqlServer.Tests.csproj`: group 2 creates it and links only
  `..\shared\TestSupport.cs`. Group 8 adds the wildcard and the `Compile Remove` list.
- In wave 5, group 8 may edit `src/Karu.Data.SqlServer/*` and group 9 may not. Group 9 reports provider bugs as
  findings instead.

### Shared rules for every group

- **Read first.**
  - AGENTS.md.
  - This change's proposal.md, design.md (the decisions your group names) and `specs/`.
  - `docs/design/karu-sqlserver-plan.md` "Design 2" and "Spike findings".
  - The PostgreSQL file you mirror. Mirror `src/Karu.Data.PostgreSql` file by file; do not redesign shared code.
- **No `openspec/` edits.** Commit as `add-sqlserver-provider: group <n>`.
- **Packages.** Only group 1 adds packages, exactly the two in design D2. No npm change.
- **SQLite and PostgreSQL byte-identical** (Q8). Their goldens, `samples/*/migrations/**`, snapshots and stored values
  must not change. The only golden files that may change are `*.sqlserver.sql` files and new files under
  `tests/Karu.Data.SqlServer.Tests/`. Check before reporting:
  `git diff --stat origin/main -- samples migrations src/Karu.Data.Sqlite src/Karu.Data.PostgreSql 'tests/Karu.Data.Sqlite.Tests/golden/*.sqlite.sql' 'tests/Karu.Data.PostgreSql.Tests/golden' 'tests/*/Migrations/golden'`
  must print nothing.
- **Public docs.** `README.md` and `docs/guide/` keep saying SQL Server is "being considered". Group 1's licence sentence
  is the only README edit. Notes go in `src/Karu.Runtime/README.md` (group 9).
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
  - Pass, fail and skip counts per touched test project, with and without `KARU_TEST_SQLSERVER`.
  - Every place you differed from design.md, with the reason.

## 1. Project, packages, licence exception and release bundle terms

Dependencies: none. Alone in wave 1. Design D2, D3.

Files:
- New `src/Karu.Data.SqlServer/Karu.Data.SqlServer.csproj` and `src/Karu.Data.SqlServer/SqlServerProvider.cs`. The
  provider holds only `public const string DialectName = "sqlserver";` so the project builds.
- `Karu.slnx`.
- `src/Karu.Data.Providers/Karu.Data.Providers.csproj` (project reference only).
- `tests/Karu.Data.Sqlite.Tests/ProjectBoundaryTests.cs`.
- `tools/licences.allow.txt` and `tests/Karu.Tools.Tests/RepositoryLicenceTests.cs`.
- `.github/workflows/release.yml`, `tests/Karu.Tools.Tests/ReleaseWorkflowTests.cs`, `tools/release-smoke.cs` and
  `tools/bundle-readme.txt`. Add any `tools/release-smoke.cs` tests to the existing tools test file that covers it
  (grep `release-smoke` in `tests/Karu.Tools.Tests`).
- `AGENTS.md` and `README.md` (one sentence each, as in D2).

Test: `dotnet test tests/Karu.Tools.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter ProjectBoundaryTests`,
then `(cd web && npm ci) && dotnet run tools/licence-check.cs`, then the backend gate.

- [ ] 1.1 Create the project. Add `Microsoft.Data.SqlClient` 8.0.0 and `Microsoft.Bcl.Cryptography` 10.0.16 with
      `PrivateAssets="compile"`, plus `InternalsVisibleTo Karu.Data.SqlServer.Tests` and
      `EmbeddedResource migrations/sqlserver/*.sql`, and reference `Karu.Data` and `Karu.Data.SqlKata`. Add it to
      `Karu.slnx` and as a ProjectReference of `Karu.Data.Providers`. Verify: `dotnet build Karu.slnx` passes with
      warnings as errors, and there is no NU1903.
- [ ] 1.2 Add both boundary rules to `ProjectBoundaryTests.Allowed`. Verify: the boundary tests pass, and a fixture
      project referencing `Microsoft.Data.SqlClient` outside `Karu.Data.SqlServer` is reported. Add that case beside
      the Npgsql one.
- [ ] 1.3 Add the SNI exception line with D2's reason. Update `RepositoryLicenceTests` to 12 exceptions, inserting the
      new entry in file order, and add an assertion that no other exception names `Microsoft.Data.SqlClient`.
      Verify: `dotnet run tools/licence-check.cs` exits 0 and lists no unused-exception warning for the line.
- [ ] 1.4 Edit `release.yml`: the Windows-only copy of the SNI `LICENSE.txt` to
      `stage/$BUNDLE/Microsoft.Data.SqlClient.SNI.LICENSE.txt` (D3). Pin it in `ReleaseWorkflowTests`. Make
      `tools/release-smoke.cs` require the file for `win-*` bundles and refuse it for the others, and list it in
      `bundle-readme.txt`. Verify: the tools tests pass, including a smoke-check test with a fake win and a fake
      linux bundle folder.
- [ ] 1.5 Add the AGENTS.md "Dependencies" sentence and correct README.md line 42 (D2). Verify:
      `grep -n "being considered" README.md` still shows the databases line unchanged.

## 2. Provider core: connections, types, DDL, values, test project scaffold

Dependencies: after group 1. Wave 2, beside groups 3 and 4. Design D6, D7, D10, D16 (support part).

Files:
- `src/Karu.Data.SqlServer/`:
  - `SqlServerProvider.cs`: every `IDialectProvider` member; constructor `(string? connectionString, string?
    platformSchema = null)`; `IDisposable`.
  - `SqlServerConnectionFactory.cs`, `SqlServerTypeMapper.cs`, `SqlServerDdlGenerator.cs` and
    `SqlServerValueConverter.cs`.
  - Stubs: `SqlServerWriteBuilder.cs`, `SqlServerErrorMapper.cs`, `SqlServerMigrationSessionSql.cs`,
    `SqlServerJournalSql.cs`, `SqlServerPlatformSql.cs` (holding `SqlServerPlatformSql` and
    `SqlServerPlatformMigrationProvider`) and `SqlServerDatabaseChecks.cs`.
- `src/Karu.Data/Dialect/DialectLimits.cs`: the two optional members of D5.
- `Karu.slnx`: the test project.
- New `tests/Karu.Data.SqlServer.Tests/`:
  - `Karu.Data.SqlServer.Tests.csproj`.
  - `SqlServerFactAttribute.cs` and `SqlServerTestLogin.cs`.
  - `SharedSupport/{GlobalUsings,TestDb}.cs` and `TestSupport.cs`.
  - `DdlTests.cs`, `DeclaredIdDdlTests.cs`, `AggregateDdlTests.cs` and `ComputedDdlTests.cs`.
  - `ValueConverterTests.cs` and `TestDbTests.cs`.
  - `Migrations/SampleMigrationTests.cs`, `Migrations/SqliteTypeHandlerIsolationTests.cs` and
    `Migrations/golden/0001_create_catalogue.sql`.
  - `golden/*.sqlserver.sql`.

Test: `dotnet test tests/Karu.Data.SqlServer.Tests`, also with `env -u KARU_TEST_SQLSERVER`, then the backend gate.

- [ ] 2.1 Write `SqlServerProvider`. Set `Limits` to `new(MaxParameters: 2100, MaxDecimalPrecision: 28,
      MaxIndexKeyBytes: 1700, MaxPrimaryKeyBytes: 900)`, and the compiler to
      `new SqlKataQueryCompiler(KataDialect.SqlServer, PlatformNames)`; group 5 passes the parameter limit once
      group 3 has added it. Wire `CheckPlatformSchema` to `SqlServerDatabaseChecks.Check(...)` (stub: `[]`). Make
      `Dispose` clear its pool. Verify: `new SqlServerProvider(null)` renders DDL, and its `Connections.Open()` throws
      `InvalidOperationException`.
- [ ] 2.2 Write `SqlServerConnectionFactory`. Verify: an invalid connection string throws `ArgumentException` in the
      constructor, and a test with a wrong password asserts the error message does not contain the password
      (`[DbFact]`, which builds a connection string with the test login and a wrong password).
- [ ] 2.3 Write `SqlServerTypeMapper` and `SqlServerDdlGenerator` per the D6 table, with named
      `pk_`/`fk_`/`ck_`/`df_` constraints and filtered `ux_` indexes. `AlterTable` throws D5's message, and the
      mapped create throws `NotSupportedException`. Verify: golden DDL tests for Product, Brand, Category (a
      self-reference), a declared uuid id (generated and assigned), a string id, an assigned int id, a composite key,
      an aggregate child and a stored computed field. They match `golden/*.sqlserver.sql`, and the sample's
      `Migrations/golden/0001_create_catalogue.sql` matches byte for byte (`KARU_UPDATE_GOLDEN=1` writes them;
      review each). Also: a test that `Render(AlterTable)` throws with the D5 text.
- [ ] 2.4 Write `SqlServerValueConverter` (D7). Verify: `ValueConverterTests` covers each field type without a server.
      A `[DbFact]` round trip covers decimal 150 to 150.00, precision 28 at scale 4, datetime +01:00 to UTC, date,
      uuid to lower-case text, bool, and `Ärger 😀 ﬁ`. The cloned `SqliteTypeHandlerIsolationTests`, with SQLite
      handlers registered, round-trips a datetime and a uuid key; report which uuid binding D7 needed.
- [ ] 2.5 Write the test scaffold (D16): `SqlServerFactAttribute` and `SqlServerTheoryAttribute`, `GlobalUsings`
      (`DbFact`/`DbTheory`), `SqlServerTestLogin` and `TestDb`, and `TestSupport` forwarding to the linked
      `..\shared\TestSupport.cs`. Verify, in `TestDbTests`:
      - `SCHEMA_NAME()` is the test schema.
      - Two `TestDb`s are separate.
      - After `Dispose` no `t_%` login, user or schema remains.
      - A table's text column has collation `Latin1_General_100_BIN2`, read from `sys.columns`.
      - Without the variable, every server test is skipped and the goldens pass.

## 3. Compiler: TRANSLATE folding, `[` escape and parameter limit

Dependencies: after group 1. Wave 2. Design D9.

Files:
- `src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs`.
- New `src/Karu.Data/Query/TooManyValuesException.cs`.
- `tests/Karu.Data.Sqlite.Tests/GoldenSqlTestsSpecific.cs` and `tests/Karu.Data.Sqlite.Tests/golden/*.sqlserver.sql`
  (SQL Server files only).
- New `tests/Karu.Data.Sqlite.Tests/SqlServerCompilerTests.cs`.

Test: `dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests && dotnet test tests/Karu.Data.Tests`,
then the backend gate.

- [ ] 3.1 Add the SQL Server arm of `ApplyTextMatch`: `translate(...) LIKE @p ESCAPE '\'`, with the ASCII-lowered
      pattern and `[` replaced by `\[` in the bound value. Verify: in `SqlServerCompilerTests` (server-free),
      `contains` compiles to that form, and a value holding `[`, `%`, `_` and `\` binds as `\[`, `\%`, `\_` and `\\`.
      Regenerate `brand_lookup.sqlserver.sql` and every other changed `.sqlserver.sql`; the diff shows only the
      TRANSLATE form. Every `.sqlite.sql` and `.postgresql.sql` file stays unchanged.
- [ ] 3.2 Add the optional `maxParameters` constructor parameter and `TooManyValuesException` with D9's message.
      Verify: with a limit of 10, a `ResolvedQuery` with an `In` of 11 values throws, naming 11 and 10, and one of 10
      compiles. With no limit, 5,000 values compile. The SQLite and PostgreSQL providers construct the compiler
      unchanged (grep).

## 4. Model: sqlserver data source, platformSchema, KARU727 and KARU728

Dependencies: after group 1. Wave 2. Design D4, D5. Specs: model-loading, platform-schema, and the sqlserver-dialect
requirement "Features that come later refused on SQL Server" (validate part).

Files:
- `src/Karu.Model/`:
  - `Rules/DatasourceRules.cs`, `Rules/FieldRules.cs`, `Rules/KeyRules.cs`, `Rules/ModelRules.cs`,
    `Rules/SqlFileRules.cs` and `Rules/StorageRules.cs`.
  - `DialectLimits.cs` and `Diagnostics/Codes.cs`.
- `src/Karu.Metamodel/DataSourceDef.cs` and `src/Karu.Metamodel/SqlQueryDef.cs` (doc text).
- `schemas/datasources.schema.json` (descriptions only).
- `tests/Karu.Model.Tests/RuleAndBuilderTests.cs`, plus new `tests/Karu.Model.Tests/SqlServerRuleTests.cs` and its
  fixture folders under `tests/Karu.Model.Tests/fixtures/` (grep the folder naming of existing `rule-*` fixtures). Any
  fixture with an `expected.txt` is picked up by the generic fixture test.

Test: `dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [ ] 4.1 Add the `sqlserver` shape, so the supported list reads `sqlite, postgresql, sqlserver`. Make
      `CheckPlatformSchema` a per-dialect switch, with the reserved names and 63-byte limit. Verify the scenarios
      "Unsupported dialect", "SQL Server declared", "Schema declared on SQL Server" and "Reserved name on SQL Server"
      (`db_owner`, `sys`, `guest`, `information_schema`). Update `RuleAndBuilderTests.cs:49` to the new list.
- [ ] 4.2 Add `DialectLimits.SqlServer` and the optional members, add KARU727 and KARU728 to `Codes.cs`, and add
      KARU728 in `FieldRules` and `KeyRules`, with `ModelRules` passing `limits` to `KeyRules`. Verify, one test per
      row of D5's table: the unique string at 851 and with no max; the unique enum; the string id at 451; the
      composite key at 1,000 bytes; decimal 30 (KARU703 `sqlserver supports decimal precision up to 28`). The same
      model with only sqlite and postgresql loads clean.
- [ ] 4.3 Add KARU727 for `kind: sql` queries in `SqlFileRules`, with no KARU327 for `.sqlserver.sql`, and for mapped
      entities in `StorageRules`. Verify the scenarios "SQL query refused" and "Mapped entity refused", using a
      fixture copy of the legacy-orders storage with a sqlserver data source. `samples/backoffice` and
      `samples/legacy-orders` stay valid.

## 5. Writes, errors, write gate and read snapshot

Dependencies: after groups 2 and 3. Wave 3, beside group 6. Design D8, D9 (limit value), D11.

Files:
- `src/Karu.Data.SqlServer/SqlServerProvider.cs` (sole owner in wave 3), `SqlServerWriteBuilder.cs` and
  `SqlServerErrorMapper.cs`.
- New `src/Karu.Data.SqlServer/SnapshotReadTransaction.cs`.
- New in `tests/Karu.Data.SqlServer.Tests/`:
  - `WriteGoldenSqlTests.cs`, `Records/WriteTests.cs`, `ErrorMapperTests.cs`.
  - `TransactionTests.cs`, `TextMatchTests.cs`, `ParameterLimitTests.cs`.
  - `DeclaredKeyTests.cs` and `golden/*_write_*.sqlserver.sql`.

Test: `dotnet test tests/Karu.Data.SqlServer.Tests`, then the backend gate.

- [ ] 5.1 Write `SqlServerWriteBuilder` (D8). Verify: write goldens for insert (identity, uuid generated, string
      assigned, composite), update, soft delete and hard delete. A server test covers "Two inserts", "Table with a
      trigger" (the test adds an AFTER INSERT trigger that writes another table) and "Injection attempt in a value".
- [ ] 5.2 Write `SqlServerErrorMapper` (D8). Verify, on the server: "Duplicate SKU", "Soft-deleted SKU reused",
      "Duplicate assigned string id", a foreign key violation mapped to the reference field, and "Unique value
      differing by a trailing space" (Q6). Add a server-free parser test on the three message shapes.
- [ ] 5.3 Add the write gate (D11). Verify: "Gate held by another writer" (200 ms timeout, failing with
      `ApprovalBusyException` after 150–1,500 ms, transaction rolled back) and "Gate released on rollback".
- [ ] 5.4 Add `SnapshotReadTransaction` and `BeginReadTransaction`. Verify: "Reader does not block" (a writer holds an
      uncommitted change and the snapshot read returns at once). "Isolation does not leak" reads
      `transaction_isolation_level` from `sys.dm_exec_sessions` for `@@SPID` on the next pooled connection, expecting
      2 (`READ COMMITTED`). The same holds after a rollback and after dispose without commit.
- [ ] 5.5 Pass `Limits.MaxParameters` to the compiler. Verify `ParameterLimitTests`: a list query binding exactly
      `MaxParameters` values runs on the server, and one more throws `TooManyValuesException` before the server
      sees it (no statement reaches the server). If 2,100 fails on the server, set `MaxParameters` to the largest
      count that runs and report it (D9).
- [ ] 5.6 Add `TextMatchTests` on the server: "ASCII letters ignore case", "Non-ASCII letters keep case", "Brackets are
      literal" and "Wildcards are literal". Add `DeclaredKeyTests`: create, read, update and delete on managed
      entities with uuid, string and composite keys, plus a list ordered by a uuid key that follows SQL Server's
      byte order (F11).

## 6. Script batches on GO, the placeholder seam, and the journal SQL

Dependencies: after group 2. Wave 3. Design D14, D15 (journal).

Files:
- `src/Karu.Data/Dialect/Contracts.cs`: `IMigrationSessionSql.Batches`, default `[script]`, and the
  `CheckPlatformSchema` doc comment from D12.
- `src/Karu.Data/Migrations/MigrationRunner.cs`.
- `src/Karu.Data/Platform/PlatformContracts.cs`: the runner loop and checksum, and
  `IPlatformMigrationProvider.Prepare` with the default `sql`.
- `src/Karu.Data.SqlServer/SqlServerMigrationSessionSql.cs` and `SqlServerJournalSql.cs`.
- New `tests/Karu.Data.SqlServer.Tests/Migrations/{BatchSplitterTests,MigrationRunnerTests,JournalTests}.cs`.
- New `tests/Karu.Data.Tests/MigrationBatchSeamTests.cs`: the default seams, with a fake provider.

Test: `dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.SqlServer.Tests && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests`,
then the backend gate.

- [ ] 6.1 Add the shared seams with no-change defaults. Verify: `MigrationBatchSeamTests` shows a provider without
      overrides runs each script as one command, and the platform checksum is taken over the unprepared text. Every
      SQLite and PostgreSQL migration and platform-migration test passes unchanged.
- [ ] 6.2 Write `SqlServerMigrationSessionSql.Batches` (D14). Verify, server-free, in `BatchSplitterTests`:
      - lower and mixed case `go`, and surrounding spaces;
      - `GO` inside a multi-line string, a `--` comment, a nested `/* /* */ */` comment and a `[GO]` identifier;
      - `N'...'` with `''`;
      - empty batches dropped;
      - `GO 2` refused with the line number.
- [ ] 6.3 Write `SqlServerJournalSql`, including creating a missing platform schema for `karu_migrations`. Verify, on
      the server (`MigrationRunnerTests`):
      - "Add and fill across a batch" (table, `GO`, `CREATE VIEW`, with the journal checksum of the full text);
      - "Failing second batch" (no table, no journal row);
      - "GO inside a string";
      - a second `karu migrate` run applies nothing.

## 7. Platform tables, sign-in, database checks and schema guards

Dependencies: after groups 5 and 6. Wave 4. Design D12, D13.

Files:
- New `src/Karu.Data.SqlServer/migrations/sqlserver/0007_platform.sql`.
- `src/Karu.Data.SqlServer/SqlServerPlatformSql.cs` and `SqlServerDatabaseChecks.cs`.
- New `src/Karu.Data.SqlServer/SqlServerPlatformSchemaGuard.cs`.
- `src/Karu.Data.SqlServer/SqlServerProvider.cs` (only if wiring needs it).
- New in `tests/Karu.Data.SqlServer.Tests/`:
  - `PlatformMigrationTests.cs` and `PlatformSqlTests.cs`.
  - `PlatformSchemaTests.cs` and `PlatformSchemaGuardTests.cs`.
  - `DatabaseCheckTests.cs` and `UserStoreConcurrencyTests.cs`.

Test: `dotnet test tests/Karu.Data.SqlServer.Tests`, then the backend gate.

- [ ] 7.1 Write `0007_platform.sql` with D13's tables, rewrites, sizes and constraint names, every table written
      `$(karu_schema).`. Verify, in `PlatformMigrationTests` on the server:
      - "Fresh database": 16 tables, and the journal's only row is version 7.
      - A second start applies nothing.
      - Each rewritten check refuses what PostgreSQL's refuses and accepts what it accepts:
        - `rule`: `any`, `all` and `atLeast 2` are accepted; `atLeast 0`, `atLeast x` and `atLeast 2x` are refused.
        - both-or-neither on `target_record_key`.
        - `Sent`/`sent_at`.
        - `Running`/`finished_at`.
        - `escalate_*`.
      - A 450-character `record_key` with a 256-character `request_key` inserts into `karu_command_request`.
- [ ] 7.2 Write `SqlServerPlatformSql` and `SqlServerPlatformMigrationProvider`: `Insert`, `UpsertUser`, the
      initialization lock, the journal, and `Prepare`. Verify:
      - "Two first sign-ins at once": two connections, released by a barrier, give one row and the same id. Repeat
        20 times.
      - `PlatformSqlTests` pins the insert and upsert SQL text, server-free.
      - The audit, notification and job platform inserts return ids.
- [ ] 7.3 Write `SqlServerDatabaseChecks` (version, then snapshot, then the guards) and `SqlServerPlatformSchemaGuard`.
      Verify:
      - "Snapshot isolation off": the test creates its own database `t_<guid>`, with snapshot off and dropped
        afterwards; `MigrationRunner` refuses with the `ALTER DATABASE [..]` line and no table is created.
      - "Snapshot isolation on".
      - The version message, by unit-testing the formatter with 14.
      - "Platform schema declared".
      - "Existing install opts in", with the `ALTER SCHEMA "karu" TRANSFER` line.
      - "Two histories".
      - "Platform schema is the default schema".
- [ ] 7.4 Add `PlatformSchemaTests` "Features work end to end": approvals, audit, notifications, a job and an
      idempotent command repeat on a provider with a platform schema. Build them from the shared fixtures the
      PostgreSQL `PlatformSchemaTests` uses (grep it), adapted to `TestDb`. No relation `karu_%` may be left in the
      default schema.

## 8. Shared provider tests on SQL Server

Dependencies: after group 7. Wave 5, beside group 9. Design D16.

Files:
- `tests/Karu.Data.SqlServer.Tests/Karu.Data.SqlServer.Tests.csproj`: the wildcard
  `<Compile Include="..\shared\**\*.cs" Link="shared\%(RecursiveDir)%(Filename)%(Extension)" />`, the
  `condition-cases.json` item, and the commented `Compile Remove` list.
- New `tests/Karu.Data.SqlServer.Tests/SharedSupport/Dialect*.cs`. Mirror the PostgreSQL project's partials, except
  `Dialect.Sql.cs` and `Dialect.Mapped.cs`.
- Fixes in `src/Karu.Data.SqlServer/*` for failures the shared tests reveal. Shared tests and other projects'
  `src/` are not edited; report anything outside the provider as a finding.
- Any `*Specific.cs` in this project for a shared test whose expected value differs on SQL Server (S1 pattern, D6 of
  share-provider-tests).

Test: `dotnet test tests/Karu.Data.SqlServer.Tests`, with and without `KARU_TEST_SQLSERVER`, then the backend gate.

- [ ] 8.1 Add the wildcard and the D16 `Compile Remove` list, with each line commented "S3 add-sqlserver-migrations"
      or "S4 add-sqlserver-existing-databases". Verify: the project builds. Report every extra file that had to be
      removed, with the reason; there should be none beyond D16's list.
- [ ] 8.2 Write the `Dialect` partials:
      - `Name` `sqlserver` and `GoldenFile` `.sqlserver.sql`.
      - `IdColumn` `bigint IDENTITY(1,1) PRIMARY KEY` and `TimestampColumn` `datetimeoffset(3)`.
      - `ResetIdentity`/`SetNextId` via `DBCC CHECKIDENT`.
      - A T-SQL `FailingTrigger`/`DropTrigger`.
      - `EscalationQueryDialects` with `KataDialect.SqlServer`.
      - The golden, approval and query members.
      Verify: `DialectTests` passes, and `KARU_UPDATE_GOLDEN=1` writes every shared golden under this project's
      `golden/`. Review each one; none may differ from the group 2/3/5 files of the same name.
- [ ] 8.3 Run the whole project on the server and fix provider failures in `src/Karu.Data.SqlServer`. Verify: 0
      failed, and 0 skipped apart from the two pinned skipped `ApprovalCancellationTests.Reentry_...` tests (as in
      the other projects). List each fix. Assert the parity hazards in a `SortParityTestsSpecific` class:
      - NULL order matches SQLite's.
      - F5: `😀` sorts before `ﬁ` on SQL Server.

## 9. Wiring: DataSources, CLI refusal, 422 tooManyValues, runtime test and README

Dependencies: after groups 3, 4 and 7. Wave 5, beside group 8. Design D5 (alter refusal), D9 (mapping), D15, D16
(runtime), D17.

Files:
- `src/Karu.Data.Providers/DataSources.cs` and `tests/Karu.Data.Providers.Tests/DataSourcesTests.cs`.
- `src/Karu.Cli/Program.cs` (`migrations add` catch), plus a test in the CLI test file that covers `migrations add`
  refusals (grep `unsupported schema changes` in `tests/Karu.Cli.Tests`).
- `src/Karu.Runtime/ApprovalErrors.cs`, with a mapping test beside its existing tests (grep `ApprovalErrors` in
  `tests/Karu.Runtime.Tests`).
- `tests/Karu.Runtime.Tests/fixtures/catalogue-views/infra/datasources.yaml` and new
  `.../migrations/sqlserver/0001_create_catalogue.sql`.
- New `tests/Karu.Runtime.Tests/SqlServerViewApiTests.cs`, mirroring `PostgresViewApiTests.cs`, with a small SQL
  Server runtime factory in its own file.
- `src/Karu.Runtime/README.md` ("Run on SQL Server").

Test: `dotnet test tests/Karu.Data.Providers.Tests && dotnet test tests/Karu.Cli.Tests && dotnet test tests/Karu.Runtime.Tests`,
then the backend gate.

- [ ] 9.1 Add the `sqlserver` arms of `Dialects`, `Probe`, `Select` and `Known` (D15). Verify the `DataSourcesTests`
      cases:
      - Selection of a sqlserver source.
      - "Variable unset" (exit-2 kind `ConnectionVariableUnset`).
      - An invalid connection string.
      - `--database` refused.
      - `Known` holds `sqlserver` 28/1700/900.
      - `:123` updated to `sqlite, postgresql, sqlserver`.
- [ ] 9.2 Catch `NotSupportedException` around `PlanAll` in `migrations add`. Verify "Altered table refused" (exit 1,
      D5 text, no new file in any dialect folder) and "New table still allowed" (each folder, `sqlserver` included,
      gains `0002_<name>.sql`), on a temp copy of a fixture with sqlite and sqlserver data sources.
- [ ] 9.3 Map `TooManyValuesException` to 422 `tooManyValues` in `ApprovalErrors.Map`. Verify: a runtime test against
      SQLite with a fake compiler limit, or a unit test of `Map`, gives 422, the code and D9's message. On SQL Server,
      the scenario "Too many ids in one request" runs through the API in `SqlServerViewApiTests`, if a list endpoint
      can bind more than the limit; otherwise report that the unit test covers it.
- [ ] 9.4 Add the sqlserver data source and migration script to the `catalogue-views` fixture. The script is rendered
      by `karu migrations add` on a temp copy, or by the SQL Server DDL generator, and is byte-identical to that
      output. Add `SqlServerViewApiTests` (create, edit, filter with `contains`, list views, delete).
      Verify:
      - The tests pass with `KARU_TEST_SQLSERVER` and are skipped without it.
      - `ViewApiTests` and `PostgresViewApiTests` still pass.
      - The fixture's snapshot and other folders are unchanged.
- [ ] 9.5 Write the README section (D17). Verify: each command in it runs as written against the local container,
      including the snapshot `ALTER DATABASE` and `karu migrate` on a temp copy of `catalogue-views`. Report the
      transcript.

## 10. Integration only

Dependencies: after every group. Wave 6. No new tests or docs.

- [ ] 10.1 Run the full backend gate with both `KARU_TEST_*` variables, plus
      `(cd web && npm ci && npm run build && npx playwright test)` and `dotnet run tools/licence-check.cs`. Verify: 0
      failed. No PostgreSQL or SQL Server test is skipped apart from the pinned `ApprovalCancellationTests.Reentry_...`
      skips; count them per project from the trx or console summary and fail the group otherwise.
- [ ] 10.2 Run the byte-identity check from the shared rules over the whole branch (`git diff --stat origin/main`).
      Verify: no SQLite or PostgreSQL golden, sample script or snapshot changed. List every changed
      `.sqlserver.sql` file in `tests/Karu.Data.Sqlite.Tests/golden/`.
- [ ] 10.3 Walk through the plan's "After S2" check: copy `tests/Karu.Runtime.Tests/fixtures/catalogue-views` to a
      temp folder, delete its `migrations/`, make `sqlserver` its only data source, run `karu migrations add` and
      `karu migrate`, start the runtime, and create, edit, filter and delete a product through the API. Verify:
      record the commands and HTTP status codes in the report. Nothing is committed from the temp folder.
- [ ] 10.4 `git grep -n "Password=\*\|Karu-dev-2019"` shows the development password only in `tasks.md`,
      `src/Karu.Runtime/README.md` and `docs/karu-sqlserver.md`. `git grep -n "being considered" README.md docs/guide`
      is unchanged from `origin/main`.
