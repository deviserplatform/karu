# Design: add-sqlserver-sample-and-ci

## Context

See proposal.md for the motivation. This change is S5 of `docs/design/karu-sqlserver-plan.md`. S2 to S4 are archived:
the provider, altered tables, `.sql` queries with a read-only login, and existing databases all work on SQL Server.
This change adds no platform code. It changes the sample, CI and the docs, and three small test helpers.

Facts this design builds on (checked on this branch):
- `samples/backoffice/infra/datasources.yaml` declares `default` (sqlite) and `postgres` (postgresql). Its
  `migrations/` holds five scripts per dialect, `0001_create_catalogue` to `0005_add_tax_number`, and one shared
  `model-snapshot.json`.
- A probe copy of the sample with a third data source,
  `sqlserver: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, readOnlyConnectionEnv: KARU_SQLSERVER_READ }`,
  behaves as follows:
  - Without a `.sqlserver.sql` file, `karu validate` fails with KARU327 only.
  - With the PostgreSQL BrandSummary text copied to `BrandSummary.sqlserver.sql`, it validates. No SQL Server key-size
    rule fires on the sample.
  - `karu migrations check` lists `sqlserver: no script numbered 0001` … `0005`.
  - `karu migrations add` refuses with the Q9 message (the dialect folders differ).
- The rule is "same script names in every folder" (Q9). So the SQL Server folder must hold the same five names, and
  each script must be the diff of that step. A single SQL Server `0001` that creates today's schema would not do.
- `tests/Karu.Cli.Tests/CliTests.cs`
  (`Migrations_add_first_migration_for_the_pilot_writes_one_script_per_declared_dialect_and_the_snapshot`) already
  replays the sample's history. It rewinds the catalogue to 0001 (`RewindCatalogueTo0001`), then restores premium, price
  changes, customers and the tax number (`SampleCustomers.Restore`). At each step it runs `karu migrations add`, and it
  compares the SQLite and PostgreSQL scripts with the committed ones byte for byte.
- `tests/Karu.Data.SqlServer.Tests/Migrations/SampleMigrationTests.cs` pins a SQL Server golden first script of today's
  catalogue. Its summary says there is "no committed SQL Server script in the sample yet". The PostgreSQL project's
  `SampleMigrationTests` migrates the committed sample scripts into a fresh schema.
- SQL Server tests skip through three separate points, each reading `KARU_TEST_SQLSERVER`:
  - `tests/Karu.Data.SqlServer.Tests/SqlServerTestLogin.cs`, used by `SqlServerFactAttribute` and the `DbFact` alias;
  - `tests/Karu.Cli.Tests/SqlServerCliSupport.cs` (`SqlServerCliLogin`);
  - `tests/Karu.Runtime.Tests/SqlServerLogin.cs`.
- `.github/workflows/ci.yml` runs PostgreSQL as a service in the `backend` job. `WorkflowTests` pins:
  - the job list and the step list;
  - the timeouts (`40, 20, 30, 15, 10`);
  - 12 `uses:` lines;
  - no `secrets.`, no `|` in `run`, and the comment "throwaway for the service container, not a secret".
- The guide page is `docs/guide/host/databases.md` (the prompt's `docs/guide/databases.md` does not exist). The only
  public "being considered" sentence is `README.md:209`. The SQL Server facts users need already exist, written for
  developers, in `src/Karu.Runtime/README.md`, "Run on SQL Server".
- `legacy-orders` already ships `fixtures/sqlserver.sql`. Its SQL Server storage form is exactly two replacements in a
  copy (`SqlServerCliSample.Form`): `dialect: postgresql` becomes `dialect: sqlserver` once, and `type: timestamp`
  becomes `type: datetime2` three times.
- The open changes `add-nuget-distribution` and `add-dispatch-release` touch only `release-packaging`, so they do not
  overlap this change.

## Goals / Non-Goals

**Goals:**
- The backoffice sample declares SQL Server, and its SQL Server scripts are provably what `karu migrations add` writes.
- One server test proves that the scripts build the model's schema.
- CI runs every SQL Server test and goes red when they would be skipped.
- The guide documents SQL Server as supported.

**Non-Goals:**
- No change under `src/`. The S2–S4 behaviour stays as archived.
- `karu test` stays on SQLite (plan: out of scope).
- No CI job that runs the backoffice runtime on SQL Server; the sample job stays server-free. The manual verify step of
  `docs/karu-sqlserver.md` covers the runtime.
- No change to PostgreSQL skipping in CI. See open question 2 in the final reply.
- Guide pages beyond those D8 and D9 name were first left alone (open question 1). Decided during review, approved by the
  decision-maker: the stale "PostgreSQL only" lines for `schema`, `sequence` and `--schema` (`existing-databases.md`,
  `model-files.md`, `cli.md`), "Refused for a PostgreSQL data source" for `--database` (`configuration.md`), the
  connection sentence of `cli.md` and the id sort order in `entities-and-fields.md` now name SQL Server too. The guide's
  read-only login step became a runnable command with a generated password, and the section shows the runtime start.
- `src/Karu.Runtime/README.md` is not rewritten.

## Decisions

### D1. The sample's SQL Server data source

The third line of the data source file is
`sqlserver: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, readOnlyConnectionEnv: KARU_SQLSERVER_READ }`.
These are the names `src/Karu.Runtime/README.md` already uses, and the data source name follows the dialect, as
`postgres` does.

There is no `platformSchema`: the sample's tables are all managed, so KARU726 does not apply. `default` stays first,
and the selection rule (`--datasource`, then `KARU_DATASOURCE`, then `default`) is unchanged. `readOnlyConnectionEnv`
is required because the sample has the sql query `BrandSummary` (S3).

### D2. The SQL Server scripts are generated by replaying the sample's history

A new test in `CliTests.cs`, `Migrations_add_replays_the_sample_history_for_all_three_dialects`, works like the existing
replay test but declares all three dialects. A new helper, `DeclareAllDialects()`, does that setup:
- it writes `default`, `postgres` and `sqlserver`, each with a test-unique variable as the other helpers do;
- it copies `BrandSummary.postgresql.sql` and `BrandSummary.sqlserver.sql` into the copy.

The test then runs the same five `migrations add` steps. After each step it asserts:
- the printed paths, which are now three scripts plus the snapshot;
- that every written script of every dialect is byte-identical to the committed one;
- at the end, that the snapshot is byte-identical.

The step names are those of the committed scripts. `migrations add` is server-free, so the test always runs.

With `KARU_UPDATE_GOLDEN=1`, the test first copies each written `sqlserver` script into
`samples/backoffice/migrations/sqlserver/`. That is how group 1 creates the folder, once, and it follows the golden
convention of `Karu.Data.SqlServer.Tests`. The SQLite and PostgreSQL scripts are never written back: the test compares
them in every run.

The existing two-dialect replay test stays as it is. Its scenario, schema-migrations "First migration for the pilot",
declares SQLite and PostgreSQL and stays true.

Rejected alternatives:
- Regenerate the whole `migrations/` folder, as the Q9 message advises. That would rewrite the SQLite and PostgreSQL
  scripts into one `0001` and break Q8.
- One SQL Server script that creates today's schema. The names would differ from the other folders, so
  `migrations check` and `migrations add` refuse it.
- Hand-written scripts. The AGENTS rule forbids editing generated migrations, and nothing would prove they match the
  generator.

If a replay step writes a `karu_review(...)` placeholder or an Unsupported line for SQL Server, group 1 stops and
reports it. That is not expected: the steps only create tables and add nullable columns.

### D3. `BrandSummary.sqlserver.sql`

The file holds the same text as `BrandSummary.postgresql.sql`. The probe showed it validates for SQL Server:
- Double-quoted names work, because the driver turns `QUOTED_IDENTIFIER` on.
- `@minPrice` is SQL Server's parameter form.
- There is no `GO` line.
- `GROUP BY b."id", b."name" ORDER BY b."name", b."id"` is valid T-SQL.

Keeping the text identical makes the three files easy to compare. The header comment stays as it is, because it is
true for every dialect.

Parity hazard: SQL Server's `AVG` over `decimal(12,2)` returns `decimal(38,6)`, PostgreSQL returns `numeric` with more
digits, and SQLite returns `REAL`. The D4 test uses prices whose averages are exact (150.00 and 300.00) and compares
numbers, not text. The runtime's column check (KARU713) only checks the type family.

Rejected: a T-SQL rewrite with `CAST(... AS decimal(12,2))`, as in the S3 test fixture. It changes the rounding against
the other dialects for no gain in the sample.

### D4. Migrated schema compared with a fresh schema from the model

Group 1 extends `tests/Karu.Data.SqlServer.Tests/Migrations/SampleMigrationTests.cs`, mirroring the PostgreSQL file:
- `Sample_sqlserver_folder_holds_the_scripts_of_the_other_dialects` is a fact without a server. It checks that the
  file names in `migrations/sqlserver/` equal those of `migrations/sqlite/` and `migrations/postgresql/`.
- `Sample_sqlserver_scripts_build_the_schema_of_the_model` is a `[DbFact]`. It uses two `TestDb` instances:
  - In the first, `MigrationRunner.Migrate(samples/backoffice/migrations/sqlserver)` applies all five scripts. The
    journal lists them with `Checksum.OfFile` checksums, and a second `Migrate` applies nothing.
  - In the second, it applies the model's fresh first script:
    `ScriptWriter.Plan(provider, <temp>, ModelSnapshot.Empty, ModelSnapshot.From(<all managed entities of the sample>), "fresh")`.
    That is what `karu migrations add` writes for a new application. The batches run through the migration session, so
    any `GO` is honoured.
  - It reads one catalogue description of each schema and asserts that the two are equal. The description is a sorted
    list of lines built from `sys.tables`, `sys.columns`, `sys.indexes`/`sys.index_columns`, `sys.foreign_keys`,
    `sys.check_constraints` and `sys.default_constraints`, filtered to `SCHEMA_ID()`.
  - The description holds the type name, `max_length`, precision, scale, nullability, collation, identity, the index
    name, uniqueness, filter and key columns, the foreign-key name, column and referenced table, the check name and
    definition, and the default name and definition. It leaves out object ids and `column_id`: an added column comes
    last in the migrated schema but in declaration order in the fresh one, and only the order may differ.
- `Sample_brand_summary_runs_on_the_migrated_schema` is a `[DbFact]`. It migrates, then inserts two brands, three live
  products (100.00 and 200.00 for the first brand, 300.00 for the second) and one soft-deleted product. It runs the
  sample's `BrandSummary.sqlserver.sql` with Dapper and `minPrice = 0m`. It asserts two rows ordered by brand, counts 2
  and 1, and averages 150.00m and 300.00m.

A difference between the migrated and the fresh schema is a real finding: an S3 alter that does not reproduce the
create. Group 1 reports it with the two description lines. It does not loosen the comparison.

The existing golden first-script tests stay. Only the summary sentence "there is no committed SQL Server script in the
sample yet" is corrected.

### D5. CI fails instead of skipping: `KARU_TEST_SQLSERVER_REQUIRED`

Each of the three skip points computes its skip reason through one small pure function:
`SkipReasonFor(string? connection, string? required)`. It returns:
- `null` when the connection is non-empty;
- `null` when `required` equals `true` (ordinal);
- otherwise today's reason, `KARU_TEST_SQLSERVER is not set; SQL Server tests skipped`.

With the flag set and no connection, the attribute does not skip. The test then fails in its login or `TestDb`
constructor, which already throws a message naming `KARU_TEST_SQLSERVER`. The CI backend job sets
`KARU_TEST_SQLSERVER_REQUIRED: "true"` beside `KARU_TEST_SQLSERVER`. Local runs and contributors without the container
keep today's skips.

Each test project gets a test of the function:
- unset or empty connection and no flag: skipped with the reason;
- flag `true`: not skipped;
- flag `TRUE` or `1`: still skipped, because only `true` counts;
- connection set: not skipped.

Rejected alternatives:
- Parse a `--logger trx` result after `dotnet test` with a new `tools/` script. It is more code and a new CI step, and
  the only skip reason of these tests is the missing variable.
- Grep the test output. `WorkflowTests` forbids pipes in `run`.
- Make SQL Server tests never skip. That breaks the gate for anyone without the container, and the sqlserver-dialect
  "No test server" scenario.

### D6. The CI service and the database step

In `ci.yml`, job `backend`:
- **Service `sqlserver`:**
  - image `mcr.microsoft.com/mssql/server:2019-latest`, port `"1433:1433"`;
  - env `ACCEPT_EULA: "Y"`, `MSSQL_PID: Developer` and `MSSQL_SA_PASSWORD: Karu-ci-2019`;
  - options `--health-cmd "/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P Karu-ci-2019 -Q 'SELECT 1' -b"`,
    `--health-interval 10s`, `--health-timeout 5s`, `--health-retries 30`.
  - The local container of this image has `/opt/mssql-tools18/bin/sqlcmd`.
  - A comment says that `ACCEPT_EULA` accepts Microsoft's licence for the image, which Karu uses for development and
    CI only (Q2), and that the password is a throwaway for the service container, not a secret.
- **Job env:** `KARU_TEST_SQLSERVER: Server=localhost,1433;User Id=sa;Password=Karu-ci-2019;Database=karu;TrustServerCertificate=true`
  and `KARU_TEST_SQLSERVER_REQUIRED: "true"`.
- **Step `Create SQL Server database`**, after "Raise PostgreSQL max_connections" and before "Test solution":
  - env `MSSQL: ${{ job.services.sqlserver.id }}`;
  - run `docker exec "$MSSQL" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P Karu-ci-2019 -b -Q "CREATE DATABASE karu"`;
  - `-b` makes sqlcmd exit non-zero on a SQL error, so a failure stops the job;
  - the tests allow SNAPSHOT isolation themselves (S2).

The password is the same literal in all four places, and `WorkflowTests` asserts that.

`WorkflowTests` changes:
- `Backend_job_runs_tests_against_a_postgres_service` becomes `Backend_job_runs_tests_against_postgres_and_sqlserver_services`.
  It asserts the PostgreSQL settings as before plus every value above, and the step list gains
  `Create SQL Server database` at index 6.
- `Failures_are_not_masked` expects timeouts `60, 20, 30, 15, 10` (D7).
- The `uses:` count stays 12, because services are not `uses:` lines.

### D7. Backend timeout 60 minutes (please review)

The backend job now pulls a 1.5 GB image, waits for SQL Server to be healthy and runs every SQL Server suite on top of
today's 40-minute budget. 60 minutes leaves room without hiding a hang. The alternative is to keep 40 and raise it after
the first run. That risks a red first CI run on the pull request, which is the review evidence.

### D8. The guide's SQL Server section

`docs/guide/host/databases.md`:
- The intro becomes "SQLite, PostgreSQL or SQL Server". "The sample declares two" becomes three, with the third line.
- The key table:
  - `dialect` takes `sqlserver`;
  - `connectionEnv` applies to `postgresql`, `sqlserver`;
  - a new row: `readOnlyConnectionEnv` applies to `sqlserver`, required when the model has sql queries;
  - `platformSchema` applies to `postgresql`, `sqlserver`.
- "Applying migrations" gains a SQL Server example, and "Backups" gains one sentence (`BACKUP DATABASE` / restore with
  the server's own tools).
- A new `## SQL Server` section comes before "Platform tables", with these parts:
  1. **Version and setup.** SQL Server 2019 or later. The database must exist. A development container command block,
     with the note that the image is for development and its licence is accepted by `ACCEPT_EULA=Y`.
  2. **SNAPSHOT isolation.** `ALTER DATABASE [<db>] SET ALLOW_SNAPSHOT_ISOLATION ON;`, run once by a `db_owner`. Startup
     and `karu migrate` refuse with that statement when it is off.
  3. **The application login and its permissions.** It must not be `sa`. It owns its default schema. It needs
     `CREATE TABLE`, and `CREATE SCHEMA` when `platformSchema` names a missing schema. It reads `sys.databases` and
     `sys.tables`. The `CREATE LOGIN`/`CREATE USER`/`CREATE SCHEMA`/`GRANT` block comes from the runtime README.
  4. **The read-only login.** `readOnlyConnectionEnv`, the `db_datareader`-only user with the application's default
     schema, the startup checks (exit 2 when unset, exit 3 when it can write or has another default schema), and that
     `karu migrate`, `karu migrations` and `karu db` never read it.
  5. **Adding SQL Server to an application that already has migrations (Q9).** Today's rule and the "recreate each
     database" advice.
  6. **Differences from SQLite and PostgreSQL**, from the plan (Design 2 table, F5, F6, Q5, Q6):
     - the binary collation;
     - trailing spaces equal, also in unique checks;
     - characters above U+FFFF sort before U+E000–U+FFFF;
     - values that differ only in trailing spaces tie in a sort;
     - uuid byte order;
     - the 2,098-value limit and `tooManyValues`;
     - `GO` batches in generated scripts, but none in `.sqlserver.sql` files, whose parameters are `@name`;
     - unique string `max` at most 850, string id at most 450, composite key at most 900 bytes;
     - a change of `max` alone writes no script;
     - mapped tables keep the database's own comparison, and `datetime`/`datetime2`/`smalldatetime` are UTC with a
       declared type, with a link to [Existing databases](../build/existing-databases.md);
     - `karu test` runs on SQLite.

The guide uses `karu ...` commands, like the rest of the guide, not `dotnet run --project`. The section must work as
written: group 3 runs it against the container from an empty database and records the output.

`README.md`:
- line 24: the diagram node becomes `"SQLite, PostgreSQL or SQL Server"`;
- line 48: "an existing SQLite, PostgreSQL or SQL Server database";
- line 209: "**Databases:** SQLite, PostgreSQL and SQL Server (2019 or later). Other databases, such as MySQL, are being
  considered for a later stage."

`docs/guide/README.md`:
- line 36: the Databases row reads "SQLite, PostgreSQL and SQL Server, ...";
- line 55: "migrations for SQLite, PostgreSQL and SQL Server".

### D9. Sample-derived guide statements

These describe the backoffice sample, which now declares three dialects, so they change with it:
- `docs/guide/build/app-repository.md`: the tree gains `BrandSummary.sqlserver.sql` and
  `sqlserver/0001_create_catalogue.sql`.
- `docs/guide/concepts.md`: the feature listing gains `BrandSummary.sqlserver.sql`.
- `docs/guide/build/migrations.md`:
  - the files tree gains `sqlserver/`;
  - the data source block gains the third line;
  - the "SQLite and PostgreSQL scripts differ" bullet adds that SQL Server uses `ALTER TABLE` with `GO` batches and
    recreates the indexes on a changed column.
- `docs/guide/build/queries-and-reports.md:113`: "The sample declares SQLite, PostgreSQL and SQL Server, so it has
  `BrandSummary.sqlite.sql`, `BrandSummary.postgresql.sql` and `BrandSummary.sqlserver.sql`".

### D10. legacy-orders README: "Run it on SQL Server"

The section follows "Run it on PostgreSQL" and uses the development container of `src/Karu.Runtime/README.md`. All
commands run from the repository root:
1. Create a database `legacy`, allow SNAPSHOT isolation, and create a login `legacy_app` that owns its own default
   schema, with `CREATE TABLE`, `CREATE VIEW` and `CREATE SCHEMA` granted.
2. Load the fixture as that login, so the tables land in its schema:
   `podman exec -i karu-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U legacy_app -P ... -d legacy -I < samples/legacy-orders/fixtures/sqlserver.sql`.
   `-I` turns quoted identifiers on, and `GO` lines are honoured.
3. Copy the sample to a temporary folder. Apply the two replacements with
   `sed -i 's/dialect: postgresql/dialect: sqlserver/; s/type: timestamp/type: datetime2/g'` on the copy's
   `infra/storage/sales.yaml`. The text says that exactly one and three lines change.
4. Append `sql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, platformSchema: karu_platform }` to the
   copy's data sources, then export `KARU_SQLSERVER_CONNECTION`.
5. Run `karu db verify <copy> --datasource sql` (`mapped tables match the model`), then start the runtime with
   `--datasource sql`, and list orders as the SQLite section does.

The same section explains why a copy is used: the sample's storage file is written for PostgreSQL, and a storage file
has one `dialect`. "Tests that use this sample" adds that `tests/Karu.Data.SqlServer.Tests` also runs
`MappedBehaviourTests` (since S4) and that `LegacyOrdersScenarioTests` runs `karu test` with the SQL Server form.

Group 3 runs every command as written and records the output.

### D11. Group split

The three groups the prompt asks for:
1. **Sample.** It owns `samples/backoffice/` and every sample-based test it breaks.
2. **CI.** It owns `ci.yml`, `WorkflowTests` and the three skip points. It runs in parallel with group 1, with disjoint
   files.
3. **Docs.** It runs after both. It also runs the integration gate, so no fourth group is needed.

A docs-only group is normally avoided. Here the prompt asks for it, and its pages describe the finished sample and CI,
so it comes last.

## Risks / Trade-offs

- [A replay step writes a different SQL Server script than expected, or a review placeholder] → Group 1 stops and
  reports it (D2). The SQLite and PostgreSQL bytes are asserted in the same run, so Q8 stays proven.
- [The migrated and fresh schemas differ: an S3 alter that does not reproduce the create] → The D4 test shows the lines.
  Group 1 reports it and does not loosen the comparison. Fixing it would be a provider change, outside this change.
- [Adding a data source to the shared sample breaks sample-based tests] → Copies that rewrite the data sources must also
  delete `BrandSummary.sqlserver.sql`, or they get KARU604. Tests that pin the data source list must list three. Group 1
  owns the known ones (`PilotModelTests`, `CliTests`, `MigrationsAlterTests`, `MigrateReviewTests`) and runs the full
  backend suite to find the rest.
- [`2019-latest` moves under CI] → The same floating-tag policy as `postgres:17`. The health check and the database step
  fail loudly if the tools path moves. See open question 3.
- [A CI runner without enough memory for SQL Server] → GitHub's `ubuntu-latest` runners have 16 GB; SQL Server needs 2.
- [The SQL Server password in the workflow] → It is a throwaway for a container that lives only for the job. It is
  marked as such, as the PostgreSQL one is, and `WorkflowTests` still forbids `secrets.`.
- [Doc steps that do not work] → Groups 3 and the integration step run the guide section and the legacy-orders section
  against the container from an empty database, and record the output.

## Migration Plan

Nothing to migrate. Existing SQLite and PostgreSQL databases of the sample keep their journals: their scripts are
byte-identical. A developer who wants the sample on SQL Server creates an empty database and runs
`karu migrate samples/backoffice --datasource sqlserver`. Rollback is a revert of the branch.
