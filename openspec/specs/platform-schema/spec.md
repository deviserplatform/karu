# platform-schema Specification

## Purpose
Keeps Karu's platform tables and both migration journals in a PostgreSQL schema of their own, so they never mix with
the tables of an existing database, without moving the tables of installs that do not ask for it.

## Requirements

### Requirement: Platform schema setting
A `postgresql` or `sqlserver` data source in `infra/datasources.yaml` SHALL accept `platformSchema`, a name matching
`^[a-z_][a-z0-9_]*$` of at most 63 bytes. KARU725 MUST refuse the key on a `sqlite` data source, a name starting with
`pg_` on `postgresql`, and the names `sys`, `guest`, `information_schema` or a `db_` prefix on `sqlserver`. When the
model has a mapped entity, a `postgresql` or `sqlserver` data source without `platformSchema` MUST get warning KARU726.

#### Scenario: Schema declared
- **GIVEN** `postgres: { dialect: postgresql, connectionEnv: KARU_DB, platformSchema: karu }`
- **WHEN** the model is loaded
- **THEN** loading succeeds without diagnostics, and the data source's platform schema is `karu`

#### Scenario: Refused on SQLite
- **GIVEN** `default: { dialect: sqlite, file: data/app.db, platformSchema: karu }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU725 at `platformSchema`

#### Scenario: Reserved prefix
- **GIVEN** a postgresql data source with `platformSchema: pg_karu`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU725 at `pg_karu`

#### Scenario: Schema declared on SQL Server
- **GIVEN** `sql: { dialect: sqlserver, connectionEnv: KARU_DB, platformSchema: karu }`
- **WHEN** the model is loaded
- **THEN** loading succeeds without diagnostics, and the data source's platform schema is `karu`

#### Scenario: Reserved name on SQL Server
- **GIVEN** a sqlserver data source with `platformSchema: db_owner`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU725 at `db_owner`

#### Scenario: Mapped model without a platform schema
- **GIVEN** a model with a mapped entity and `postgres: { dialect: postgresql, connectionEnv: KARU_DB }`
- **WHEN** `karu validate` runs
- **THEN** it reports warning KARU726 at `postgres` and exits 0

#### Scenario: Mapped sample sets a platform schema
- **GIVEN** `samples/legacy-orders`, whose postgresql data source sets `platformSchema: karu_platform`
- **WHEN** `karu validate samples/legacy-orders` runs
- **THEN** it reports no KARU726

#### Scenario: Mapped model on SQL Server without a platform schema
- **GIVEN** a model with a mapped entity and `sql: { dialect: sqlserver, connectionEnv: KARU_DB }`
- **WHEN** `karu validate` runs
- **THEN** it reports warning KARU726 at `sql` and exits 0

### Requirement: Platform names qualified by the schema
Every statement that reads or writes a platform table, the platform journal `karu_platform_migrations` or the
application journal `karu_migrations` SHALL name it through `PlatformNames`: qualified as `"<schema>"."<table>"` when
the data source sets `platformSchema`, and unqualified otherwise.

#### Scenario: Pending approvals query qualified
- **GIVEN** a PostgreSQL provider with platform schema `karu`
- **WHEN** the pending-approval inbox query is compiled
- **THEN** every joined platform table is written `"karu"."karu_…"`

#### Scenario: No schema keeps today's SQL
- **GIVEN** a provider without a platform schema
- **WHEN** the golden SQL tests run
- **THEN** every existing golden file matches byte for byte

### Requirement: Platform names spelled in one file
No platform table or journal name MUST appear in a string literal under `src/` outside
`src/Karu.Data/Platform/PlatformNames.cs` and `src/Karu.DevIdentityServer/SignInPage.cs` (whose `karu_user` is an HTML
form field, not a table; decided during apply). A test MUST fail the build otherwise.

#### Scenario: Stray literal fails the build
- **GIVEN** a source file under `src/` other than the two allow-listed files containing the string literal `"SELECT * FROM karu_job_run"`
- **WHEN** the test suite runs
- **THEN** the platform name source test fails naming that file, line and `karu_job_run`

### Requirement: Platform tables created in the platform schema
When `platformSchema` is set, the PostgreSQL provider SHALL create the schema if it is missing, and SHALL run the
embedded platform scripts under `SET LOCAL search_path` inside the platform initialization transaction. The scripts
and their checksums MUST stay unchanged. `karu migrate` SHALL create the schema before creating `karu_migrations`
in it. No connection-level search path MUST be set.

#### Scenario: Fresh database
- **GIVEN** an empty PostgreSQL database and a data source with `platformSchema: karu`
- **WHEN** `karu migrate` runs and then the runtime starts
- **THEN** schema `karu` holds the 16 platform tables, `karu_platform_migrations` and `karu_migrations`, and the
  current schema holds only the application's tables

#### Scenario: Search path does not leak
- **GIVEN** a runtime that has initialized the platform schema `karu`
- **WHEN** a later request runs on a pooled connection
- **THEN** `current_schema()` on that connection is the connection's own schema, not `karu`

#### Scenario: Features work end to end
- **GIVEN** a model with approvals, audit, notifications, a scheduled job and an idempotent command, on a data source
  with a platform schema, and a current schema holding no platform tables
- **WHEN** a record is created, approved, audited, notified, a job runs and the command is repeated with the same key
- **THEN** every step succeeds and the current schema still holds no relation named `karu_%`

### Requirement: Guard against two platform histories
When `platformSchema` names a schema other than the connection's current schema, and the current schema already holds a
platform table or journal, startup MUST exit 3 and `karu migrate` MUST exit 1 before writing anything. The message
SHALL list `CREATE SCHEMA IF NOT EXISTS` and one `ALTER TABLE … SET SCHEMA` per table found. When the configured
schema also holds `karu_platform_migrations`, the message SHALL name both schemas and give no steps. Only the current
schema is inspected.

#### Scenario: Existing install opts in
- **GIVEN** a database whose platform tables are in `public`, and the data source now sets `platformSchema: karu`
- **WHEN** the runtime starts
- **THEN** it exits 3 listing `ALTER TABLE "public"."karu_user" SET SCHEMA "karu";` among the steps, and nothing is created in `karu`

#### Scenario: Steps applied
- **GIVEN** the same database after the printed steps have been run
- **WHEN** the runtime starts
- **THEN** it starts, applies no platform script again, and earlier audit entries are still readable

#### Scenario: Migrate refuses too
- **GIVEN** the database of "Existing install opts in"
- **WHEN** `karu migrate` runs
- **THEN** it exits 1 with the same steps, and no `karu_migrations` table is created in `karu`

#### Scenario: Two histories
- **GIVEN** platform tables in both `public` and `karu`, and `platformSchema: karu`
- **WHEN** the runtime starts
- **THEN** it exits 3 naming both schemas, without `ALTER TABLE` steps

#### Scenario: Other schemas ignored
- **GIVEN** another schema of the same database that holds platform tables, which is neither the current schema nor
  the platform schema
- **WHEN** the runtime starts with `platformSchema` set
- **THEN** the guard reports nothing

### Requirement: Platform schema never shared with application tables
When `platformSchema` is set and the connection's search_path resolves to it, startup MUST exit 3 and `karu migrate`
MUST exit 1 before writing anything. The search_path resolves to it when its first entry that names an existing schema
or the platform schema is the platform schema, with `"$user"` read as the role name. The message SHALL name the
platform schema, the data source, the search_path and, for `"$user"`, the role.

#### Scenario: Role named like the platform schema
- **GIVEN** an empty database, a role `karu` with the default search_path `"$user", public`, and `platformSchema: karu`
- **WHEN** `karu migrate` runs or the runtime starts
- **THEN** it refuses with `platformSchema 'karu' of data source 'postgres' would also hold the application's tables:
  the search_path is "$user", public, and "$user" is the role 'karu'.`, and no schema `karu` is created

#### Scenario: Another schema comes first
- **GIVEN** a role `karu`, the search_path `public, "$user"`, and `platformSchema: karu`
- **WHEN** the runtime starts
- **THEN** the guard reports nothing, and the application's tables stay in `public`
