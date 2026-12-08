# Proposal: add-platform-schema

Change C2 of the brownfield plan ([docs/design/karu-brownfield-plan.md](../../../docs/design/karu-brownfield-plan.md),
decision B7, Design section 5). It needs no earlier brownfield change. C3 `add-db-import` builds on it.

## Why

Karu's platform tables (`karu_user`, approvals, audit, notifications, jobs, command requests) and both migration journals
are created under unqualified names, so they land in the connection's current schema. On an existing database that
schema usually belongs to another application. Karu's history tables should not appear among a legacy application's
tables, and a database administrator should be able to grant, back up and drop them as one schema.

## What Changes

- **`platformSchema` on a PostgreSQL data source.** `infra/datasources.yaml` accepts `platformSchema: <name>` on a
  `postgresql` entry (pattern `^[a-z_][a-z0-9_]*$`, at most 63 bytes, not `pg_*`). If it is absent, names stay unqualified as
  today, so existing installs never move tables. It is refused on `sqlite` (new KARU725). A model with mapped entities
  and a PostgreSQL data source without `platformSchema` gets a warning (new KARU726).
- **One place for platform names.** A new `PlatformNames(schema?)` builds every platform table name and both journal
  names. It replaces the static `PlatformSchema.TableName`, the registry name switch in `PlatformRegistrySynchronizer`,
  the fixed joins in `PlatformQueryCompiler`, and every raw `karu_` literal in the stores, the platform SQL builder and
  the PostgreSQL journals. `PlatformInsert` takes a `PlatformTable` instead of a table name string.
- **Creation in the schema.** In the platform initialization transaction, the PostgreSQL provider runs
  `CREATE SCHEMA IF NOT EXISTS` and `SET LOCAL search_path`, so the embedded scripts `0001`–`0006` run unchanged and
  keep their checksums. The application journal `karu_migrations` and the platform journal
  `karu_platform_migrations` are both qualified. No connection-level `Search Path` is set.
- **Startup guard.** When `platformSchema` names a schema and the connection's current schema already holds Karu
  platform tables or journals, startup refuses (exit 3) and `karu migrate` refuses (exit 1). The message lists the
  `ALTER TABLE … SET SCHEMA` steps, so two platform histories never exist side by side. It also refuses a
  `platformSchema` that the connection's search_path resolves to (for example a role named like the schema with the
  default `"$user", public`), because the application's tables would then be created in it (amended during apply).
- **Source check.** A test fails the build if a platform table or journal name appears in a string literal in
  `src/` outside `PlatformNames.cs` (and the dev sign-in page's `karu_user` form field).
- **Sample.** `samples/legacy-orders` sets `platformSchema: karu_platform` on its `postgres` data source (not `karu`,
  which the dev role's `"$user"` would resolve to).
- **No BREAKING change.** Without `platformSchema` the database layout and every golden file stay as they are today,
  and SQLite output stays byte-identical. `samples/backoffice` is unchanged.

## Capabilities

### New Capabilities
- `platform-schema`: the `platformSchema` setting, qualified platform names, creating platform tables in that schema,
  the startup guard, and the source check.

### Modified Capabilities
- `model-loading`: the data source declaration accepts `platformSchema` on PostgreSQL.
- `platform-records`: platform migrations and their journal live in the configured platform schema.

## Decisions relied on

- **ADR-0043 (new, Proposed with this change):** platform tables in a configurable PostgreSQL schema. It records B7,
  the search-path-per-transaction choice, and the guard.
- ADR-0021 (dialect providers): unchanged; one data source per process, and the provider owns its platform SQL.
- ADR-0025 (multi-step approvals) and ADR-0032 (idempotent commands): unchanged; their tables move with the setting.

## Models touched

- **Infrastructure:** `infra/datasources.yaml` gets the optional `platformSchema` key.
- **Application, UI:** unchanged.

## Impact

- New: `src/Karu.Data/Platform/PlatformNames.cs`, `src/Karu.Data.PostgreSql/PlatformSchemaGuard.cs`, ADR-0043.
- Changed: `schemas/datasources.schema.json`, `DataSourceDef`, `DatasourceRules`, `Codes`; `PlatformContracts.cs`,
  `PlatformQueries.cs`, `PlatformRegistrySynchronizer.cs`, the stores that insert platform rows (approvals, audit,
  notifications, jobs, command requests), `PlatformQueryCompiler`, `SqlKataQueryCompiler`; `PostgreSqlProvider`,
  `PostgreSqlPlatformSql`, `PostgreSqlJournalSql`, `SqliteJournalSql`, `SqlitePlatformSql`; `DataSources.Select`;
  `MigrationStatus`, `MigrationRunner`; `docs/design/platform-tables.md` and the host guide.
- Diagnostics: new KARU725, KARU726.
- Dependencies: none added.
