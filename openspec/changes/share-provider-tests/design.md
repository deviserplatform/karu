# Design

## Context

See proposal.md for the motivation. These facts were measured on `origin/main` at `af995ad`:

- **Project sizes.** `tests/Karu.Data.Sqlite.Tests` (S) has 128 `.cs` files and 23,090 lines. `tests/Karu.Data.PostgreSql.Tests`
  (P) has 128 files and 22,964 lines. 119 file names exist in both. S has 9 files of its own: `AggregateRuleInputTests`,
  `ConnectionTests`, `HandlerDataTests`, `Migrations/MigrationStatusTests`, `Migrations/ScriptWriterTests`,
  `NotificationDocsTests`, `ProjectBoundaryTests`, `Records/SaveScopeTests` and `ValueFieldWriteBuilderTests`. P has 9:
  `ApprovalWriterGateCollection`, `HandlerChildCollectionTests`, `Migrations/SampleMigrationTests`,
  `Migrations/SqliteTypeHandlerIsolationTests`, `PgSchema`, `PlatformSchemaGuardTests`, `PlatformSchemaTests`,
  `PostgresFactAttribute` and `TextMatchTests`.
- **Test counts.** `dotnet test --list-tests` lists 1,145 tests in S, 1,050 in P (listed without `KARU_TEST_POSTGRES`, so
  skipped `[PostgresTheory]` rows are not expanded) and 928 in `tests/Karu.Runtime.Tests`. Within each project, every
  `Class.Method(args)` name is unique once the namespace is stripped.
- **What the pairs differ in.** Most pairs differ only in:
  - the namespace;
  - `[Fact]` vs `[PostgresFact]`;
  - `TestSupport.TempDb` (a field, `IDisposable`) vs `PgSchema` (a field, or `using var schema = new PgSchema()` inside
    `Run(...)`);
  - the data-source literal `"sqlite"` vs `"postgresql"`;
  - for fixtures: hand-written `CREATE TABLE` column types (`INTEGER PRIMARY KEY`/`BIGSERIAL PRIMARY KEY`,
    `TEXT`/`TIMESTAMPTZ`), `setval(...)` after explicit ids, and failing triggers (SQLite `RAISE(ABORT, ...)` vs a plpgsql
    function plus trigger).
- **Pairs identical apart from the namespace:** `ApprovalEscalationEligibilityTests`, `CustomerModel`, `MappedReadModelG5`,
  `MappedRecordScenariosG10`, `PlatformUserDirectoryTests` and `TestClockTests`.
- **`tests/shared/`** already holds 15 `*Scenarios.cs` files and `TestClock.cs` in namespace `Karu.Tests`.
  - Both provider projects compile them through 16 explicit `<Compile Include=... Link=...>` items.
  - Thin per-project wrapper classes run the scenarios. Six scenario classes take a `Db(Provider, Open, bool Postgres)`
    record whose bool selects column types: `RecordKey{Read,Write,Command}` and `CompositeKey{Read,Write,Aggregate}`.
    `RecordKeyAggregateScenarios` takes no bool, and `MappedRecordScenariosG10` (still per project) takes `bool Pg`.
  - `tests/Karu.Runtime.Tests` links only `TestClock.cs`, and `Karu.Metamodel.Tests` links only `condition-cases.json`.
- **`PostgresFactAttribute` and `PostgresTheoryAttribute`** are sealed. Their constructors set `Skip` when
  `KARU_TEST_POSTGRES` is unset. xUnit 2.9.3 does not construct the test class of a skipped test, and does not expand the
  data rows of a skipped theory.
- **Golden files** are `golden/<stem>.<dialect>.sql`: S has 92 `sqlite` and 7 `sqlserver`, P has 95 `postgresql`.
  - P has `TestSupport.AssertGolden`; S repeats that code inline in about 38 places.
  - Server-free P golden tests use plain `[Fact]`/`[Theory]` with `new PostgreSqlProvider(null)`, so they run without a
    server.
- **Name lookup clashes.** `Karu.Data.Dialect` is a namespace in `src/Karu.Data`. In a file whose namespace is
  `Karu.Data.Sqlite.Tests` or `Karu.Data.PostgreSql.Tests`, the simple name `Dialect` resolves to that namespace, before any
  `using`. In a file in namespace `Karu.Tests` it resolves to a type `Karu.Tests.Dialect`. Three classes also declare
  `const string Dialect`: `CompositeMappedKeyCheckTests`, `MappedKeyTypeCheckTests` and `MappedSchemaCheckTests`.
- **`[Collection("Approval writer gate")]`** is on 17 P classes. P defines the collection with
  `DisableParallelization = true`, because the PostgreSQL advisory lock is database-wide. S has no such collection; three S
  files carry a `//COLLECTION` placeholder.
- **Runtime tests.**
  - 13 of the 21 `Postgres*Tests.cs` files in `tests/Karu.Runtime.Tests` already follow `AggregateApiCases.cs` (cases
    taking `bool postgres`, one small class per database).
  - 5 run a parity scenario that only exists inside the PostgreSQL test (it runs SQLite and PostgreSQL and compares):
    `PostgresApiTests`, `PostgresListPageApiTests`, `PostgresViewApiTests`, `PostgresCommandApiTests`,
    `PostgresSqlQueryApiTests`.
  - `PostgresPortApiTests` and `PostgresOidcSessionTests` duplicate SQLite tests with fewer assertions.
  - `PostgresNotificationDeliveryTests` shares two methods; six delivery tests are SQLite-only.
- **A pinned spec name.** The scenario-tests spec pins the two skipped
  `ApprovalCancellationTests.Reentry_after_out_of_band_exit_...` tests by their `Karu.Data.<Provider>.Tests` names.

## Goals / Non-Goals

**Goals:**
- One source file per provider behaviour test class, compiled into S and P. In each project it runs under the same class and
  method name.
- A layout that S2 can link into a third provider test project by adding only its own `TestDb`, `Dialect`, aliases and
  wildcard.
- An auditable before/after test inventory per project.

**Non-Goals:**
- Changing `src/`, goldens, samples or migrations.
- Fixing product behaviour found when a one-sided test is tried on the other database; that is reported as a finding.
- Sharing database-specific tests: DDL text, value conversion, error mapping, schema reader, migration session/runner,
  PRAGMA and catalog checks, and platform migrations 4/5/7.
- Replacing the `Postgres`/`Pg` bool of the existing `RecordKey*`, `CompositeKey*` and `MappedRecordScenariosG10` scenarios.
  It names no type, and S2 replaces it when it adds a third column-type set (open question 1).
- Moving the database-free `AggregateRuleInputTests` (S only). It opens no database, so a copy in P would add nothing.
  Listed as one-sided.

## Decisions

### D1. Layout, namespace and the wildcard

- **Namespace and folders.** Shared classes use namespace `Karu.Tests`. They live under `tests/shared/`, mirroring today's
  sub-folders (`tests/shared/Records/`, `tests/shared/Commands/`, `tests/shared/Events/`); everything else sits at the
  top level.
- **The wildcard.** Group 1 replaces the 16 explicit items in both `.csproj` files with one item:
  `<Compile Include="..\shared\**\*.cs" Link="shared\%(RecursiveDir)%(Filename)%(Extension)" />`.
  - Leaving an explicit item beside the wildcard would compile a file twice. Under `TreatWarningsAsErrors` that breaks the
    build, so the explicit items go.
  - No later group edits either `.csproj`.
  - The `condition-cases.json` `None` item stays.
- **Moves.** Each moved file is `git mv`'d from S to `tests/shared/...`, then edited, and the P copy is `git rm`'d. Moving
  S's copy keeps the longer history of most files. Where the P copy is the fuller one (for example
  `ReferenceRecordServiceTests`, which has two more tests), the group moves P's file instead and says so in its report.
- **Rejected:** a third test project or a shared class library. Either would need a `ProjectReference` from both, and xUnit
  would discover the tests in the library itself. Linked source compiles the tests into each provider's assembly, where they
  run with that provider's `TestDb`.

### D2. `TestDb`

Each project has `SharedSupport/TestDb.cs`: `public sealed class TestDb : IDisposable` in namespace `Karu.Tests`.

| Member | SQLite | PostgreSQL |
| --- | --- | --- |
| `IDialectProvider Provider` | `SqliteProvider` on a temp file (today's `TempDb`) | `PgSchema.Provider` in a fresh `t_<guid>` schema |
| `DbConnection Open()` | `Provider.Connections.Open()` | same |
| `IDialectProvider NewProvider()` | a further `SqliteProvider` on the same file | `PgSchema.NewProvider()` (own pool, same schema) |
| `Dispose()` | deletes the file and `-wal`/`-shm`/`-journal` | disposes providers, drops the schema |

- **Construction.** S wraps `TestSupport.TempDb`, and P wraps `PgSchema`. Both stay, because project-specific tests use them.
  The P constructor throws when `KARU_TEST_POSTGRES` is unset, as `PgSchema` does today.
- **Rule:** a shared class that holds a `TestDb` field contains only `[DbFact]`/`[DbTheory]` tests. A server-free test in
  the same class would construct the field and fail on P without a server, so server-free tests either live in a class
  without the field or create `using var db = new TestDb();` inside a `[DbFact]`. P's `Run(Action<...>)` style also maps
  onto `using var db = new TestDb();`.
- **`Provider` is typed `IDialectProvider`.** Every member the shared tests use (`Connections`, `QueryCompiler`, `Values`,
  `Writes`, `Ddl`, `Errors`, `BeginWriteTransaction`, `OpenReadOnlySession`) is on the interface.
- **`NewProvider()` on SQLite** is new: today's S tests use one provider where P uses two. The S copy of a test that uses
  `NewProvider()` opens a second connection pool on the same file. The write lock is the file's, so the test asserts the
  same. If it does not hold on SQLite, that test stays in `<Class>Specific` and is reported.
- **Migration folders.** Five Records classes need a migration folder as well as a database:
  - `Records/RecordServiceTests`, `RecordUpdateTests`, `ReferenceRecordServiceTests`, `SaveScopeTests`, and the
    `LifecycleTestBase` in `StateFieldTests`.
  - Today each project's `Migrations/MigrationTestSupport.Workspace` provides this, with `SqliteDir` vs `PostgreSqlDir`.
  - Group 5 adds `tests/shared/MigrationWorkspace.cs`: a `TestDb` plus a temp root, with
    `ScriptsDir = <root>/migrations/<Dialect.Name>`, `SnapshotPath`, `AddScript` and `AddProductMigration`, built only on
    `TestDb`, `Dialect.Name` and `ScriptWriter`.
  - The per-project `Workspace` stays for the migration tests, which stay.

### D3. `[DbFact]` and `[DbTheory]`

Each project's `SharedSupport/GlobalUsings.cs` holds:

```
global using Karu.Tests;
global using DbFact = Xunit.FactAttribute;                                        // S
global using DbTheory = Xunit.TheoryAttribute;                                    // S
global using DbFact = Karu.Data.PostgreSql.Tests.PostgresFactAttribute;           // P
global using DbTheory = Karu.Data.PostgreSql.Tests.PostgresTheoryAttribute;       // P
```

- **Aliases.** C# resolves an attribute name through a using alias, so `[DbFact]` binds to the aliased attribute. The P
  aliases keep today's skip: reported as skipped, with reason `KARU_TEST_POSTGRES is not set; PostgreSQL server tests
  skipped`.
- **`global using Karu.Tests;`** lets the files that stay in the project namespace reach moved fixtures and helpers (for
  example `CustomerModel`, `AuditTrailFixture`) without editing them.
- **Fallback, only if group 1's build shows alias binding fails:** per-project classes `DbFactAttribute : FactAttribute`
  and `DbTheoryAttribute : TheoryAttribute` in namespace `Karu.Tests`, which set `Skip` like `PostgresFactAttribute` on P.
  The names stay the same.
- **Server-free tests** (golden SQL, SQL shape, docs checks) keep plain `[Fact]`/`[Theory]` in shared files. P runs them
  without a server today, and a `[DbFact]` would make them skip.

### D4. `Dialect`

Each project has `SharedSupport/Dialect.cs`: `internal static partial class Dialect` in namespace `Karu.Tests`.

- **Core members (group 1):**

  | Member | SQLite | PostgreSQL |
  | --- | --- | --- |
  | `Name` | `"sqlite"` | `"postgresql"` |
  | `GoldenDir` | `tests/Karu.Data.Sqlite.Tests/golden` | `tests/Karu.Data.PostgreSql.Tests/golden` |
  | `GoldenFile(stem)` | `<stem>.sqlite.sql` | `<stem>.postgresql.sql` |
  | `OfflineProvider()` | `new SqliteProvider(<unused temp path>)` | `new PostgreSqlProvider(null)` |
  | `IdColumn` | `INTEGER PRIMARY KEY` | `BIGSERIAL PRIMARY KEY` |
  | `TimestampColumn` | `TEXT` | `TIMESTAMPTZ` |
  | `ResetIdentity(table, lastId)` | `""` (SQLite takes max(rowid)+1) | `SELECT setval(pg_get_serial_sequence('<t>','id'), <n>);` |
  | `SetNextId(table, value)` | `DELETE FROM sqlite_sequence WHERE name='<t>'; INSERT INTO sqlite_sequence(name, seq) VALUES ('<t>', <v>);` | `SELECT setval(pg_get_serial_sequence('<t>','id'), <v>);` |
  | `FailingTrigger(name, table, message, when = null, events = "INSERT")` | `CREATE TRIGGER <name> BEFORE <events> ON <table> [WHEN <when>] BEGIN SELECT RAISE(ABORT,'<message>'); END;` | `CREATE FUNCTION <name>_fn() ... [IF <when> THEN] RAISE EXCEPTION '<message>'; ...; CREATE TRIGGER <name> BEFORE <events> ON <table> FOR EACH ROW EXECUTE FUNCTION <name>_fn();` |
  | `DropTrigger(name, table)` | `DROP TRIGGER IF EXISTS <name>;` | `DROP TRIGGER IF EXISTS <name> ON <table>; DROP FUNCTION IF EXISTS <name>_fn();` |

  - `OfflineProvider()` returns `IDialectProvider`; the server-free golden tests use its `QueryCompiler`, `Values` and
    `Writes`. It needs no server.
  - The `when` argument of `FailingTrigger` is an expression valid in both, such as `NEW.action='Completed'`.
- **Topic members.** Later groups add members they alone need in `SharedSupport/Dialect.<Topic>.cs` in both projects, one
  owner per file:
  - `Dialect.Queries.cs`: `LikeParam`, `Decimal`, `DeletedAtLiteral`, `TableExistsSql`.
  - `Dialect.Approvals.cs`: `ReleasedGateTimeout` 40/60 ms, `ReaderBlocksUntilCommit`.
  - `Dialect.Mapped.cs`: `MappedReadTablesDdl`, `BoolLiteral`.
  - and similar.
  - A member always holds both values, so a timing or value difference stays per database and is never replaced by the
    looser value. A member is a literal or a small string builder; no member contains a test's logic.
- **Smoke tests.** Group 1 tests each core member in a new shared `DialectTests` class. It creates an identity table,
  resets it, fires and drops a failing trigger, and compiles a golden through `OfflineProvider()` on both databases.
- **Names in the project namespace.** Files that stay in the project namespace see `Dialect` as the namespace
  `Karu.Data.Dialect` (Context). They write `Karu.Tests.Dialect` when they need the class; most do not, since they are about
  one database. Moved classes that declare `const string Dialect` rename it to `DialectName`.
- **Rule 7.** Shared files reference no SQLite or PostgreSQL type, namespace or exception (`SqliteProvider`,
  `PostgreSqlProvider`, `PgSchema`, `TempDb`, `SqliteException`, `NpgsqlException`, `KataDialect.Sqlite`, ...). Group 18
  greps for these. Doc comments in shared files say "each provider" instead of naming one.
- **Rejected:** `#if` (forbidden), and a `bool IsPostgres` in shared files. A bool names a database and does not scale to a
  third provider; the existing scenario bools are left as they are (Non-Goals).

### D5. `TestSupport`

- **Shared file.** Group 1 adds `tests/shared/TestSupport.cs`, `internal static class TestSupport` in `Karu.Tests`, with the
  members identical in both projects: `RepoRoot`, `Field`, `Product`, `Catalogue` (data source `Dialect.Name`), `Exec`,
  `Scalar`, and `AssertGolden(fileName, actual)` (P's body, reading `Dialect.GoldenDir`).
- **Project copies stay.** A type in the enclosing namespace hides one from a `using`, so files in the project namespace
  keep seeing their own `TestSupport`. Group 1 makes each duplicated member of the project `TestSupport` a one-line forward
  to `Karu.Tests.TestSupport`, so each body exists once. It keeps project-only members such as S's nested `TempDb` and
  `GoldenDir`.
- **Moved files** sit in `Karu.Tests` and see the shared `TestSupport`. They replace inline golden checks with
  `TestSupport.AssertGolden(Dialect.GoldenFile(stem), actual)`.
- **Rejected:** deleting the project `TestSupport`. That would edit about 90 staying files in group 1 and collide with every
  later group's file ownership.

### D6. Split classes and `<Class>Specific`

- **What moves and what stays.** When some tests of a class differ by database, the shared ones move under the original
  class name. The rest stay in `<Class>Specific` in a new file `<Class>Specific.cs` in the original project folder and
  namespace, with today's attributes and assertions unchanged.
- **Helpers.** A helper both parts use stays in the shared class as `internal static`. One example is
  `QueryAndWriteTests.CreateTables`, which P's `StorageRoundTripTests` also uses.
- **Classes that differ in every test stay whole**, with no `Specific` class:
  - DDL: `DdlTests`, `AggregateDdlTests`, `AlterDdlTests`, `ComputedDdlTests`, `MappedDdlTests`.
  - `ValueConverterTests`, `MappedValueTests`, `MappedKeyTypeCheckTests`, `SchemaIntrospectorTests`.
  - `Migrations/*`, `AlterExecutionTests`, `JournalTests`.
  - Platform migrations: `PlatformMigrationTests`, `PlatformMigration4Tests`, `PlatformMigration5Tests`,
    `PlatformMigration7Tests`, `PlatformMigrationAcceptanceTests`, `PlatformMigrationSessionTests`.
  - `PlatformSqlTests`; P's `PlatformSchemaTests`, `PlatformSchemaGuardTests`, `PgSchemaTests`.
  - S's `ConnectionTests` (except a counterpart, D9), `NotificationDocsTests`, `ProjectBoundaryTests`, `AggregateRuleInputTests`.

### D7. Fixtures, collections and order

- **Fixtures move with their users.** When a fixture is used by classes of two groups, the earlier group moves it and the
  later group depends on it.
  - `ApprovalRepositoryFixture` (group 9) is used by groups 14, 15 and 16.
  - `ApprovalDecisionFixture` (group 14) is used by group 17 (`AuditTrailTests`).
  - Moved fixtures are reached from staying files through `global using Karu.Tests`.
- **Collections.** Shared classes that carry `[Collection("Approval writer gate")]` on P today keep it in the shared file.
  - P keeps its `ApprovalWriterGateCollection` definition (`DisableParallelization = true`).
  - S needs no definition: xUnit groups classes that name an undefined collection into one implicit collection.
  - On S this makes those classes run one after another instead of in parallel. They run slower, but every assertion and
    every per-test database stays the same.
  - If xUnit's analyzer warns about the undefined name, group 9 adds a plain definition without `DisableParallelization` to S.

### D8. Runtime tests

`tests/Karu.Runtime.Tests` is one project, so there is no linking; it follows `AggregateApiCases.cs`.

- **Cases.** A `*Cases.cs` file holds the scenario and its assertions once, taking `bool postgres`, or the factory chosen
  from it.
- **One class per database:**
  - The SQLite class has `[Fact]` methods calling the cases with `false`.
  - The `Postgres*` class has `[PostgresFact]` methods of the same names calling them with `true`.
  - A parity check (same responses as SQLite) stays a separate `[PostgresFact]` in the PostgreSQL class, as
    `PostgresAggregateApiTests.Responses_and_stored_rows_equal_those_of_sqlite` does.
- **Where one copy asserts more** (ports: the log lines and request id; OIDC: `Set-Cookie`, session name and roles,
  redirect), the case keeps the stronger assertions. If such an assertion fails on PostgreSQL, the old PostgreSQL test stays
  as it is, the case runs on SQLite only, and the failure is a finding.
- **Renames.** PostgreSQL methods renamed to the SQLite names (for example `Postgres_no_role_signs_in_and_data_is_forbidden`
  becomes `No_role_signs_in_and_data_is_forbidden`) are listed in `renames.txt` (D10).
- **Already compliant:** the 13 compliant pairs (Aggregate, ApprovalDecision/Pending/Record, Notification,
  NotificationTrigger, Escalation, FieldCondition, RowFilter, CompositeKey, RecordKey, ValueObject, ValueObjectList) are not
  edited.

### D9. Tests that exist for one database only

- **Procedure.** The group that moves a class also tries its one-sided tests (listed per group in tasks.md) in the shared
  class.
  - A test that passes on the other database unchanged stays shared and so gains a counterpart.
  - A test that does not pass moves back to `<Class>Specific` in its original project, unchanged. The group reports it
    as a finding: test, database, and the first line of the failure.
- **"Unchanged"** means the same assertions. Swapping a hand-written literal for its `Dialect` member is allowed;
  changing what is asserted is not.
- **No product fixes.** Product code is never edited to make a counterpart pass.

### D10. The test inventory

- **Group 0 (parent, before group 1, no code change)** records under `openspec/changes/share-provider-tests/inventory/`:
  - `before/<Project>.txt`: the sorted test names from `dotnet test tests/<Project> --list-tests` with `KARU_TEST_POSTGRES`
    set, so PostgreSQL theories expand. One file each for S, P and `Karu.Runtime.Tests`.
  - `before/results.txt`: passed, failed and skipped per project, from a full `dotnet test` of the three projects with
    `KARU_TEST_POSTGRES` set; and P's passed count from a run without it (the server-free tests).
  - `compare-tests.py`: Python, standard library only.
- **The key** is the name before the first `(`, keeping only its last two dot-separated parts (`Class.Method`), with the
  suffix `Specific` removed from the class.
  - Every name in `before/<Project>.txt` must still be listed afterwards in the same project, with its arguments, or be
    mapped in `inventory/renames.txt`.
  - Every key listed in only one of S and P, before or after, must be listed in `inventory/one-sided.md` with a reason:
    - `specific` (D6 kinds, named by class);
    - `no database` (for example `AggregateRuleInputTests`);
    - `finding` (D9, with the failure line).
- **Group 18** records `after/` the same way and runs the script, which must report nothing missing and nothing unexplained.
  - It also checks that per project, passed with `KARU_TEST_POSTGRES` ≥ before, and P passed without it ≥ before.
- **Who writes the files.** Children never edit `openspec/`: each group reports its renames and findings, and the parent
  appends them to `renames.txt` and `one-sided.md` after merging that group.

### D11. Groups and sizes

- **Line counts.** The plan's G1–G8 are split so that no group moves more than about 2,500 lines (S-side lines of moved
  files) or needs more than one Sonnet session. The inventory counted about 3,500 lines for queries, 5,400 for
  Records/Commands/Events, 5,200 for approvals, 3,170 for audit, notification and jobs, 1,440 for mapped, record-key and
  platform tables, and about 3,900 runtime lines touched.
- **Mapping.**

  | Plan | Groups |
  | --- | --- |
  | G1 | 1 |
  | G2 | 2, 3, 4 |
  | G3 | 5, 6 |
  | G4 | 7, 8 |
  | G5 | 9, 14, 15 |
  | G6 | 16, 17 |
  | G7 | 10 |
  | G8 | 11, 12, 13 |
  | (integration) | 18; group 0 is the parent's baseline |

- **Ownership.** Every file has one owning group. Each `Dialect.<Topic>.cs` pair belongs to one group.

## Risks / Trade-offs

- **[A test silently stops running on P]** A shared class constructs `TestDb` for a server-free test, or a `[DbFact]`
  replaces a server-free `[Fact]`. → D2 rule, D3 server-free rule. Each group runs P once without `KARU_TEST_POSTGRES` and
  compares the passed count with the baseline; group 18 checks it for the whole project.
- **[A test silently stops being discovered]** A wrong wildcard, a duplicate compile item or an `internal` class. →
  `--list-tests` inventory diff (D10) in every group's report and in group 18.
- **[An assertion is weakened to make both databases pass]** → `Dialect` holds both values (D4). A differing assertion
  stays in `Specific`. The review prompt in `docs/karu-sqlserver.md` checks for it.
- **[SQLite approval tests now run in sequence]** Shared `[Collection]`, D7. → Slower S runs only; measured in group 9's
  report.
- **[The SQLite `NewProvider()` copy of a concurrency test behaves differently from today's single-provider test]** → D2:
  stays `Specific` if it does not hold.
- **[PostgreSQL `lock_timeout` sometimes fires early]** In the `karu-postgres` container, `ApprovalTransactionTests` and
  `ApprovalWriterGateApiTests` elapsed-time asserts fail at 3.9–4.4 s for a 5 s timeout. → Known before this change; rerun
  alone before reporting. Never widen the range.
- **[Wave merges conflict]** → Disjoint files per group. The `.csproj` files and core `Dialect.cs`/`TestDb.cs` are touched
  only by group 1; later `Dialect` members go in per-group partial files.
- **[The `Karu.Data.Dialect` namespace hides the class]** → D4: shared files are in `Karu.Tests`; project files use the full
  name.

## Migration Plan

- **No deployment step.** The change touches tests and `CONTRIBUTING.md` only.
- **Rollback.** Revert the branch; nothing outside `tests/` changes.
- **Verification.** `git diff --stat origin/main -- src samples migrations schemas web` is empty at group 18. Every golden
  file is byte-identical: `git diff --stat origin/main -- 'tests/*/golden'` is empty.

## Open Questions

1. **The `bool Postgres` of six existing shared scenarios and `bool Pg` of `MappedRecordScenariosG10`.** These bools select
   per-database column types, so they cannot serve a third provider. S2 replaces them with `Dialect` members when it adds
   SQL Server. Their thin wrappers stay per project in this change.
2. **`ProjectBoundaryTests` (S only).** It checks `.csproj` references, not a database. It stays in S, listed as `no
   database`. A later change may move it to a provider-neutral project.
