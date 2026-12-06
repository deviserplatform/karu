# Tasks: add-platform-schema

Start after the decision-maker accepts ADR-0043 (`docs/adr/0043-platform-tables-in-a-postgresql-schema.md`).

## Dependency overview

```text
wave 1:  1 Setting, schema and rules (no dependency)
         2 PlatformNames through the shared platform code (no dependency)
wave 2:  3 PostgreSQL provider: qualified names and schema creation (after 1, 2)
wave 3:  4 Startup guard and karu migrate (after 3)
wave 4:  5 End-to-end PostgreSQL tests and the mapped sample (after 4)
         6 Docs (after 4)
wave 5:  7 Integration only (after 5, 6)
```

The groups of one wave own disjoint files. Single owners: `src/Karu.Model/Diagnostics/Codes.cs`, `schemas/` and
`samples/legacy-orders/infra/` (group 1); `src/Karu.Data/Platform/` and `src/Karu.Data.SqlKata/` (group 2);
`src/Karu.Data.PostgreSql/` and `src/Karu.Data.Providers/` (group 3, then group 4 for `PlatformSchemaGuard.cs` and
`PostgreSqlProvider.cs`); `src/Karu.Data/Dialect/Contracts.cs` and `src/Karu.Data/Migrations/` (group 4).

Shared rules for every group:
- Before starting, read AGENTS.md, proposal.md, design.md and the delta specs of this change, plus
  `docs/design/karu-brownfield-plan.md` (decision B7, Design section 5). Do not edit anything under `openspec/`.
- No new NuGet or npm package.
- Commit as `add-platform-schema: group <n>`.
- Without `platformSchema`, nothing changes: `samples/backoffice`, the embedded platform scripts `0001`–`0006` (and so
  their checksums), and every existing golden SQL, DDL and JSON file stay byte-identical. Never regenerate a golden.
- With warnings as errors, new constructor parameters stay optional and last, and new interface members get default
  bodies.
- PostgreSQL tests use `[PostgresFact]` and `PgSchema` of their test project. Use `<PgSchema.Name>_karu` as the platform
  schema, and drop it in the same `Dispose`. Never use a fixed schema name such as `karu` in a test. Start the
  `karu-postgres` podman container (`src/Karu.Runtime/README.md`); PostgreSQL cases must run, not skip.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx`.
  Give `dotnet test` a 600 s timeout (slow `/mnt/d` host); run it in the background and wait on its log.

## 1. Setting, schema and rules

Dependencies: none.

Files:
- `schemas/datasources.schema.json` (`platformSchema`, design D1).
- `src/Karu.Metamodel/DataSourceDef.cs` (`string? PlatformSchema = null`, last).
- `src/Karu.Model/MetamodelBuilder.cs` (the data source line only), `src/Karu.Model/Rules/DatasourceRules.cs`
  (`AllowedKeys`, KARU725, KARU726; KARU726 needs to know whether the model has a mapped entity, so pass that in from
  `Rules/ModelRules.cs` and touch nothing else there).
- `src/Karu.Model/Diagnostics/Codes.cs` (KARU725 `PlatformSchema`, KARU726 `PlatformSchemaMissing`, with doc comments).
- `samples/legacy-orders/infra/datasources.yaml` (`platformSchema: karu` on `postgres`; `karu_platform` after the D5 amendment).
- `docs/guide/reference/model-files.md` (the new key).
- Tests: the existing datasource tests in `tests/Karu.Model.Tests` (extend), fixtures
  `tests/Karu.Model.Tests/fixtures/datasource-platform-schema-*/` with `expected.txt`.

- [x] 1.1 Verify the platform-schema scenarios "Schema declared", "Refused on SQLite", "Reserved prefix", "Mapped model
      without a platform schema" and "Mapped sample sets a platform schema", plus the model-loading scenarios
      "Platform schema declared" and "Connection string in YAML refused" (the allowed keys now list `platformSchema`).
- [x] 1.2 Verify that `samples/backoffice` loads with no new diagnostic and that its metamodel JSON is unchanged.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders`,
then the backend gate.

## 2. PlatformNames through the shared platform code

Dependencies: none.

Files:
- `src/Karu.Data/Platform/PlatformNames.cs` (new, design D2).
- `src/Karu.Data/Platform/PlatformQueries.cs` (remove `PlatformSchema.TableName`), `PlatformContracts.cs`
  (`PlatformInsert(PlatformTable, …)`, `IPlatformSql.Names`, `PlatformSqlBuilder` over `PlatformNames`),
  `PlatformRegistrySynchronizer.cs` (drop its `TableName`).
- `src/Karu.Data/Approvals/ApprovalStorage.cs`, `ApprovalRepository.cs`, `ApprovalAuditWriter.cs`,
  `src/Karu.Data/Audit/AuditTrailWriter.cs`, `src/Karu.Data/Notifications/NotificationStore.cs`,
  `src/Karu.Data/Jobs/JobRunStore.cs`, `src/Karu.Data/Commands/CommandRequestStore.cs` (pass `PlatformTable`).
- `src/Karu.Data.SqlKata/PlatformQueryCompiler.cs`, `SqlKataQueryCompiler.cs` (optional `PlatformNames`).
- `src/Karu.Data.Sqlite/SqliteJournalSql.cs`, `SqlitePlatformSql.cs` (use the name constants; text unchanged).
- Tests: new `tests/Karu.Data.Tests/PlatformNamesTests.cs`, new `tests/Karu.Data.Tests/PlatformNameSourceTests.cs`
  (design D6), the existing platform SQL tests that construct `PlatformInsert` with a string (update the argument only).

- [x] 2.1 `PlatformNames`. Verify `Name`, `Table` and `Quoted` with and without a schema for every `PlatformTable`, and
      `Quoted(PlatformNames.Journal)`.
- [x] 2.2 Callers. Verify that every existing golden passes unchanged (`mapped_approval_pending.*.sql` included), that
      `PlatformSqlBuilder.Insert` with `new PlatformNames("k")` writes `INSERT INTO "k"."karu_user"`, and that the
      pending-approval query compiled with a schema qualifies all five tables.
- [x] 2.3 Source check. Verify that the test passes on the tree, and that it fails naming the file, line and name when
      a temporary file with `"SELECT * FROM karu_job_run"` is added (an in-test sample string, not a file in `src/`).
      Verify "Stray literal fails the build".

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests`,
then the backend gate.

## 3. PostgreSQL provider: qualified names and schema creation

Dependencies: after groups 1 and 2.

Files:
- `src/Karu.Data.PostgreSql/PostgreSqlProvider.cs` (`platformSchema` parameter, design D3),
  `PostgreSqlPlatformSql.cs` (names; `CREATE SCHEMA` and `SET LOCAL search_path` in `BeginInitialization`; qualified
  journal, design D4), `PostgreSqlJournalSql.cs` (qualified; schema creation in `Create`).
- `src/Karu.Data.Providers/DataSources.cs` (pass `def.PlatformSchema`).
- Tests: new `tests/Karu.Data.PostgreSql.Tests/PlatformSchemaTests.cs`, new golden
  `tests/Karu.Data.PostgreSql.Tests/golden/approval_pending_platform_schema.postgresql.sql`,
  `tests/Karu.Data.Providers.Tests` (selection passes the schema).

- [x] 3.1 Verify "Fresh and repeated startup in a platform schema": the platform runner run twice gives 16 tables and
      the journal in `<PgSchema.Name>_karu`, none in `PgSchema.Name`, and the journal checksums equal those of a run
      without a schema.
- [x] 3.2 Verify "Search path does not leak": after `Initialize` commits, `SELECT current_schema()` on a new pooled
      connection from the same provider returns `PgSchema.Name`.
- [x] 3.3 Verify that `MigrationRunner.Migrate` with a schema creates `karu_migrations` in the platform schema, and that
      `MigrationStatus` before any run reads the missing schema as nothing applied.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~PlatformSchema|FullyQualifiedName~Golden" && dotnet test tests/Karu.Data.Providers.Tests`
(with `KARU_TEST_POSTGRES` set), then the backend gate.

## 4. Startup guard and karu migrate

Dependencies: after group 3.

Files:
- `src/Karu.Data.PostgreSql/PlatformSchemaGuard.cs` (new, design D5), `PostgreSqlProvider.cs` (override).
- `src/Karu.Data/Dialect/Contracts.cs` (`CheckPlatformSchema` default member).
- `src/Karu.Data/Migrations/MigrationStatus.cs`, `MigrationRunner.cs` (`MigrationFailureKind.PlatformSchema`).
- `src/Karu.Cli/Program.cs` only if the new failure kind needs its own exit mapping (it must exit 1).
- Tests: new `tests/Karu.Data.PostgreSql.Tests/PlatformSchemaGuardTests.cs`, new
  `tests/Karu.Runtime.Tests/PlatformSchemaStartupTests.cs`, new `tests/Karu.Cli.Tests/MigratePlatformSchemaTests.cs`.

- [x] 4.1 Verify the guard scenarios "Existing install opts in" (exit 3, the steps, nothing created in the platform
      schema), "Steps applied" (run the printed SQL, start, earlier audit rows readable, no script re-applied),
      "Migrate refuses too" (exit 1), "Two histories" and "Other schemas ignored".
- [x] 4.2 Verify that a SQLite provider and a PostgreSQL provider without a schema never run the catalog query
      (`CheckPlatformSchema` returns empty without opening a command).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.PostgreSql.Tests --filter PlatformSchemaGuard && dotnet test tests/Karu.Runtime.Tests --filter PlatformSchema && dotnet test tests/Karu.Cli.Tests --filter MigratePlatformSchema`
(with `KARU_TEST_POSTGRES` set), then the backend gate.

## 5. End-to-end PostgreSQL tests and the mapped sample

Dependencies: after group 4.

Files:
- New `tests/Karu.Runtime.Tests/PlatformSchemaEndToEndTests.cs`.
- The PostgreSQL tests that run `samples/legacy-orders` through its `postgres` data source
  (`tests/Karu.Runtime.Tests/MappedStartupTests.cs`, `tests/Karu.Cli.Tests/DbVerifyCommandTests.cs` and any other that
  starts the runtime or `karu migrate` on it). In their temporary copy, set `platformSchema` to
  `<PgSchema.Name>_karu`, so that no test shares `karu`.

- [x] 5.1 Verify "Fresh database" and "Features work end to end": a code-built model with an approval, audit, a
      notification, a job and an idempotent command, served on PostgreSQL with a platform schema. Afterwards
      `pg_class` shows no `karu_%` relation in `PgSchema.Name` and all 18 in the platform schema.
- [x] 5.2 Verify that no test leaves a schema named `karu` in the test database (query `pg_namespace` at the end of the
      run, or check by hand once).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~PlatformSchema|FullyQualifiedName~Mapped" && dotnet test tests/Karu.Cli.Tests --filter DbVerify`
(with `KARU_TEST_POSTGRES` set), then the backend gate.

## 6. Docs

Dependencies: after group 4.

Files:
- `docs/guide/host/databases.md` (Platform tables: the setting and what goes into the schema),
  `docs/guide/host/configuration.md` (the key), `docs/guide/host/upgrading.md` (opting in an existing install with
  the printed steps; removing the setting is not detected), `docs/guide/host/troubleshooting.md` (the guard message).

- [x] 6.1 Verify that every message of design D5 is quoted where it is explained, and that no page suggests a
      connection-level `Search Path`.

Test: the backend gate (docs only; confirms nothing else moved).

## 7. Integration only

Dependencies: after groups 5 and 6.

- [x] 7.1 Run the full gate with `KARU_TEST_POSTGRES` set and confirm no PostgreSQL test was skipped:
      `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && openspec validate add-platform-schema && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders && (cd web && npm ci && npm run build && npx playwright test)`.
- [x] 7.2 Confirm that greenfield is byte-identical: `git diff --stat origin/main -- samples/backoffice tests/*/golden src/Karu.Data.*/migrations`
      shows no changed file and only the added `approval_pending_platform_schema` golden.
- [x] 7.3 By hand: in an empty database, set `platformSchema: karu_platform` on the backoffice `postgres` data source in a
      scratch copy, run `karu migrate` and the runtime, and check with `\dt karu_platform.*` (all platform tables and
      both journals) and `\dt public.*` (application tables only). Then, with the dev role `karu` and
      `platformSchema: karu`, check that `karu migrate` exits 1 with the D5 search_path refusal and creates no schema
      (amended during apply).

## Workflow follow-up

- Accept ADR-0043 (`status: accepted`) in the proposal pull request before apply.
- After apply and review, archive with `/openspec-archive-change add-platform-schema` and tick C2 in
  `docs/karu-brownfield.md`.
