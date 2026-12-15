# Tasks: share-provider-tests

No ADR. No production code: `src/`, samples, migrations, schemas, `web/` and every golden file stay byte-identical.

## Dependency overview

```text
group 0  (parent)  Baseline test inventory, before any group                       [rule 6]
wave 1:  1  TestDb, DbFact/DbTheory, Dialect, wildcard link, pattern class (after 0) [prompt G1]
wave 2:  2  Golden SQL tests (after 1)                                              [prompt G2]
         3  Server query, view, filter and row-filter tests (after 1)               [prompt G2]
         4  Query/write, SQL query, column check, read-only session, text match (after 1) [prompt G2]
         5  Records part 1 and MigrationWorkspace (after 1)                         [prompt G3]
         6  Records part 2: field conditions, calculations, rules (after 1)         [prompt G3]
         7  Handlers, events, command service (after 1)                             [prompt G4]
         8  Record actions, ports, aggregates, handler data, scenario wrappers (after 1) [prompt G4]
         9  Approvals: repository, activation, audit, scope, transaction (after 1)  [prompt G5, part 1]
        10  Mapped entities, composite key check, user store, platform users (after 1) [prompt G7]
        11  Runtime: references, list pages, views (after 0)                        [prompt G8, part 1]
        12  Runtime: commands, SQL queries (after 0)                                [prompt G8, part 2]
        13  Runtime: ports, OIDC, notification delivery (after 0)                   [prompt G8, part 3]
wave 3: 14  Approvals: decisions and state hooks (after 9)                          [prompt G5, part 2]
        15  Approvals: escalation and stored roles (after 9)                        [prompt G5, part 3]
        16  Notifications and delivery (after 9)                                    [prompt G6, part 1]
wave 4: 17  Audit and jobs (after 9, 14)                                            [prompt G6, part 2]
wave 5: 18  Integration only (after every group)
```

The prompt's G1–G8 are split so that no group moves more than about 2,500 lines or needs more than one Sonnet session
(150 turns). See design D11 for the counts. The apply loop runs one group at a time, so a wave only states what may run
after what. Groups 11–13 touch only `tests/Karu.Runtime.Tests` and could run any time after group 0.

### Single owners

Every file belongs to exactly one group:
- Group 1 owns both provider `.csproj` files, both `SharedSupport/{TestDb,Dialect,GlobalUsings}.cs`, both
  `TestSupport.cs`, `tests/shared/TestSupport.cs` and `CONTRIBUTING.md`. It also owns the one-line
  `using static ...CustomerModel` edits in other files.
- Each later group owns the files it lists, plus its own `SharedSupport/Dialect.<Topic>.cs` pair if it needs one.
- No two groups of a wave share a file.

### Shared rules for every group

- **Read first.** AGENTS.md; proposal.md, design.md (especially D1–D9) and the delta specs of this change;
  `docs/design/karu-sqlserver-plan.md` Design section 1; `tests/shared/TestSupport.cs`; both `SharedSupport/` folders.
  Do not edit anything under `openspec/`.
- **Packages.** No new NuGet or npm package.
- **Commits.** `share-provider-tests: group <n>`.
- **Moving a class.** `git mv` the S file to `tests/shared/<same sub-folder>/`, then `git rm` the P file. Use the P file
  as the source instead when it is the fuller one, and say so.
  - Set the namespace to `Karu.Tests`.
  - Replace `[Fact]`/`[PostgresFact]` on database tests with `[DbFact]`, and `[Theory]`/`[PostgresTheory]` with
    `[DbTheory]`. Keep plain `[Fact]`/`[Theory]` on server-free tests (golden SQL, SQL shape, docs).
  - Replace `TestSupport.TempDb`/`PgSchema` with `TestDb`, and literals that differ with `Dialect` members.
  - Keep every test name. Keep `[Collection(...)]` if either copy had it.
- **What moves.** A test whose body is the same on both sides once that plumbing is replaced moves; any other test stays,
  unchanged, in `<Class>Specific` (design D6) in its project's folder and namespace. Never pick one side's assertion for
  both; when values differ, add a `Dialect` member holding both.
- **Shared files name no SQLite or PostgreSQL type.** That includes `SqliteProvider`, `PostgreSqlProvider`, `PgSchema`,
  `TempDb`, `SqliteException`, `NpgsqlException`, `KataDialect.*` and `using Karu.Data.Sqlite`/`.PostgreSql`. There is no
  `#if`. A class holding a `TestDb` field contains only `[DbFact]`/`[DbTheory]` tests.
- **One-sided tests** listed in your group: add each to the shared class. If it fails on the other database unchanged,
  put it back in `<Class>Specific` in its original project and report it as a finding (test, database, first failure
  line). Never edit product code.
- **Report.**
  - Moved files.
  - `Specific` classes and the tests in them.
  - Renamed tests (Runtime groups only), as `old -> new`.
  - Findings.
  - The inventory check: `python3 openspec/changes/share-provider-tests/inventory/compare-tests.py --after <scratch dir>`
    run on the `--list-tests` output of the projects you touched; it must show no missing name apart from renames you
    report.
  - Passed/failed/skipped counts per touched project, with and without `KARU_TEST_POSTGRES`.
- **PostgreSQL.** Start the `karu-postgres` podman container (`src/Karu.Runtime/README.md`); PostgreSQL tests must run, not
  skip. A known flake: `lock_timeout` sometimes fires at 3.9–4.4 s for a 5 s timeout in `ApprovalTransactionTests` and
  `ApprovalWriterGateApiTests`. Rerun those alone; never widen the asserted range.
- **Long runs.** Run `dotnet test` in the background with a 600 s timeout and wait on its log.
- **Backend gate**, before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders`.
- **Without a server:** `env -u KARU_TEST_POSTGRES dotnet test tests/Karu.Data.PostgreSql.Tests` has 0 failed, and its
  passed count is not below the baseline in `inventory/before/results.txt`.
- **Byte identity.** `git diff --stat origin/main -- src samples migrations schemas web 'tests/*/golden' 'tests/*/Migrations/golden'`
  is empty.

## 0. Baseline test inventory (parent, before group 1)

Dependencies: none. The parent session does this itself, because it writes under `openspec/`.

- [ ] 0.1 With `KARU_TEST_POSTGRES` set, write the sorted test names of `tests/Karu.Data.Sqlite.Tests`,
      `tests/Karu.Data.PostgreSql.Tests` and `tests/Karu.Runtime.Tests` to
      `openspec/changes/share-provider-tests/inventory/before/<Project>.txt`. Take the 4-space indented lines of
      `dotnet test <project> --list-tests`, trimmed. Verify the counts: the PostgreSQL list is longer than the 1,050
      listed without the variable, because its theories expand.
- [ ] 0.2 Run the three projects with `KARU_TEST_POSTGRES` set, and the PostgreSQL project once without it. Write the
      passed, failed and skipped counts to `inventory/before/results.txt`, with the two pinned skipped
      `ApprovalCancellationTests.Reentry_...` tests named. Verify: 0 failed, apart from the known `lock_timeout` flake
      rerun alone.
- [ ] 0.3 Write `inventory/compare-tests.py` (Python 3, standard library) as design D10 describes.
      - Inputs: `--before` (default `inventory/before`), `--after <dir>`, `--renames inventory/renames.txt` and
        `--one-sided inventory/one-sided.md`.
      - Output: the names missing from their project (after renames); and, with `--final`, every key listed in only
        one of S and P that `one-sided.md` does not explain.
      - Verify: run it with `--after inventory/before` and see no missing names. List the one-sided keys it prints
        and seed `one-sided.md` with them, grouped by class, reason `todo`.
- [ ] 0.4 Create an empty `inventory/renames.txt`, and commit `openspec: share-provider-tests baseline inventory`.

## 1. Foundation: TestDb, DbFact/DbTheory, Dialect, wildcard and the pattern class

Dependencies: after group 0. Alone in wave 1.

Files:
- Both `.csproj` files:
  - `tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj` and
    `tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj`.
  - Replace the 16 explicit `..\shared\*.cs` items with
    `<Compile Include="..\shared\**\*.cs" Link="shared\%(RecursiveDir)%(Filename)%(Extension)" />`.
  - Keep the `condition-cases.json` item.
- New `tests/Karu.Data.Sqlite.Tests/SharedSupport/{TestDb,Dialect,GlobalUsings}.cs` and
  `tests/Karu.Data.PostgreSql.Tests/SharedSupport/{TestDb,Dialect,GlobalUsings}.cs`, as design D2–D4.
- New `tests/shared/TestSupport.cs` (D5).
  - Both project `TestSupport.cs` files forward their duplicated members to it.
  - They keep S's `TempDb` and their own `GoldenDir`.
- Moved:
  - `ConditionParityTests.cs` (the pattern class).
  - `TestClockTests.cs`.
  - `CustomerModel.cs` (with `RegionPart`).
  - The `using static Karu.Data.<P>.Tests.CustomerModel;` lines in other files become `using static
    Karu.Tests.CustomerModel;`.
- New `tests/shared/DialectTests.cs` (core member smoke tests).
- `CONTRIBUTING.md`: the test-project table and a short "Provider tests" paragraph.

- [ ] 1.1 The wildcard. Verify: `dotnet build Karu.slnx` passes with warnings as errors, and the `--list-tests` names of
      the 16 existing shared scenario wrappers are unchanged in both projects.
- [ ] 1.2 `TestDb` on both projects (`Provider` typed `IDialectProvider`, `Open()`, `NewProvider()`, `Dispose()`).
      `DialectTests` verifies both of the following:
      - two `TestDb`s are separate databases (a table made in one is absent in the other);
      - the database or schema is gone after `Dispose`.
- [ ] 1.3 `[DbFact]`/`[DbTheory]` aliases and `global using Karu.Tests;`. Verify both:
      - Without `KARU_TEST_POSTGRES`, the moved `ConditionParityTests` is reported as skipped in P, with today's reason
        text, and runs in S.
      - With it set, the class runs in P.
      If alias binding fails to compile, use the D3 fallback classes and say so.
- [ ] 1.4 Core `Dialect` members (`Name`, `GoldenDir`, `GoldenFile`, `OfflineProvider`, `IdColumn`, `TimestampColumn`,
      `ResetIdentity`, `SetNextId`, `FailingTrigger`, `DropTrigger`), each with a `[DbFact]` in `DialectTests`. The
      trigger test checks both conditions:
      - an insert matching `when` fails with the message;
      - an insert not matching it passes.
      A plain `[Fact]` compiles one existing golden through `OfflineProvider()` and compares it with
      `TestSupport.AssertGolden`.
- [ ] 1.5 Move `ConditionParityTests`, `TestClockTests` and `CustomerModel` (design D1). Verify:
      - `grep -rnE "Sqlite|PostgreSql|PgSchema|TempDb|Npgsql|KataDialect" tests/shared/{TestSupport,DialectTests,ConditionParityTests,TestClockTests,CustomerModel}.cs`
        prints nothing.
      - Both projects list `ConditionParityTests.*` and `TestClockTests.*` under `Karu.Tests`.
- [ ] 1.6 `CONTRIBUTING.md`. Document where shared provider tests live, which three things each provider project supplies,
      the `Specific` suffix, and that server-free tests keep plain `[Fact]`. Verify by reading it back.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~ConditionParityTests|FullyQualifiedName~TestClockTests|FullyQualifiedName~DialectTests" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~ConditionParityTests|FullyQualifiedName~TestClockTests|FullyQualifiedName~DialectTests"`,
then the backend gate and the no-server run.

## 2. Golden SQL tests

Dependencies: after group 1.

Files:
- Moved:
  - `GoldenSqlTests.cs` (split): the `sqlserver` cases stay in S `GoldenSqlTestsSpecific`; P's
    `Text_match_folds_ascii_only_and_binds_the_lowered_pattern` stays in P `GoldenSqlTestsSpecific`.
  - `FilterGoldenSqlTests.cs`.
  - `ParamGoldenSqlTests.cs` (split): the `sqlserver` goldens stay in S `Specific`.
  - `ViewGoldenSqlTests.cs`, `RowFilterGoldenSqlTests.cs`, `YamlRowFilterGoldenSqlTests.cs`, `UpdateGoldenSqlTests.cs`,
    `CommandWriteGoldenSqlTests.cs`, `ValueObjectGoldenSqlTests.cs`.
- One-sided: S `ValueFieldWriteBuilderTests.cs`.
- New `SharedSupport/Dialect.GoldenSql.cs` in both projects:
  - `LikeParam` (S unchanged, P ASCII-lowered);
  - `Decimal` (S `double`, P `decimal` with its scale);
  - the extra literal lists P checks.

- [ ] 2.1 Move the golden classes. Every theory reads its file through `Dialect.GoldenFile` and
      `TestSupport.AssertGolden`. Verify: every golden test name of both projects is still listed, and `git diff --stat
      origin/main -- 'tests/*/golden'` is empty.
- [ ] 2.2 `FilterGoldenSqlTests`/`ViewGoldenSqlTests`/`ValueObjectGoldenSqlTests` parameter and literal checks go through
      `Dialect.LikeParam`/`Dialect.Decimal`. Each project keeps asserting its own values, and the "no literal in SQL"
      lists stay the union of both. Verify: the tests pass on both, and with `KARU_UPDATE_GOLDEN` unset.
- [ ] 2.3 One-sided: `ValueFieldWriteBuilderTests` in shared, through `Dialect.OfflineProvider().Writes`; a finding if P's
      SQL differs.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~GoldenSqlTests|FullyQualifiedName~ValueFieldWriteBuilderTests" || exit 1; done`
(server-free; it must pass without `KARU_TEST_POSTGRES`), then the backend gate.

## 3. Server query, view, filter and row-filter tests

Dependencies: after group 1.

Files moved:
- `ParamQueryTests.cs`, `ViewQueryTests.cs`, `UserFilterQueryTests.cs`, `RowFilterQueryTests.cs`,
  `YamlRowFilterQueryTests.cs`, `MatchingQueryTests.cs`.
- Their `*Shop` scenario classes inside the files are identical apart from `DataSourceDef`, which becomes `Dialect.Name`.

- [ ] 3.1 Move the six classes. The S `IDisposable`+`TempDb` shape and P's `Run(...)` both become one `IDisposable` class with
      a `TestDb` field and `[DbFact]`s. Verify: the same method names as before in each project, passing on both.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~ParamQueryTests|FullyQualifiedName~ViewQueryTests|FullyQualifiedName~UserFilterQueryTests|FullyQualifiedName~RowFilterQueryTests|FullyQualifiedName~MatchingQueryTests" || exit 1; done`,
then the backend gate.

## 4. Query/write, SQL query, column check, read-only session and text match

Dependencies: after group 1.

Files:
- Moved:
  - `QueryAndWriteTests.cs` (split; it also holds `ReferenceQueryTests`). `CreateTables`/`Command` stay `internal static`
    in the shared class: P's `TextMatchTests` and `Records/RecordServiceTests.cs` (`StorageRoundTripTests`) call them and
    reach them through `global using Karu.Tests`.
  - `QueryParameterParityReviewTests.cs`.
  - `SqlQueryServiceTests.cs` (split): `Seeded()` data, error-type checks and the PostgreSQL typed-null theory stay
    `Specific`.
  - `SqlColumnCheckTests.cs` (split): the prepare-without-execute and case-folding message tests stay `Specific`.
  - `ReadOnlySessionTests.cs` (split): only tests with identical bodies move; PRAGMA, `SET TRANSACTION` and SQLSTATE tests
    stay `Specific`.
- One-sided:
  - P `TextMatchTests.cs`, moved to shared as a whole.
  - S `ConnectionTests.cs`: `Each_call_returns_a_new_connection` moves to a shared `ConnectionTests`, and the rest stays in
    S `ConnectionTestsSpecific`.
- New `SharedSupport/Dialect.Sql.cs` in both projects: `DeletedAtLiteral`, `TableExistsSql`, `StampColumn`,
  `StampLiteral`, `Decimal` values for result rows, and the per-database parameter forms the moved tests need.

- [ ] 4.1 `QueryAndWriteTests` and `ReferenceQueryTests` split.
      - S-only compiled-SQL checks stay in S `QueryAndWriteTestsSpecific`, because P adds `NULLS LAST` and its paging form.
      - P-only `Soft_deleted_sku_can_be_reused` is a one-sided candidate for shared.
      - `Two_inserts_get_distinct_increasing_ids`: keep the stronger S assertion in shared only if it passes on P;
        otherwise both stay `Specific`.
      Verify: names listed on both, and the tests pass.
- [ ] 4.2 `QueryParameterParityReviewTests`, `SqlQueryServiceTests`, `SqlColumnCheckTests`, `ReadOnlySessionTests` split
      per the shared rules. Verify: every S and P test is listed, as shared or `Specific`, and passes.
- [ ] 4.3 One-sided: `TextMatchTests` (5 tests) and `Each_call_returns_a_new_connection` on the other database. Findings
      per the shared rules.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~QueryAndWriteTests|FullyQualifiedName~ReferenceQueryTests|FullyQualifiedName~QueryParameterParityReviewTests|FullyQualifiedName~SqlQueryServiceTests|FullyQualifiedName~SqlColumnCheckTests|FullyQualifiedName~ReadOnlySessionTests|FullyQualifiedName~TextMatchTests|FullyQualifiedName~ConnectionTests|FullyQualifiedName~StorageRoundTripTests" || exit 1; done`,
then the backend gate.

## 5. Records part 1 and MigrationWorkspace

Dependencies: after group 1.

Files:
- New `tests/shared/MigrationWorkspace.cs` (design D2).
- Moved to `tests/shared/Records/`:
  - `DeleteTests.cs`.
  - `StateFieldTests.cs`, with `LifecycleModel` and `LifecycleTestBase`.
  - `RecordUpdateTests.cs`.
  - `RecordServiceTests.cs`: P's second class `StorageRoundTripTests` moves out first into a new P file
    `Records/StorageRoundTripTests.cs`, unchanged.
  - `ReferenceRecordServiceTests.cs` (from P's copy).
- One-sided:
  - P's `Nulls_sort_first_ascending_and_last_descending_as_on_sqlite` and `Text_sorts_in_byte_order_as_on_sqlite`, keeping
    their names.
  - S `Records/SaveScopeTests.cs`.

- [ ] 5.1 `MigrationWorkspace` with `Provider`, `ScriptsDir`, `SnapshotPath`, `AddScript`, `AddProductMigration` and
      `Dispose`, built on `TestDb` and `Dialect.Name`. Verify: `AddProductMigration` followed by the migration runner
      creates `catalogue_product` on both databases (a `[DbFact]` in `tests/shared/MigrationWorkspaceTests.cs`).
- [ ] 5.2 Move the five Records classes onto `MigrationWorkspace`/`TestDb`. Verify: names listed on both, and the tests
      pass.
- [ ] 5.3 One-sided: the two sort tests on SQLite, and the five `SaveScopeTests` on PostgreSQL. A unique violation inside a
      caller-owned PostgreSQL transaction is the likely finding; report it, do not fix it.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~DeleteTests|FullyQualifiedName~StateFieldTests|FullyQualifiedName~RecordUpdateTests|FullyQualifiedName~RecordServiceTests|FullyQualifiedName~ReferenceRecordServiceTests|FullyQualifiedName~SaveScopeTests|FullyQualifiedName~StorageRoundTripTests|FullyQualifiedName~MigrationWorkspaceTests" || exit 1; done`,
then the backend gate.

## 6. Records part 2: field conditions, calculations and rules

Dependencies: after group 1.

Files moved to `tests/shared/Records/`:
- `FieldConditionTests.cs`.
- `CalculationTests.cs` (split): `Guarded_update_writes_the_computed_column_and_a_concurrent_change_writes_nothing` stays in
  `CalculationTestsSpecific` in both projects. The S seam writes inside the command's transaction; the P seam commits through
  a second provider, and each expects a different state.
- `RuleTests.cs`.

- [ ] 6.1 Move the three classes. Verify: names listed on both, and the tests pass.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~FieldConditionTests|FullyQualifiedName~CalculationTests|FullyQualifiedName~RuleTests" || exit 1; done`,
then the backend gate.

## 7. Handlers, events and the command service

Dependencies: after group 1.

Files moved:
- `Records/HandlerTests.cs`.
- `Events/EventDispatchTests.cs`.
- `Commands/CommandServiceTests.cs` (split): `Guard_that_misses_because_of_a_concurrent_state_change_is_not_available` stays
  in `CommandServiceTestsSpecific` in both projects, for the same reason as group 6.

- [ ] 7.1 Move the three classes. Verify: names listed on both, and the tests pass.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~.HandlerTests|FullyQualifiedName~EventDispatchTests|FullyQualifiedName~CommandServiceTests" || exit 1; done`,
then the backend gate.

## 8. Record actions, ports, aggregates, handler data and scenario wrappers

Dependencies: after group 1.

Files:
- Moved:
  - `Commands/RecordActionsTests.cs`, `PortPipelineTests.cs`, `AggregateCascadeTests.cs`.
  - The wrappers of scenarios without a `Postgres` bool: `CollectionCommandTests.cs`, `CollectionKeyTests.cs`,
    `IdempotentCommandTests.cs`, `OwnershipTests.cs`, `ReferenceConditionTests.cs`, `ReferenceSnapshotTests.cs`.
- One-sided: S `HandlerDataTests.cs` moves to shared. Its last class, `HandlerChildCollectionTests`, replaces P's
  `HandlerChildCollectionTests.cs`, which is removed.
- Stays: S `AggregateRuleInputTests.cs` (no database, design Non-Goals).

- [ ] 8.1 Move `RecordActionsTests`, `PortPipelineTests` and `AggregateCascadeTests`. Verify: names listed on both, and the
      tests pass.
- [ ] 8.2 Move the six wrappers. Each `[DbFact]` creates `using var db = new TestDb();` and passes `new(db.Provider,
      db.Open)`. Verify: names listed on both, and the tests pass.
- [ ] 8.3 One-sided: the `HandlerDataTests` tests on PostgreSQL. `Caught_nested_failure_still_prevents_commit` is the
      likely finding.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~RecordActionsTests|FullyQualifiedName~PortPipelineTests|FullyQualifiedName~AggregateCascadeTests|FullyQualifiedName~CollectionCommandTests|FullyQualifiedName~CollectionKeyTests|FullyQualifiedName~IdempotentCommandTests|FullyQualifiedName~OwnershipTests|FullyQualifiedName~ReferenceConditionTests|FullyQualifiedName~ReferenceSnapshotTests|FullyQualifiedName~HandlerDataTests|FullyQualifiedName~HandlerChildCollectionTests" || exit 1; done`,
then the backend gate.

## 9. Approvals part 1: repository, activation, audit, scope and transaction

Dependencies: after group 1.

Files:
- Moved:
  - `ApprovalRepositoryFixture.cs`.
  - `ApprovalRepositoryTests.cs`: the 32-bit identity step becomes `Dialect.SetNextId`.
  - `ApprovalActivationAcceptanceTests.cs`, `ApprovalActivationTests.cs`.
  - `ApprovalAuditTests.cs`: the trigger becomes `Dialect.FailingTrigger`/`DropTrigger`.
  - `ApprovalEscalationStorageTests.cs`, `ApprovalScopeTests.cs`.
  - `ApprovalSqlShapeTests.cs`: providers come from `Dialect.OfflineProvider()`.
  - `ApprovalTransactionTests.cs`: uses `TestDb.NewProvider()`, and `Dialect.ReleasedGateTimeout` holds 40 ms on S and
    60 ms on P.
- One-sided: S `No_collaborator_record_path_remains_usable`.
- New `SharedSupport/Dialect.Approvals.cs` in both projects: `ReleasedGateTimeout` and `ReaderBlocksUntilCommit` (S false,
  P true, for `ApprovalPendingQueryTests` in group 14).
- P's `ApprovalWriterGateCollection.cs` stays (design D7).

- [ ] 9.1 Move `ApprovalRepositoryFixture` and the eight classes. Verify:
      - names listed on both, and the tests pass;
      - `[Collection("Approval writer gate")]` is on every class that had it on P;
      - S still builds with no warning about the collection (else add a plain S definition, D7).
- [ ] 9.2 `ApprovalTransactionTests` on SQLite with `NewProvider()`: the held gate still blocks the second provider for
      the asserted 4.5–8 s. If not, keep S's single-provider form in `ApprovalTransactionTestsSpecific` and report it.
      Report the S run time of the approval classes before and after.
- [ ] 9.3 One-sided: `No_collaborator_record_path_remains_usable` on PostgreSQL, using `Dialect.IdColumn` and
      `TimestampColumn`.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~ApprovalRepositoryTests|FullyQualifiedName~ApprovalActivation|FullyQualifiedName~ApprovalAuditTests|FullyQualifiedName~ApprovalEscalationStorageTests|FullyQualifiedName~ApprovalScopeTests|FullyQualifiedName~ApprovalSqlShapeTests|FullyQualifiedName~ApprovalTransactionTests" || exit 1; done`,
then the backend gate.

## 10. Mapped entities, composite key check, user store and platform users

Dependencies: after group 1.

Files:
- Moved:
  - `MappedReadModelG5.cs`, `MappedRecordScenariosG10.cs`. Their per-project wrapper `MappedRecordTests.cs` stays and passes
    its bool (design Non-Goals).
  - `MappedReadTests.cs`: its tables come from `Dialect.MappedReadTablesDdl` and `Dialect.BoolLiteral`.
  - `MappedGoldenSqlTests.cs`.
  - `MappedWriteGoldenSqlTests.cs` (split): P `Insert_sequence` and `Key_none_is_refused_and_unqualified_names_stay_unqualified`,
    and S `Sequence_and_none_keys_are_refused_on_sqlite`, stay `Specific`.
  - `CompositeMappedKeyCheckTests.cs`: its `const string Dialect` becomes `Dialect.Name`.
  - `UserRoleStoreTests.cs`: `SecondStore` uses `NewProvider()`, and the bomb trigger becomes `Dialect.FailingTrigger`.
  - `PlatformUserDirectoryTests.cs`.
  - `DeclaredIdDdlTests.cs` (split): the three constraint-behaviour tests move; goldens and type tests stay `Specific`.
- One-sided: S `MappedValueTests.Default_error_mapper_does_not_map_foreign_keys` (fakes only) moves to a shared
  `MappedValueTests`, and the rest stays in `MappedValueTestsSpecific` in both projects.
- Stay whole (D6): `MappedSchemaCheckTests` (its fixture-script edits are per-database text), `MappedDdlTests`,
  `MappedKeyTypeCheckTests`, `MappedBehaviourTests`, `RecordKey*Tests`, the `Platform*` migration and SQL tests, `JournalTests`.
- New `SharedSupport/Dialect.Mapped.cs` in both projects.

- [ ] 10.1 Move the mapped classes. Verify: names listed on both, and the tests pass; mapped goldens are byte-identical.
- [ ] 10.2 Move `CompositeMappedKeyCheckTests`, `UserRoleStoreTests`, `PlatformUserDirectoryTests` and the
      `DeclaredIdDdlTests` behaviour part. Verify: names listed on both, and the tests pass.
- [ ] 10.3 One-sided: `Default_error_mapper_does_not_map_foreign_keys` on PostgreSQL.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~Mapped|FullyQualifiedName~CompositeMappedKeyCheckTests|FullyQualifiedName~UserRoleStoreTests|FullyQualifiedName~PlatformUserDirectoryTests|FullyQualifiedName~DeclaredIdDdlTests" || exit 1; done`,
then the backend gate.

## 11. Runtime: references, list pages and views

Dependencies: after group 0. Touches only `tests/Karu.Runtime.Tests`.

Files:
- New `RefsApiCases.cs`, `ListPageApiCases.cs` and `ViewApiCases.cs`. Each holds the scenario, the `Exchange` record, the
  helpers and the spot checks, taking `bool postgres` and building the existing factories.
- Edited:
  - `PostgresApiTests.cs`, `PostgresListPageApiTests.cs`, `PostgresViewApiTests.cs`: run the case on PostgreSQL, then the
    existing comparison with SQLite.
  - `ReferenceApiTests.cs`, `ListPageApiTests.cs`, `ViewApiTests.cs`: add a `[Fact]` that runs the same case on SQLite.
- Untouched: the 13 already-compliant pairs (design D8).

- [ ] 11.1 Extract the three scenarios into cases. Each PostgreSQL test keeps every assertion, including its equality with
      the SQLite run. Verify: the PostgreSQL tests pass, and the new SQLite `[Fact]`s pass.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Karu.Runtime.Tests.PostgresApiTests|FullyQualifiedName~Karu.Runtime.Tests.ReferenceApiTests|FullyQualifiedName~Karu.Runtime.Tests.ListPageApiTests|FullyQualifiedName~Karu.Runtime.Tests.PostgresListPageApiTests|FullyQualifiedName~Karu.Runtime.Tests.ViewApiTests|FullyQualifiedName~Karu.Runtime.Tests.PostgresViewApiTests"`,
then the backend gate.

## 12. Runtime: commands and SQL queries

Dependencies: after group 0.

Files:
- New `CommandApiCases.cs` and `SqlQueryApiCases.cs`.
- Edited: `PostgresCommandApiTests.cs`, `PostgresSqlQueryApiTests.cs`, `CommandApiTests.cs`, `SqlQueryApiTests.cs`.

- [ ] 12.1 Command parity scenario into `CommandApiCases`, with a SQLite `[Fact]`.
      `Postgres_access_checks_come_before_the_lookup` becomes a case run on both. On SQLite it is named
      `Access_checks_come_before_the_lookup`; list the rename in the report. Verify: the tests pass on both.
- [ ] 12.2 SQL query parity scenario into `SqlQueryApiCases`, with a SQLite `[Fact]`. The duplicated failure tests become
      cases that take the expected database message as a parameter: `(SQLSTATE 22P02).` vs `(error code`, and
      `division by zero` vs `overflow`. Each database keeps asserting its own text.
      `Database_error_echoing_a_normalized_decimal_does_not_log_its_value` stays PostgreSQL-only, and is reported as
      one-sided: it needs a SQLite query file that does not exist.
- [ ] 12.3 One-sided: the SQLite-only `SqlQueryApiTests` cases (refusals, parameter errors, row keys, truncation,
      soft-deleted rows, the request-key theory) as PostgreSQL cases where they pass unchanged; findings otherwise.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Karu.Runtime.Tests.CommandApiTests|FullyQualifiedName~Karu.Runtime.Tests.PostgresCommandApiTests|FullyQualifiedName~Karu.Runtime.Tests.SqlQuery|FullyQualifiedName~Karu.Runtime.Tests.PostgresSqlQueryApiTests"`,
then the backend gate.

## 13. Runtime: ports, OIDC and notification delivery

Dependencies: after group 0.

Files:
- New `PortApiCases.cs` and `OidcSessionCases.cs`.
- Edited: `PostgresPortApiTests.cs`, `PortApiTests.cs`, `PostgresOidcSessionTests.cs`, `OidcRolesTests.cs`,
  `OidcSessionTests.cs`, `PostgresNotificationDeliveryTests.cs`, `NotificationDeliveryTests.cs`.

- [ ] 13.1 Ports. Cases take `bool postgres` and build `new PortRuntimeFactory(adapter, timeout, postgres)`. Each case
      carries the SQLite assertions, which are the stronger ones (log lines, request id).
      - PostgreSQL methods take the SQLite names; list the renames.
      - `ApprovalPortCases` calls switch to the bool form.
      Verify: the tests pass on both. If a stronger assertion fails on PostgreSQL, the old PostgreSQL test stays and the
      failure is a finding.
- [ ] 13.2 OIDC. Cases take `bool postgres` and use `OidcRuntimeFactory(postgres:)`, with the SQLite assertions:
      `Set-Cookie`, session name and roles, redirect.
      - `Postgres_sign_in_stores_the_user_and_the_filtered_roles` becomes a case run on both, as
        `Sign_in_stores_the_user_and_the_filtered_roles`.
      - List the renames.
      Verify: the tests pass on both.
- [ ] 13.3 Notification delivery. The SQLite-only delivery tests become cases run on both, where `ChannelsFixture(...,
      postgres:)` lets them pass unchanged. `A_model_without_rules_and_with_only_the_in_app_channel_has_no_worker` stays
      SQLite-only and is reported.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Karu.Runtime.Tests.PortApiTests|FullyQualifiedName~Karu.Runtime.Tests.PostgresPortApiTests|FullyQualifiedName~Karu.Runtime.Tests.OidcSessionTests|FullyQualifiedName~Karu.Runtime.Tests.OidcRolesTests|FullyQualifiedName~Karu.Runtime.Tests.PostgresOidcSessionTests|FullyQualifiedName~Karu.Runtime.Tests.NotificationDeliveryTests|FullyQualifiedName~Karu.Runtime.Tests.PostgresNotificationDeliveryTests"`,
then the backend gate.

## 14. Approvals part 2: decisions and state hooks

Dependencies: after group 9, which owns `ApprovalRepositoryFixture` and `Dialect.Approvals.cs`.

Files moved:
- `ApprovalDecisionFixture.cs`: its DDL uses `Dialect.IdColumn`/`TimestampColumn`/`ResetIdentity`, and its two triggers use
  `FailingTrigger`/`DropTrigger`.
- `ApprovalHookFixture.cs`: P's `setval` becomes `ResetIdentity`.
- `ApprovalDecisionTests.cs`, `ApprovalConcurrencyTests.cs`.
- `ApprovalPendingQueryTests.cs`: `Provider.Name == "postgresql"` becomes `Dialect.ReaderBlocksUntilCommit`.
- `ApprovalRollbackTests.cs`, `ApprovalStateHookTests.cs`, `ApprovalStateHookConcurrencyTests.cs`.
- `ApprovalCancellationTests.cs`: its trigger takes `events` INSERT or UPDATE. It keeps the pinned skipped `Reentry_...`
  test with its `Skip` reason.

- [ ] 14.1 Move the two fixtures and seven classes. Verify both:
      - names listed on both, and the tests pass;
      - the only skipped tests in these classes are the two pinned `Reentry_...` copies.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~ApprovalDecisionTests|FullyQualifiedName~ApprovalConcurrencyTests|FullyQualifiedName~ApprovalPendingQueryTests|FullyQualifiedName~ApprovalRollbackTests|FullyQualifiedName~ApprovalStateHook|FullyQualifiedName~ApprovalCancellationTests" || exit 1; done`,
then the backend gate.

## 15. Approvals part 3: escalation and stored roles

Dependencies: after group 9.

Files moved:
- `ApprovalEscalationFixture.cs`, `ApprovalEscalationRunFixture.cs`. Their DDL and notification trigger use the core
  `Dialect` members.
- `ApprovalClockTests.cs`, `ApprovalEscalationCountingTests.cs`, `ApprovalEscalationEligibilityTests.cs`,
  `ApprovalEscalationSnapshotTests.cs`, `ApprovalEscalationNotificationTests.cs`, `ApprovalEscalationRaceTests.cs`,
  `ApprovalEscalationTests.cs`.
- `StoredRoleFixture.cs`: its `/*SEQ*/` slot becomes `ResetIdentity("catalogue_product", 3)`.
- `StoredRoleApprovalTests.cs`, `StoredRoleEscalationTests.cs`, `StoredRoleNotificationTests.cs`: the collection attribute
  replaces S's `//COLLECTION` comment.

- [ ] 15.1 Move the three fixtures and ten classes. Verify: names listed on both, and the tests pass.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~ApprovalClockTests|FullyQualifiedName~ApprovalEscalation|FullyQualifiedName~StoredRole" || exit 1; done`,
then the backend gate.

## 16. Notifications and delivery

Dependencies: after group 9, for `ApprovalRepositoryFixture`.

Files moved:
- `NotificationFixture.cs`: its 32-bit id step becomes `Dialect.SetNextId`.
- `NotificationRollbackTests.cs`, `NotificationServiceTests.cs`, `NotificationStoreTests.cs`.
- `NotificationTriggerFixture.cs`: `Binding` becomes `Dialect.Name`, and its trigger becomes `FailingTrigger`.
- `NotificationTriggerTests.cs`, `DeliveryRunnerTests.cs`.
- `DeliveryStoreTests.cs` (split): P's `A_claim_waiting_on_an_uncommitted_claim_loses_without_the_writer_gate` stays in P
  `DeliveryStoreTestsSpecific` (a PostgreSQL row lock).

Stays: S `NotificationDocsTests.cs` (a catalog check).

- [ ] 16.1 Move the two fixtures and six classes. Verify: names listed on both, and the tests pass.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~Notification|FullyQualifiedName~Delivery" || exit 1; done`,
then the backend gate.

## 17. Audit and jobs

Dependencies: after group 9 (`ApprovalRepositoryFixture`) and group 14 (`ApprovalDecisionFixture`).

Files moved:
- `AuditRollbackTests.cs`: its trigger becomes `FailingTrigger`.
- `AuditTrailFixture.cs`, `AuditTrailTests.cs`, `AuditWriterTests.cs`.
- `JobFixture.cs`, `JobCommandAuditTests.cs`, `JobContextTests.cs`, `JobRunnerTests.cs`.
- `JobRunStoreTests.cs` (split): P's `Same_history_on_every_provider`, which names both provider types, stays in P
  `JobRunStoreTestsSpecific`.

One-sided: S `AuditWriterTests.Platform_tables_doc_names_every_audit_column_and_actor_kind`. It is a plain `[Fact]` and
reads no database.

- [ ] 17.1 Move the two fixtures and seven classes. Verify: names listed on both, and the tests pass.
- [ ] 17.2 One-sided: the platform-tables doc test on PostgreSQL.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && for p in Sqlite PostgreSql; do dotnet test tests/Karu.Data.$p.Tests --filter "FullyQualifiedName~Audit|FullyQualifiedName~Job" || exit 1; done`,
then the backend gate.

## 18. Integration only

Dependencies: after every group.

- [ ] 18.1 Full gate with `KARU_TEST_POSTGRES` set, confirming from the logs that the only skipped tests are the two pinned
      `Karu.Tests.ApprovalCancellationTests.Reentry_...` copies:
      `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && openspec validate share-provider-tests && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders && (cd web && npm ci && npm run build && npx playwright test)`.
- [ ] 18.2 Parent: record `inventory/after/` as in 0.1–0.2. Finish `renames.txt` and `one-sided.md` from the group reports,
      with no reason left `todo`. Run `compare-tests.py --after inventory/after --final`. Verify all of the following:
      - nothing is missing;
      - nothing one-sided is unexplained;
      - passed with `KARU_TEST_POSTGRES` is at or above the baseline for each of the three projects;
      - P passed without the variable is at or above the baseline.
- [ ] 18.3 Byte identity and rule 7 checks, all printing nothing:
      - `git diff --stat origin/main -- src samples migrations schemas web 'tests/*/golden' 'tests/*/Migrations/golden'`;
      - `grep -rlnE "Sqlite[A-Z]|PostgreSql[A-Z]|PgSchema|TempDb|Npgsql|KataDialect|#if" tests/shared`;
      - `git grep -n "Compile Include" tests/Karu.Data.*.Tests/*.csproj | grep -v '\*\*'`.
- [ ] 18.4 Duplication check. List the file names that still exist in both provider projects (`comm -12` of the two file
      lists). Each must be a `Specific`, a per-project wrapper (`RecordKey*`, `CompositeKey*`, `MappedRecordTests`,
      `MappedBehaviourTests`), a `SharedSupport` file, or a database-specific class from design D6. Verify by listing
      them in the report.

## Workflow follow-up

- Commit the artifacts as `openspec: propose share-provider-tests`, then apply with `/karu-apply-delegated
  share-provider-tests`. Group 0 runs in the parent session before group 1.
- Verify with the gate in `docs/karu-sqlserver.md` and the `/review` prompt there, then archive with
  `/openspec-archive-change share-provider-tests` and tick S1.
