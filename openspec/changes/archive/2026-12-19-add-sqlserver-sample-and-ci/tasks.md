# Tasks: add-sqlserver-sample-and-ci

No ADR in this change. Apply groups do not edit anything under `openspec/`.

## Dependency overview

```text
wave 1:  1  Sample: sqlserver data source, migrations/sqlserver, BrandSummary, tests     (none)
         2  CI: SQL Server service, database step, required flag, WorkflowTests          (none)
wave 2:  3  Docs and integration: guide, README, legacy-orders README, full gate         (after 1, 2)
```

There are three groups, as the prompt asks: sample, CI, docs. Groups 1 and 2 share no file. Group 3 describes what
groups 1 and 2 built, so it comes last and also runs the integration gate. The apply loop runs one group at a time, so a
wave only says what may run after what.

### Single owners

- **`samples/backoffice/`** (`infra/datasources.yaml`, `migrations/sqlserver/`,
  `features/catalogue/BrandSummary.sqlserver.sql`): group 1.
- **`tests/Karu.Cli.Tests/`:**
  - `CliTests.cs`, `MigrationsAlterTests.cs`, `MigrateReviewTests.cs` and any other sample-copy test the suite shows
    broken: group 1.
  - `SqlServerCliSupport.cs` and the new `SqlServerRequiredTests.cs`: group 2.
- **`tests/Karu.Model.Tests/PilotModelTests.cs`:** group 1.
- **`tests/Karu.Data.SqlServer.Tests/`:**
  - `Migrations/SampleMigrationTests.cs`: group 1.
  - `SqlServerTestLogin.cs`, `TestDbTests.cs` and the new `SqlServerRequiredTests.cs`: group 2.
- **`tests/Karu.Runtime.Tests/`:**
  - Sample-based tests the suite shows broken: group 1.
  - `SqlServerLogin.cs` and the new `SqlServerRequiredTests.cs`: group 2.
- **`.github/workflows/ci.yml`, `tests/Karu.Tools.Tests/WorkflowTests.cs`:** group 2.
- **`README.md`, `docs/guide/**`, `samples/legacy-orders/README.md`:** group 3.

### Shared rules for every group

- **Read first.**
  - AGENTS.md.
  - This change's proposal.md, design.md (the decisions your group names) and `specs/`.
  - `docs/design/karu-sqlserver-plan.md`: "Decisions" (Q2, Q8, Q9), "Design 2" and "Verification".
- **No `openspec/` edits.** Commit as `add-sqlserver-sample-and-ci: group <n>`.
- **Packages.** No new NuGet or npm package.
- **No production code.** Nothing under `src/` changes. If a test shows a provider bug, stop and report it; do not fix
  it here.
- **SQLite and PostgreSQL byte-identical (Q8).** Check before reporting; this must print nothing:
  `git diff --stat origin/main -- samples/backoffice/migrations/sqlite samples/backoffice/migrations/postgresql samples/backoffice/migrations/model-snapshot.json samples/backoffice/features/catalogue/BrandSummary.sqlite.sql samples/backoffice/features/catalogue/BrandSummary.postgresql.sql samples/legacy-orders/app.yaml samples/legacy-orders/features samples/legacy-orders/infra samples/legacy-orders/fixtures src 'tests/*/Migrations/golden' 'tests/*/golden'`
- **No real credential.** Only the development passwords already in the repository and the CI test value
  `Karu-ci-2019` may appear.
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
  `dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- migrations check samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders`.
- **Report.**
  - Files changed.
  - Pass, fail and skip counts per touched test project, with `KARU_TEST_SQLSERVER` set.
  - Every place you differed from design.md, with the reason.

## 1. Sample: sqlserver data source, migrations/sqlserver, BrandSummary, tests

Dependencies: none. Wave 1. Design D1–D4.

Files:
- `samples/backoffice/infra/datasources.yaml`
- new `samples/backoffice/features/catalogue/BrandSummary.sqlserver.sql`
- new `samples/backoffice/migrations/sqlserver/0001_create_catalogue.sql` … `0005_add_tax_number.sql`
- `tests/Karu.Cli.Tests/CliTests.cs`
- `tests/Karu.Cli.Tests/MigrationsAlterTests.cs`
- `tests/Karu.Cli.Tests/MigrateReviewTests.cs`
- `tests/Karu.Model.Tests/PilotModelTests.cs`
- `tests/Karu.Data.SqlServer.Tests/Migrations/SampleMigrationTests.cs`
- Any other sample-copy test that the backend suite shows broken by the third data source. The likely ones are copies
  that rewrite `infra/datasources.yaml` and delete `BrandSummary.postgresql.sql`, or tests that pin the data source
  list. Find them with `grep -rln "BrandSummary.postgresql.sql\|KARU_POSTGRES_CONNECTION" tests`. List each one in
  the report.

Test: `dotnet test tests/Karu.Cli.Tests && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Data.SqlServer.Tests`,
then the backend gate.

- [x] 1.1 Add the third line of D1 to `samples/backoffice/infra/datasources.yaml`, in model style (`karu fmt --check
      samples/backoffice` prints nothing). Copy `BrandSummary.postgresql.sql` byte for byte to
      `BrandSummary.sqlserver.sql` (D3). Update `PilotModelTests` so that the data source list holds the three
      `DataSourceDef`s, with `readOnlyConnectionEnv` `KARU_SQLSERVER_READ` on the third, and so that `DataSource` stays
      `default`. Covers spec sqlserver-dialect "Sample declares three data sources". Verify:
      `dotnet test tests/Karu.Model.Tests`.
- [x] 1.2 In `CliTests.cs`:
      - `DeclareSqliteOnly` also deletes `BrandSummary.sqlserver.sql`.
      - `DeclarePostgres` keeps writing two data sources and deletes `BrandSummary.sqlserver.sql`, so the copy has no
        KARU604 file.
      - Add `DeclareAllDialects()`, which writes `default`, `postgres` and `sqlserver`, each `connectionEnv` and the
        `readOnlyConnectionEnv` a fresh test-unique variable as `DeclarePostgres` does, and copies both non-SQLite
        BrandSummary files.

      Make the same deletion in the `MigrationsAlterTests` and `MigrateReviewTests` constructors. Verify:
      `dotnet test tests/Karu.Cli.Tests` passes with no new warnings in the asserted outputs.
- [x] 1.3 Add `Migrations_add_replays_the_sample_history_for_all_three_dialects` to `CliTests.cs` (D2). It uses
      `DeclareAllDialects`, `RewindCatalogueTo0001` and `SampleCustomers.Restore` with the five step names. After each
      step it asserts the printed paths (sqlite, postgresql, sqlserver, snapshot) and that every written script equals
      the committed one byte for byte; at the end it asserts the snapshot. With `KARU_UPDATE_GOLDEN=1` it first copies
      each written `sqlserver` script into `samples/backoffice/migrations/sqlserver/`. Never write the SQLite or
      PostgreSQL scripts back.
      - Run the test once with `KARU_UPDATE_GOLDEN=1` to create the folder, then without it.
      - If a step writes `karu_review(` or an Unsupported line, stop and report it.

      Covers "Scripts replay the sample's history" and "Same script names in every folder". Verify:
      `dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~replays_the_sample_history"` passes twice in a
      row, and `git status --short samples/backoffice/migrations` shows only the new `sqlserver/` folder.
- [x] 1.4 Extend `tests/Karu.Data.SqlServer.Tests/Migrations/SampleMigrationTests.cs` (D4):
      - `Sample_sqlserver_folder_holds_the_scripts_of_the_other_dialects`, a fact without a server;
      - `Sample_sqlserver_scripts_build_the_schema_of_the_model`, a `[DbFact]` with two `TestDb`s and the catalogue
        description query;
      - `Sample_brand_summary_runs_on_the_migrated_schema`, a `[DbFact]`.

      Correct the class summary sentence about "no committed SQL Server script". The golden first-script tests stay
      unchanged. Covers "Migrated schema equals a fresh one" and "Brand summary runs on the migrated schema". Verify:
      `dotnet test tests/Karu.Data.SqlServer.Tests --filter "FullyQualifiedName~SampleMigrationTests"` with
      `KARU_TEST_SQLSERVER` set: 0 skipped. Then the same with the variable unset: the two `[DbFact]`s skip, the rest
      pass. If the schemas differ, report the differing lines and stop.
- [x] 1.5 Run the backend gate. Fix every sample-based test the third data source breaks, in the test, not in the
      sample. Covers "Sample still validates and checks" and "Other dialects untouched". Verify: the gate passes, the
      Q8 check prints nothing, and `git diff --stat origin/main -- samples/backoffice` lists only the data source file,
      the new BrandSummary file and the five new scripts.

## 2. CI: SQL Server service, database step, required flag, WorkflowTests

Dependencies: none. Wave 1. Design D5–D7.

Files:
- `.github/workflows/ci.yml`
- `tests/Karu.Tools.Tests/WorkflowTests.cs`
- `tests/Karu.Data.SqlServer.Tests/SqlServerTestLogin.cs`
- `tests/Karu.Data.SqlServer.Tests/TestDbTests.cs`
- new `tests/Karu.Data.SqlServer.Tests/SqlServerRequiredTests.cs`
- `tests/Karu.Cli.Tests/SqlServerCliSupport.cs`
- new `tests/Karu.Cli.Tests/SqlServerRequiredTests.cs`
- `tests/Karu.Runtime.Tests/SqlServerLogin.cs`
- new `tests/Karu.Runtime.Tests/SqlServerRequiredTests.cs`

Test: `dotnet test tests/Karu.Tools.Tests && dotnet test tests/Karu.Data.SqlServer.Tests && dotnet test tests/Karu.Cli.Tests && dotnet test tests/Karu.Runtime.Tests`,
then the backend gate.

- [x] 2.1 At each of the three skip points, route the skip through
      `public static string? SkipReasonFor(string? connection, string? required)` (D5). The attribute passes
      `KARU_TEST_SQLSERVER` and `KARU_TEST_SQLSERVER_REQUIRED`. Keep the `SkipReason` constants and the existing
      `TestDbTests` assertion. Each project's new `SqlServerRequiredTests.cs` covers the four D5 cases. Covers spec
      sqlserver-dialect "Server required but not named". Verify: the three new test classes pass, and
      `KARU_TEST_SQLSERVER_REQUIRED=true dotnet test tests/Karu.Data.SqlServer.Tests` with `KARU_TEST_SQLSERVER` unset
      reports 0 skipped and fails with messages naming `KARU_TEST_SQLSERVER`. Record the counts in the report; this run
      is expected to fail.
- [x] 2.2 Edit the `backend` job of `ci.yml` exactly as D6 says: the `sqlserver` service with its comment, the two job
      env entries, the `Create SQL Server database` step between "Raise PostgreSQL max_connections" and "Test
      solution", and `timeout-minutes: 60` (D7). Touch no other job and no `uses:` line. Covers spec
      continuous-integration "SQL Server tests run in CI" and "No secret in the workflow". Verify:
      `python3 -c "import yaml,sys; yaml.safe_load(open('.github/workflows/ci.yml'))"` exits 0 (PyYAML is on the host;
      otherwise rely on `WorkflowTests`), and `git diff origin/main -- .github/workflows/sdk-consumers.yml` prints
      nothing.
- [x] 2.3 Update `WorkflowTests` (D6):
      - rename and extend the backend test to assert the image, ports, env, health options, the four equal password
        literals, `KARU_TEST_SQLSERVER`, `KARU_TEST_SQLSERVER_REQUIRED: true`, the database step's env and exact `run`,
        and the step list with `Create SQL Server database` at index 6;
      - the timeouts become `60, 20, 30, 15, 10`;
      - assert the comment text about the EULA and the throwaway password.

      Covers "PostgreSQL tests run in CI" (kept) and "Skipped SQL Server tests fail the job" (wiring). Verify:
      `dotnet test tests/Karu.Tools.Tests` passes.
- [x] 2.4 Simulate the CI job locally:
      - start a throwaway container with the workflow's password on another port:
        `podman run -d --name karu-sqlserver-ci -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_SA_PASSWORD=Karu-ci-2019 -p 14330:1433 mcr.microsoft.com/mssql/server:2019-latest`;
      - wait until the workflow's health command succeeds inside it;
      - run the workflow's database step against it (with `podman exec`);
      - run `dotnet test tests/Karu.Data.SqlServer.Tests` with `KARU_TEST_SQLSERVER` set to the workflow's string on
        port 14330 and `KARU_TEST_SQLSERVER_REQUIRED=true`: 0 skipped, 0 failed;
      - then `podman rm -f karu-sqlserver-ci`.

      Verify: record the commands and counts in the report.

## 3. Docs and integration: guide, README, legacy-orders README, full gate

Dependencies: after 1 and 2. Wave 2. Design D8–D10.

Files:
- `docs/guide/host/databases.md`
- `README.md`
- `docs/guide/README.md`
- `docs/guide/build/app-repository.md`
- `docs/guide/concepts.md`
- `docs/guide/build/migrations.md`
- `docs/guide/build/queries-and-reports.md`
- `samples/legacy-orders/README.md`

Test: the full gate of `docs/karu-sqlserver.md` with both `KARU_TEST_*` variables set, the frontend gate and
`dotnet run tools/licence-check.cs`.

- [x] 3.1 Write the SQL Server parts of `docs/guide/host/databases.md` as D8 lists them: the intro, the key table, the
      sample block, the migrate example, the backups sentence and the new `## SQL Server` section with its six parts.
      Use `src/Karu.Runtime/README.md` "Run on SQL Server" as the source of facts and messages, and copy messages
      verbatim. Use `karu ...` commands. Covers spec sqlserver-dialect "Guide section complete". Verify: every item of
      that scenario's THEN is in the section (`grep -n` each phrase), and the section's links resolve
      (`grep -o '](.*)' docs/guide/host/databases.md`, then check each relative file exists).
- [x] 3.2 Edit `README.md` lines 24, 48 and 209 and `docs/guide/README.md` lines 36 and 55 (D8). Edit the
      sample-derived statements of D9 in `app-repository.md`, `concepts.md`, `migrations.md` and
      `queries-and-reports.md`. Covers "No longer considered" and "README lists SQL Server". Verify:
      `grep -rn "being considered" README.md docs/guide` prints only the MySQL sentence, which does not name SQL
      Server. `grep -rn "MySQL" README.md docs/guide` shows the MySQL wording unchanged apart from the removed "SQL
      Server and". `dotnet test tests/Karu.Tools.Tests` still passes, because the README branch-protection section is
      untouched.
- [x] 3.3 Add "Run it on SQL Server" to `samples/legacy-orders/README.md` (D10), and update "Tests that use this
      sample". Run every command of the section as written, from the repository root, against `karu-sqlserver`
      starting with no `legacy` database. `db verify` must print `mapped tables match the model`, and the order list
      must show three live orders. Then clean up with the section's own clean-up line. Covers "README steps work as
      written" and "Sample files unchanged". Verify: paste the commands and their output into the report;
      `git diff --stat origin/main -- samples/legacy-orders` lists only the README.
- [x] 3.4 Follow the new guide section from an empty database: create the database, the application login and the
      reader. Migrate the backoffice sample with `--datasource sqlserver`, start the runtime, sign in as `manager.dev`,
      create a brand and a product, and run `/api/query/catalogue/BrandSummary?p.minPrice=0`. Then do one approval from
      start to finish, as the sample's approval scenario does, and drop the database and logins. Verify: paste the
      commands and their output into the report. A step that does not work as written is fixed in the guide, not
      worked around.
- [x] 3.5 Integration:
      - run `openspec validate add-sqlserver-sample-and-ci`;
      - run the backend gate with both variables set, plus `KARU_TEST_SQLSERVER_REQUIRED=true`. No PostgreSQL or SQL
        Server test may be skipped; list the skip counts per project;
      - run the frontend gate, `cd web && npm ci && npm run build && npx playwright test` (no web change is expected),
        then `dotnet run tools/licence-check.cs`;
      - run the Q8 check from the shared rules.

      Verify: all pass, and the Q8 check prints nothing.

## Workflow follow-up

- After the pull request is open, check that the `backend` job's log shows the SQL Server suites with 0 skipped, then
  archive the change with `/openspec-archive-change add-sqlserver-sample-and-ci`, tick S2–S5 in
  `docs/karu-sqlserver.md`, and note in the design plan anything built differently from it.
