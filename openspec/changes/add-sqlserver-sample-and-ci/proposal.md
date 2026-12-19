# Proposal: add-sqlserver-sample-and-ci

## Why

After S2–S4, Karu runs on SQL Server, but nothing shows or guards it end to end. The backoffice sample does not declare a
`sqlserver` data source. CI never starts a SQL Server, so every SQL Server server test is skipped there. The public
guide and README still say SQL Server is "being considered".

This change is S5 of `docs/design/karu-sqlserver-plan.md` ("Verification", Q2, Q9). When it is done, SQL Server is a
supported database: the sample migrates on it, CI tests it, and the guide documents it.

## What Changes

- **Backoffice sample.**
  - `samples/backoffice/infra/datasources.yaml` gains a third data source:
    `sqlserver: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, readOnlyConnectionEnv: KARU_SQLSERVER_READ }`.
    The `default` SQLite data source stays first and stays the default.
  - `samples/backoffice/migrations/sqlserver/` holds `0001_create_catalogue.sql` to `0005_add_tax_number.sql`, the same
    numbers and names as `sqlite/` and `postgresql/`. Each script is exactly what `karu migrations add` writes for SQL
    Server at that step of the sample's history. A server-free CLI test replays that history and pins each script byte
    for byte.
  - `features/catalogue/BrandSummary.sqlserver.sql` is new. It is the T-SQL form of the PostgreSQL file.
  - One server test migrates an empty SQL Server schema with the five scripts. It then checks the result against the
    schema that the current model creates in one fresh script: tables, columns, types, nullability, collations, keys,
    indexes and constraints. It also runs `BrandSummary.sqlserver.sql` on the migrated schema.
  - The SQLite and PostgreSQL scripts, `model-snapshot.json` and the other two BrandSummary files stay byte-identical
    (Q8).
- **legacy-orders sample.** S4 is archived, so this part is in scope. Its README gains "Run it on SQL Server". The
  section loads `fixtures/sqlserver.sql`, applies the SQL Server storage form to a copy, adds a `sqlserver` data source
  to that copy, then runs `karu db verify` and the runtime. The sample's own files do not change.
- **CI.**
  - The `backend` job of `.github/workflows/ci.yml` gains:
    - a SQL Server 2019 service container with a health check;
    - a step that creates the database `karu`;
    - `KARU_TEST_SQLSERVER`, with a throwaway test password written in the workflow;
    - `KARU_TEST_SQLSERVER_REQUIRED: "true"`.
  - With that flag set, a SQL Server test fails instead of being skipped when `KARU_TEST_SQLSERVER` is missing, so CI
    fails when SQL Server tests would be skipped.
  - The backend timeout goes from 40 to 60 minutes (please review, design D7).
  - `WorkflowTests` pins all of this.
- **Docs.**
  - `docs/guide/host/databases.md` gains a SQL Server section. (The prompt says `docs/guide/databases.md`; the page
    lives under `host/`.) The section covers setup, SNAPSHOT isolation, the read-only login, the permissions Karu
    needs, and the differences the plan lists.
  - The README's "being considered" sentence about SQL Server becomes "supported". MySQL stays "being considered".
  - README.md lists SQL Server where it lists the databases.
  - Guide sentences that describe the backoffice sample's data sources, its migration folders or its BrandSummary files
    are corrected to include SQL Server.

No new package. No ADR. ADRs relied on: ADR-0021 (dialect provider), ADR-0047 (driver licence exception, binary
collation, application lock; amended in S3 with the read-only login), ADR-0048 (mapped text comparison and UTC), and
ADR-0042 (storage mapping, amended in S4).

Models touched: the infrastructure model of `samples/backoffice` (`infra/datasources.yaml`) and the sample's
developer SQL (`BrandSummary.sqlserver.sql`). The application and UI models do not change. No platform code changes.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `sqlserver-dialect`:
  - "SQL Server tests" gains the required mode.
  - New requirements cover the backoffice sample on SQL Server, the check of its migrated schema, the legacy-orders
    README section, and SQL Server as a documented, supported database.
- `continuous-integration`: "Backend job" runs the SQL Server tests against a service container and fails when they
  would be skipped.

## Impact

- `samples/backoffice/infra/datasources.yaml`, `samples/backoffice/migrations/sqlserver/` (new),
  `samples/backoffice/features/catalogue/BrandSummary.sqlserver.sql` (new).
- Tests:
  - New tests: a CLI replay test, and a SQL Server migration test in `tests/Karu.Data.SqlServer.Tests`.
  - Sample-based tests change where they pin the data source list or delete the other dialects' BrandSummary files in a
    copy: `PilotModelTests`, `CliTests`, `MigrationsAlterTests`, `MigrateReviewTests`, and any other test the gate
    shows.
  - The three SQL Server skip points honour `KARU_TEST_SQLSERVER_REQUIRED`.
  - `WorkflowTests` covers the new CI settings.
- `.github/workflows/ci.yml` (backend job only).
- Docs: `README.md`, `docs/guide/host/databases.md`, `docs/guide/README.md`, `docs/guide/build/app-repository.md`,
  `docs/guide/concepts.md`, `docs/guide/build/migrations.md`, `docs/guide/build/queries-and-reports.md` and
  `samples/legacy-orders/README.md`.
- CI cost: the backend job pulls the SQL Server image (about 1.5 GB) and runs the SQL Server suites. Microsoft's image
  licence is accepted for CI only (Q2); users never need it.
