# Proposal: PostgreSQL dialect

## Why

Karu runs on SQLite only: the loader rejects any other dialect, migrations exist only under `migrations/sqlite/`,
and SQLite allows one writer at a time, which caps the pilot's targets (design plan D19). ADR-0021 built the
dialect boundary so a second database is one provider and no engine changes; PostgreSQL is the next database in
the design plan, and adding it now proves the boundary before more engines (commands, views) rely on it.

## What Changes

- **PostgreSQL provider.** A new provider stores values in PostgreSQL's native types (`bigint` identity ids,
  `numeric(p,s)`, `boolean`, `date`, `timestamptz`, `text`), renders its DDL, inserts with `RETURNING`, maps
  unique violations to fields and compiles queries through the query library's PostgreSQL compiler.
- **ADR-0002 text matching kept on PostgreSQL.** `contains` and `startsWith` stay case-insensitive for ASCII
  letters only and case-sensitive for every other letter, as on SQLite.
- **Named data sources.** `infra/datasources.yaml` may declare several named data sources; `default` is still
  required. A data source is either `dialect: sqlite` with a `file`, or `dialect: postgresql` with
  `connectionEnv`, the name of an environment variable that holds the connection string. YAML never holds a
  connection string or a password. The CLI and runtime pick one with `--datasource <name>` or `KARU_DATASOURCE`
  (default `default`); one process serves one data source (ADR-0021).
- **Model checked against every declared dialect.** Decimal precision is checked against the strictest declared
  dialect, because the same model and snapshot serve all of them (SQLite 15, PostgreSQL 28).
- **One script per declared dialect.** `karu migrations add` writes the next script under
  `migrations/<dialect>/` for every dialect declared in `infra/datasources.yaml`, with the same number and name,
  and refuses when the dialect folders do not hold the same script names.
- **Migrate and startup on PostgreSQL.** `karu migrate` and the startup drift check work against a PostgreSQL
  database (which must already exist). An unreachable server, or an unset connection variable, is reported as
  such instead of as "not migrated".
- **Sample backoffice on both databases.** `samples/backoffice/infra/datasources.yaml` declares `default`
  (SQLite, unchanged) and `postgres` (PostgreSQL, `connectionEnv: KARU_POSTGRES_CONNECTION`); the sample gains
  `migrations/postgresql/0001_create_catalogue.sql`. The SQLite script and the snapshot stay byte-identical.
- **Local PostgreSQL for development and tests.** A documented podman container (`postgres:17-alpine`). The
  PostgreSQL integration tests run when `KARU_TEST_POSTGRES` holds a connection string and are skipped
  otherwise; golden DDL and golden SQL for PostgreSQL always run.
- **New package (named by this task): `Npgsql` 10.0.3** (PostgreSQL Licence, open source), referenced only by
  the PostgreSQL provider with `PrivateAssets="compile"`.
- **Not breaking for SQLite models.** An existing `default: { dialect: sqlite, file: ... }` keeps loading and
  running unchanged, with no new database or script. Only the unknown-dialect message changes: it now lists
  `sqlite, postgresql`.

## Capabilities

### New Capabilities

- `postgresql-dialect`: how the PostgreSQL provider stores and reads every field type, its DDL, inserts, unique
  violations, connections, query compilation and ADR-0002 text matching.

### Modified Capabilities

- `model-loading`: datasource declaration (named data sources, `postgresql`, `connectionEnv`) and dialect
  limits checked against every declared dialect.
- `schema-migrations`: scripts generated for every declared dialect; `migrate` and the startup check select a
  data source and work on PostgreSQL; unreachable data sources reported as such.
- `sqlite-dialect`: the project boundary now names the PostgreSQL driver and a shared query-compilation part;
  the golden-SQL test compiles through the providers' compilers.

## Design decisions relied on

- ADR-0002 (structured conditions): `contains`/`startsWith` are case-insensitive for ASCII letters only.
- ADR-0003 (SqlKata compiles, Dapper executes, behind the query-compiler interface): the PostgreSQL provider
  uses SqlKata's PostgreSQL compiler behind the same interface.
- ADR-0006 (generated SQL migrations per dialect): a second script set, `migrations/postgresql/`.
- ADR-0021 (one dialect provider per database): the PostgreSQL provider, one dialect per process. This change
  amends ADR-0021's "only SQLite is built for the MVP" and records named data sources.

## Models touched

- **Application model:** no change.
- **UI model:** no change.
- **Infrastructure model:** yes. `infra/datasources.yaml` gets named data sources, `dialect: postgresql` and
  `connectionEnv`; `schemas/datasources.schema.json` changes accordingly.

## Impact

- Code: new `src/Karu.Data.PostgreSql` and `src/Karu.Data.SqlKata` (shared compiler moved out of
  `Karu.Data.Sqlite`), new `src/Karu.Data.Providers` (selects and builds a provider from a data source);
  `Karu.Model` (datasource rules, limits per dialect), `Karu.Metamodel` (`DataSourceDef`), `Karu.Data`
  (migration status for server databases), `Karu.Cli` and `Karu.Runtime` (`--datasource`).
- Tests: new `tests/Karu.Data.PostgreSql.Tests`; boundary, golden, model, CLI and runtime tests extended.
- Sample: `samples/backoffice/infra/datasources.yaml`, new `samples/backoffice/migrations/postgresql/`.
- Docs: ADR-0021 amendment, design plan, `src/Karu.Runtime/README.md` (running on PostgreSQL with podman).
- Dependencies: `Npgsql` 10.0.3 (NuGet). No npm package.
- Web renderer and Playwright e2e: unchanged; they keep running on SQLite.
