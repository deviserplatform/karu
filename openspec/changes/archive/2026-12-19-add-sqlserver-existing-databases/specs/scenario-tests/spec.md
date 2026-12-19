## MODIFIED Requirements

### Requirement: Isolated deterministic execution
Every scenario SHALL use a fresh private SQLite database holding the mapped entities' tables built from their mapping,
then committed SQLite migrations applied, and platform registries synchronised. Engine timestamps and `$now` MUST share
a fixed clock, using optional ISO-8601 now or default 2026-01-01T00:00:00Z. Temporary storage MUST be cleaned up on
success and failure; deployment databases MUST remain untouched.

#### Scenario: Repeatability and cleanup
- **GIVEN** two cases using the same unique values and no explicit now
- **WHEN** the suite runs twice
- **THEN** neither case sees another's data, engine timestamps use the default instant, each run agrees, and temporary databases/connections are cleaned up after success or failure

#### Scenario: SQLite only without touching deployment data
- **GIVEN** a model with SQLite migrations and configured deployment database paths or PostgreSQL connection variables
- **WHEN** its scenarios run
- **THEN** only private SQLite storage is used and deployment databases remain untouched; missing SQLite migrations or migration errors fail rather than generating schema

#### Scenario: Mapped tables in the scenario database
- **GIVEN** `samples/legacy-orders`, whose entities are all mapped and which has no `migrations/` folder
- **WHEN** `karu test samples/legacy-orders` runs
- **THEN** each case runs on a private database holding the mapped tables, the mapped schema check passes, and every case passes

#### Scenario: Storage file for SQL Server
- **GIVEN** a copy of `samples/legacy-orders` whose storage file has `dialect: sqlserver` and `type: datetime2`, and a `sqlserver` data source
- **WHEN** `karu test` runs on the copy
- **THEN** each case runs on a private SQLite database, no SQL Server connection is opened, and every case passes
