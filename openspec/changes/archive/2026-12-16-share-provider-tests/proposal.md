# Proposal

## Why

`tests/Karu.Data.Sqlite.Tests` (23,090 lines) and `tests/Karu.Data.PostgreSql.Tests` (22,964 lines) are mostly the same text.
Most file pairs differ only in the namespace, `[Fact]` vs `[PostgresFact]`, `TempDb` vs `PgSchema` and a few SQL literals. SQL
Server (S2 of [docs/design/karu-sqlserver-plan.md](../../../docs/design/karu-sqlserver-plan.md)) would need a third copy, which costs
more than the provider itself and is a third place to keep in step. This is change S1 of that plan (Design section 1): keep one
copy of each provider test and compile it into each database's test project.

## What Changes

- **One copy, compiled into both projects.** Test classes that say the same thing about every database move as whole classes
  with `git mv` to `tests/shared/` (namespace `Karu.Tests`). Both provider test projects compile `tests/shared/**/*.cs` through
  one wildcard, `<Compile Include="..\shared\**\*.cs" />`, which replaces today's 16 explicit `Compile` items. The 16 files
  already in `tests/shared/` keep working unchanged.
- **Three things per project, under the same names**, all in namespace `Karu.Tests`:
  - `TestDb`: a fresh empty database (SQLite file) or schema (PostgreSQL), with `Provider`, `Open()` and `NewProvider()`,
    disposed after the test. It wraps today's `TestSupport.TempDb` and `PgSchema`.
  - `[DbFact]` and `[DbTheory]`: `global using` aliases for `[Fact]`/`[Theory]` on SQLite and
    `[PostgresFact]`/`[PostgresTheory]` on PostgreSQL. Without `KARU_TEST_POSTGRES`, the PostgreSQL copies are reported as
    skipped, as today.
  - `Dialect`: the few literals that differ, such as the dialect name, hand-written column types, identity resets, failing
    triggers, the golden folder and server-free factories returned as `Karu.Data` interfaces.
- **Database-specific tests stay where they are.** DDL text, value conversion, error mapping, the schema reader, migration
  session, PRAGMA and catalog checks stay in their own project. When only some tests of a class differ, the shared ones move
  and the rest stay in `<Class>Specific` in each project.
- **Golden files do not move.** Shared golden tests find them through `Dialect` (`<project>/golden/<stem>.<dialect>.sql`).
  Every golden, sample script and snapshot stays byte-identical.
- **`tests/Karu.Runtime.Tests` follows `AggregateApiCases.cs`.** The cases are written once, and there is one small class
  per database. The PostgreSQL parity scenarios, ports and OIDC tests get SQLite `[Fact]` counterparts. Where the
  PostgreSQL copy asserted less than the SQLite one, the case keeps the stronger assertions.
- **Nothing is lost.**
  - Before group 1, the test names per project are recorded with `dotnet test --list-tests` in this change folder.
  - After the last group, every recorded test still exists. Every test that ran on one database only either has a
    counterpart on the other, or is listed with its reason: database-specific by rule, or a finding when it fails there
    unchanged.
  - The number of passed tests per project is not lower.
  - No assertion is weakened, and product code is not fixed in this change.
- **No production code changes.** `git diff --stat origin/main -- src` stays empty. No new package and no ADR.
- **Please review, spec scope.** The prompt asked for one requirement. This change MODIFIES two:
  - postgresql-dialect "Shared behaviour tests on every provider" (the requested one).
  - scenario-tests "Integration regression provider coverage". Its scenario pins the two skipped
    `ApprovalCancellationTests.Reentry_…` tests by their fully qualified names `Karu.Data.Sqlite.Tests.…` and
    `Karu.Data.PostgreSql.Tests.…`. Once the class moves to `tests/shared/`, both names become `Karu.Tests.…`, so the
    unmodified scenario would name tests that no longer exist. The edit renames them and changes nothing else.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `postgresql-dialect`: "Shared behaviour tests on every provider" now says the provider behaviour tests exist once and
  run on every supported database. Only tests about one database's own SQL, storage, errors or catalog may exist for
  that database alone.
- `scenario-tests`: "Integration regression provider coverage" names the two pinned skipped tests by their new fully
  qualified names (rename only).

## Impact

- **Tests only:**
  - `tests/shared/` gains about 19,000 lines moved from the two provider projects.
  - `tests/Karu.Data.Sqlite.Tests` and `tests/Karu.Data.PostgreSql.Tests` keep their database-specific classes, plus new
    `SharedSupport/` files (`TestDb`, `Dialect`, `GlobalUsings`).
  - Both `.csproj` files change once (group 1).
  - `tests/Karu.Runtime.Tests` gains `*Cases.cs` files for the PostgreSQL classes that do not use the pattern yet.
- **Documentation:** `CONTRIBUTING.md` (test project table: where shared provider tests live and how to add one).
- **Untouched:** `src/`, samples, goldens, migrations, schemas and the web project. Test names change namespace (from
  `Karu.Data.<Provider>.Tests.X` to `Karu.Tests.X`). A class that splits keeps its name for the shared part and adds
  `<Class>Specific` for the rest.
- **Models touched:** none (application, UI and infrastructure models unchanged).
- **Decisions relied on:**
  - ADR-0021 (one dialect provider per database; shared semantics tests run against every built provider).
  - The SQL Server plan's Design section 1 and decisions Q3/Q8: SQLite and PostgreSQL output stays byte-identical.
