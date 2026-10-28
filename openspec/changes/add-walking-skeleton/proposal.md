# Proposal: Walking skeleton (Phase 1) with the Product entity

## Why

Phase 0 ended with four throwaway spikes and twenty-one ADRs, but no production code. Phase 1 needs one thin
slice that runs every layer of Karu end to end, so later features (commands, state machines, extensions,
permissions, jobs) grow on a path that already works and is tested. The pilot (ADR-0020, back office of a
consumer-electronics web shop) names the first entity: Product in a `catalogue` feature.

## What Changes

- New .NET 10 solution (`Karu.slnx`) with production projects for the metamodel, the model loader and
  validator, the database-neutral data engine, the SQLite dialect provider, the default UI, the runtime host
  and the CLI, plus an Angular 22 renderer under `web/`. AGENTS.md gets real build and test commands.
- Model loading: `app.yaml` (manifest with `schemaVersion: 1`) and `features/catalogue/catalogue.app.yaml`
  are parsed with file:line:col positions, checked against JSON Schemas, checked by cross-file rules, and
  turned into an immutable metamodel. Errors stop startup. Infrastructure model: `infra/datasources.yaml`
  names the dialect (`sqlite`) and the database file.
- SQLite dialect provider (ADR-0021): connection factory, query compiler (SqlKata), value converter, type
  mapper, DDL generator and write builder. Engines stay free of SqlKata and database drivers. A golden-SQL
  test compiles the list query with SqlKata's SQLite, PostgreSQL and SQL Server compilers.
- Migrations (ADR-0006): `karu migrations add` diffs the metamodel against the last model snapshot and writes
  `migrations/sqlite/0001_create_product.sql` (create table only in this change); `karu migrate` applies
  pending scripts and records them in a journal table. The runtime refuses to start when a script is
  unapplied, an applied script changed, or the model has schema changes no script covers.
- Data API: list Products (paging, sort) through the query compiler and Dapper; create a Product with
  server-side field rules and field-level errors.
- Default UI (ADR-0007): the runtime computes a list page and a create-form page per aggregate entity and
  serves them as metadata. No UI YAML in this change.
- Angular renderer (ADR-0008): runtime routes from metadata, compiled list and form templates, Tailwind v4
  theme with CSS variables, Playwright smoke tests against the real runtime.
- Traceability: the runtime resolves the model's Git commit SHA at startup, logs it, and stamps it on every
  API response (header and metadata body).
- Decision recorded in design.md: SQLite stores decimals as REAL, bound as double, read via round-trip text;
  the API carries decimals as JSON strings.
- New packages, named here so the tasks may add them (AGENTS.md): NuGet YamlDotNet, NJsonSchema, SqlKata,
  Dapper, Microsoft.Data.Sqlite, xunit, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk,
  Microsoft.AspNetCore.Mvc.Testing; npm Angular 22 (core set and CLI), @angular/cdk, tailwindcss,
  @tailwindcss/postcss, postcss, typescript, @playwright/test. All MIT or Apache-2.0, no paid tiers.

Out of scope: commands and state machines, extensions and contracts, permissions and identity, jobs,
queries declared in YAML and user filters, editing and deleting records, references between entities,
UI YAML overrides, hot reload, themes other than the default, databases other than SQLite (beyond the
golden-SQL compile test), and migrations other than creating a table.

## Design decisions relied on

ADR-0001 (one file per layer per feature), ADR-0002 (structured conditions; only the operator set and null
semantics the list query needs), ADR-0003 (SqlKata and Dapper behind a query-compiler interface), ADR-0006
(generated SQL migrations), ADR-0007 (computed default UI), ADR-0008 (compiled templates, runtime CSS
variables), ADR-0014 (.NET 10 LTS), ADR-0016 (schema version field), ADR-0021 (dialect provider; status
Proposed, this change assumes it is accepted and settles its open money-storage point as REAL). Also follows
ADR-0015's naming rules (PascalCase elements, camelCase fields) and ADR-0018's label shape (`{key, text}`)
without building translations.

## Models touched

- Application model: new `samples/backoffice/features/catalogue/catalogue.app.yaml` with entity Product
  (sku, name, brand, category, price, warrantyMonths). New schema keywords `precision` and `scale` for
  decimal fields.
- Infrastructure model: new `samples/backoffice/infra/datasources.yaml` (dialect and database file).
- UI model: none. The UI is the computed default; `*.ui.yaml` files are rejected as not yet supported.
- Manifest: new `samples/backoffice/app.yaml`.

## Capabilities

### New Capabilities
- `model-loading`: reading the manifest, feature and infrastructure YAML files, schema and cross-file
  validation with file:line:col diagnostics, and the `karu validate` command.
- `metamodel`: the immutable, typed model graph built from a valid model, including naming rules for tables
  and columns.
- `sqlite-dialect`: the SQLite dialect provider: storage of each field type, column types, DDL, insert
  statements, query compilation and the guard that engines stay database-neutral.
- `schema-migrations`: model snapshots, generating SQL scripts from the model diff, applying them with a
  journal, and the startup check that refuses to serve on drift.
- `data-api`: generic JSON endpoints to list and create records of model entities, with server-side field
  rules.
- `ui-metadata`: the computed default UI (pages, navigation, fields, labels, rules) served to the renderer.
- `web-renderer`: the Angular app that builds routes from metadata and renders the list and form templates.
- `model-traceability`: resolving the model commit SHA and stamping it in logs, API responses and the UI.

### Modified Capabilities
None. `openspec/specs/` is empty.

## Impact

- New code: `Karu.slnx`, `src/`, `tests/`, `web/`, `schemas/`, `samples/backoffice/`.
- Changed: `AGENTS.md` (build and test commands), `.gitignore`.
- APIs: `GET /api/metadata`, `GET /api/data/{feature}/{entity}`, `POST /api/data/{feature}/{entity}`;
  header `X-Karu-Model-Commit` on every API response.
- Spikes stay untouched; their code is ported where noted in design.md, not referenced.
