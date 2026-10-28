# Design: Walking skeleton (Phase 1) with the Product entity

## Context

See proposal.md for motivation and scope. The repository holds only docs, OpenSpec config and four Phase 0
spikes. The spikes prove the pieces separately and are throwaway: `spikes/yaml-validator` (positioned YAML
tree, NJsonSchema checks, cross-file rules), `spikes/data-access` (query resolver, SqlKata behind
`IQueryCompiler`, SQLite value converter, Dapper type handlers), `spikes/angular-renderer` (runtime routes,
CDK list, reactive form, decimal strings, Tailwind v4 with `source(none)`), and `spikes/extensions` (out of
scope here). Production code is ported from them file by file where noted below, then tested in its new home.
Nothing in `src/`, `tests/` or `web/` may reference a spike path.

Toolchain on the dev host (WSL Ubuntu 24.04): .NET SDK 10.0.403 in `~/.dotnet` (not on PATH by default),
Node 24.22.1, npm 11.19.1. Playwright's Chromium needs `libnss3`, `libnspr4` and `libasound2t64`; without
sudo the spike's `.pw-libs` workaround applies.

## Goals / Non-Goals

**Goals:**
- One runnable path: YAML → validated model → metamodel → SQL migration → SQLite → data API → Angular pages,
  stamped with the model commit.
- Production boundaries from day one: metamodel free of YAML, engines free of SqlKata and drivers (ADR-0021),
  application model free of UI and infrastructure references.
- Each task group buildable and testable alone.

**Non-Goals:**
- A general migration differ (only "add entity"), YAML queries, user filters, edit and delete, references,
  UI overrides, hot reload (ADR-0010 development mode), translations endpoint, theme switching.
- A CLI command that prints the effective UI (ADR-0007); the computation lives in its own project so the
  command is cheap to add later.
- A schema reader (ADR-0021); drift is detected from the journal and the snapshot, not by reading the database.

## Decisions

### 1. Repository layout and projects

```text
Karu.slnx  Directory.Build.props  global.json  .gitattributes
schemas/                     manifest.schema.json, app.schema.json, datasources.schema.json
src/Karu.Metamodel/          immutable model types, naming, labels                  (no packages)
src/Karu.Model/              YAML tree, schema check, rules, metamodel builder      YamlDotNet, NJsonSchema
src/Karu.Data/               neutral engines: provider interfaces, schema ops,
                             snapshot + diff, migration runner, query resolver,
                             record service and field rules                        Dapper
src/Karu.Data.Sqlite/        SQLite dialect provider                                SqlKata, Microsoft.Data.Sqlite
                                                                                    (both PrivateAssets="compile")
src/Karu.Ui/                 computed default UI metadata                           (no packages)
src/Karu.Runtime/            ASP.NET Core host (Microsoft.NET.Sdk.Web)              (framework only)
src/Karu.Cli/                `karu` console: validate, migrations add, migrate      (no packages)
tests/Karu.<Project>.Tests/  one xunit project per src project                      xunit, runner, Test.Sdk;
                                                                                    Runtime.Tests adds Mvc.Testing
web/                         Angular 22 app `karu-web`                              see proposal
samples/backoffice/          pilot model
```

Project references: Model → Metamodel; Data → Metamodel; Data.Sqlite → Data; Ui → Metamodel;
Runtime → Model, Data, Data.Sqlite, Ui; Cli → Model, Data, Data.Sqlite. Nothing references Runtime.
`Directory.Build.props`: net10.0, nullable, implicit usings, `TreatWarningsAsErrors=true`.
`global.json` pins SDK 10.0.403 with `rollForward: latestFeature`. Packages use the versions verified in the
spikes (YamlDotNet 18.1.0, NJsonSchema 11.6.1, SqlKata 4.0.1, Dapper 2.1.89, Microsoft.Data.Sqlite 10.0.14,
xunit 2.9.3, xunit.runner.visualstudio 3.1.5, Microsoft.NET.Test.Sdk 18.11.0) plus
Microsoft.AspNetCore.Mvc.Testing 10.0.x (MIT). No coverlet, no FluentAssertions, no System.CommandLine: the
CLI parses its three commands by hand.

Alternative considered: one `Karu.Core` project. Rejected because ADR-0021's confirmation checks boundaries by
project references, which needs the engine/provider split.

### 2. Pilot model

```yaml
# samples/backoffice/app.yaml
schemaVersion: 1
name: backoffice
label: Back office
features: [catalogue]

# samples/backoffice/features/catalogue/catalogue.app.yaml
entities:
  Product:
    fields:
      sku:            { type: string, required: true, unique: true, max: 32 }
      name:           { type: string, required: true, max: 200 }
      brand:          { type: string, required: true, max: 100 }
      category:       { type: enum, required: true,
                        values: [Phones, Laptops, Tablets, Televisions, Audio, Accessories] }
      price:          { type: decimal, required: true, min: 0, precision: 12, scale: 2 }
      warrantyMonths: { type: int, required: true, min: 0, max: 120 }

# samples/backoffice/infra/datasources.yaml
default: { dialect: sqlite, file: data/backoffice.db }
```

`samples/backoffice/data/` is git-ignored. Category is an enum so the form exercises a select; brand is free
text because brands change too often for a fixed list. The manifest drops the spike's `roles` and `navigation`
keys (permissions and explicit navigation are out of scope); the schema rejects them for now.

### 3. Model loading (port of the yaml-validator spike)

- `YamlTree.cs` → `Karu.Model/Yaml/`: positioned nodes, duplicate keys, no anchors/aliases/merge keys, YAML 1.2
  core scalars, tab detection. Port as is, with its position tests.
- `SchemaCheck.cs` → `Karu.Model/Schema/`: NJsonSchema validation mapped by token identity, BA messages. The
  condition `oneOf` post-processing is dropped (no conditions in this change).
- `ModelValidator.cs` + a subset of `ModelRules.cs`: manifest and version first, feature discovery, layout
  warnings, name and uniqueness rules, decimal-only keywords, enum needs values, reserved `id` and `karu_`
  names, `*.ui.yaml` rejection, datasource checks, dialect limits. Reference resolution, contract and layer
  rules are not ported yet (nothing references anything); the symbol table shape is kept so they slot in.
- Diagnostic codes keep the spike's ranges (1xx YAML, 2xx schema, 3xx values, 5xx duplicates, 6xx layout and
  version) and add 7xx for infrastructure and dialect limits. Each code is listed in
  `src/Karu.Model/Diagnostics/Codes.cs` with a one-line meaning.
- Schemas live in `schemas/` (editor and validator share them) and are embedded into `Karu.Model` as
  resources. `SchemaKeywordTests` guards forbidden keywords. `precision`/`scale` on non-decimal fields cannot
  be expressed without `if/then`, so a rule (not the schema) reports it.
- Dialect limits come from the provider (`MaxDecimalPrecision` = 15 for SQLite). To keep `Karu.Model` free of
  provider references, the loader takes a `DialectLimits` record from the caller; the CLI and runtime pass
  the SQLite provider's limits.

### 4. Metamodel

`Karu.Metamodel` holds `AppModel { Name, Label, Features, DataSource }`, `FeatureDef`, `EntityDef`,
`FieldDef { Name, Type, Column, Required, Unique, Min, Max, EnumValues, Precision, Scale, Label, ReadOnly }`,
`FieldType { Id, String, Int, Decimal, Bool, Date, DateTime, Enum }` and `Label { Key, Text }`, all immutable
records and read-only collections. Naming helpers (snake_case, kebab-case, PascalCase qualifier, word-split
label text, English plural for page titles: `y`→`ies`, `s/x/ch/sh`→`es`, else `s`) live here so the builder,
the UI and the migration generator agree. `Min`/`Max` are `decimal?` to cover lengths and numbers.

Ported from `spikes/data-access/Metamodel.cs`: the safe-identifier regex check in the `EntityDef` constructor
(defence in depth). Not ported: the hard-coded `PilotModel`.

### 5. Dialect provider (ADR-0021)

`Karu.Data` declares the neutral contracts; `Karu.Data.Sqlite` implements them:

| Part | Contract (Karu.Data) | SQLite implementation |
| --- | --- | --- |
| Connection factory | `IConnectionFactory.Open()` → open `DbConnection` | `Microsoft.Data.Sqlite`, `Foreign Keys=True`, `Pooling=False`, file path from datasource or override |
| Query compiler | `IQueryCompiler.Compile(ResolvedQuery)` → `CompiledQuery` (port) | `SqlKataQueryCompiler` (port), SqlKata `SqliteCompiler` |
| Value converter | `IValueConverter.ToDb(FieldDef, object)` / `FromDb(FieldDef, object?)` | port of `SqliteValueConverter`, REAL decimals |
| Type mapper | `ITypeMapper.ColumnType(FieldDef)` | table in §6 |
| DDL generator | `IDdlGenerator.Render(SchemaOperation)` → SQL text | `CreateTable`, `CreateUniqueIndex`; rebuilds come later |
| Write builder | `IWriteBuilder.Insert(EntityDef, values)` → `CompiledSql` with `RETURNING "id"` | SQLite ≥ 3.35 (bundled e_sqlite3) |
| Error mapper | `IDbErrorMapper.TryMapUnique(DbException, EntityDef)` → field or null | error 19 / extended 2067, parse `table.column` |
| Journal SQL | `IJournalSql` (create, select, insert for `karu_migrations`) | plain SQL |

`IDialectProvider` bundles the parts plus `Name` (`sqlite`), `Limits` and `RegisterTypeHandlers()`
(idempotent, called once at process start; Dapper handlers are process-wide). The runtime and CLI pick the
provider by the datasource dialect through a small static registry with one entry.

Neutral inputs: `ResolvedQuery` (ported from the spike's `QueryResolver`/`Definitions`, reduced to columns,
sort, limit, offset; the condition tree types are ported but only `id`-free list queries are built now),
`SchemaOperation` (`CreateTable(EntityDef)`, `CreateUniqueIndex(table, column)`), and field values typed by the
metamodel.

Boundary enforcement: `PrivateAssets="compile"` on SqlKata and Microsoft.Data.Sqlite in `Karu.Data.Sqlite`,
plus `ProjectBoundaryTests` (in `Karu.Data.Sqlite.Tests`) that parses every `src/*/*.csproj` and fails if a
project other than `Karu.Data.Sqlite` has a `PackageReference` to `SqlKata`, `Microsoft.Data.Sqlite*` or
`SQLitePCLRaw*`. The golden-SQL test (`GoldenSqlTests`) compiles the Product list query (default and
paged-sorted) with SqlKata's `SqliteCompiler`, `PostgresCompiler` and `SqlServerCompiler` and compares with
`tests/Karu.Data.Sqlite.Tests/golden/*.sql`; `KARU_UPDATE_GOLDEN=1` rewrites them. DDL golden files for SQLite
live next to them.

Alternative considered: the spike's 77-line own compiler. Kept out: ADR-0003 chose SqlKata and the golden test
needs SqlKata's other compilers.

### 6. SQLite storage and the decimal decision

User decision for this change: decimals are stored as REAL (settles ADR-0021's open money point).

| Field type | Column | Bound as | Read as |
| --- | --- | --- | --- |
| id | `INTEGER PRIMARY KEY` | long | long |
| int | `INTEGER` | long | int (range-checked) |
| decimal | `REAL` | double, after rejecting values beyond precision/scale | `double.ToString("R")` → decimal, rounded to scale (accepts long or double) |
| bool | `INTEGER` | 0/1 | bool |
| string, enum | `TEXT` | string | string |
| date | `TEXT` | `yyyy-MM-dd` | DateOnly |
| datetime | `TEXT` | UTC `yyyy-MM-dd HH:mm:ss.fff` | DateTime (Kind=Utc) |

Required → `NOT NULL`; unique → `CREATE UNIQUE INDEX "ux_<table>_<column>"`. No CHECK constraints: rules are
enforced by the record service, and CHECKs would make later table rebuilds noisier. Precision above 15 is a
load error on SQLite (spec model-loading), which keeps REAL storage exact for stored values. Arithmetic in
SQL (`SUM`) stays inexact; nothing in this change aggregates. ADR-0021's open point gets a note recording the
decision.

Alternatives considered: scaled INTEGER (exact SQL arithmetic, but every hand-written `.sql` must know the
scale) and TEXT (exact, but no numeric comparison). Rejected by the user in favour of simplicity.

### 7. Migrations (ADR-0006)

- Snapshot: `migrations/model-snapshot.json` in the model folder, `{ "formatVersion": 1, "tables": [ { "entity":
  "Catalogue.Product", "table", "columns": [ { "name", "fieldType", "required", "unique", "precision", "scale" } ] } ] }`,
  tables and columns in declaration order, written with 2-space indent and LF. It records field types, not
  SQL types, so it stays dialect-neutral.
- Diff: `SnapshotDiff.Compare(old, new)` → `SchemaOperation` list or a list of unsupported changes. Only new
  tables are supported now; anything else is refused (spec schema-migrations).
- Script: `migrations/<dialect>/<NNNN>_<name>.sql`, header `-- Generated by karu migrations add from model
  diff: create Catalogue.Product`, then the DDL statements, each ending with `;`. NNNN is max existing + 1.
- Runner: own code on Dapper (no DbUp: it would be a new package and needs only ~100 lines here). Each script
  runs in one transaction with its journal insert. SQLite DDL is transactional, so a failing script leaves
  nothing. The file is not split into statements: Microsoft.Data.Sqlite executes multi-statement text in one
  command.
- Checksum: SHA-256 of the file with CRLF normalised to LF; `.gitattributes` sets `*.sql text eol=lf`.
- Startup check (`MigrationStatus.Check`): pending scripts, changed checksums, and snapshot ≠ metamodel
  snapshot. The runtime logs each problem and exits with code 3. The CLI `migrate` creates the database file;
  the runtime never creates it (a missing file is reported as "run karu migrate").

### 8. Record service and field rules

`Karu.Data.Records.RecordService` (neutral, Dapper over `IConnectionFactory`):
- `List(entity, ListRequest)` → resolve (allow-list of sort fields from the metamodel, size cap 100, `id`
  tie-break) → compile → run data and count → convert rows by field type.
- `Create(entity, JsonElement)` → `FieldRules.Validate` collects all errors (unknown field, `id`, type, required,
  min/max as length or value, enum, decimal precision/scale with no rounding) → insert via write builder in a
  transaction → map unique violations to field errors → return the stored record read back by id.
Field rules are declarations in YAML executed by C#; no logic enters YAML. Messages use the field label text
(`Sku is required.`), with stable codes (`required`, `type`, `minLength`, `maxLength`, `min`, `max`, `enum`,
`scale`, `precision`, `unknownField`, `readOnly`, `unique`).

### 9. Runtime host

Minimal APIs in `Karu.Runtime`. Startup order: parse options (`--model`/`KARU_MODEL`, `--database`/
`KARU_DATABASE`, `--web-root`/`KARU_WEB_ROOT`, `--urls`) → resolve commit → load and validate (exit 2 on
errors, diagnostics on stderr) → build metamodel → select provider, register type handlers → migration status
check (exit 3) → compute UI metadata once → map endpoints → serve. Endpoints: `GET /api/metadata`,
`GET|POST /api/data/{feature}/{entity}`; any other `/api/*` is a 404 in the error shape. A middleware sets
`X-Karu-Model-Commit` on every `/api/` response (via `OnStarting`, so errors are covered) and opens a logging
scope with `ModelCommit`. When a web root is given, static files are served from it with SPA fallback to
`index.html` for non-API paths. Startup is a testable `RuntimeHost.Build(options)` so `WebApplicationFactory`
tests use temp model copies and temp database files.

### 10. Model commit

`ModelCommitResolver` runs the `git` CLI through `Process` with a 5-second timeout: `rev-parse
--show-toplevel` and `rev-parse HEAD` in the model folder, then `status --porcelain -- .` for dirtiness.
`KARU_MODEL_COMMIT` short-circuits. Any failure yields `unknown` and a warning log. Tests use a temp folder
with `git init` and a commit. Alternative: LibGit2Sharp, rejected as a new native package for three commands.

### 11. Default UI (ADR-0007)

`Karu.Ui.DefaultUi.Compute(AppModel)` → `UiMetadata` record tree, serialised by the runtime with
System.Text.Json (camelCase). Page and field shapes follow the spike's `metadata.ts` minus unused parts
(`cssClass`, `ops`, `userFilters`, `visibleWhen`, actions with commands, lookups). Decimal `min`/`max` are
strings. Labels: entity and field labels from the metamodel; page labels key `<feature>.pages.<Page>`, text
`Products` / `New product`; feature group label from the feature qualifier. A pure function with no I/O, so a
future `karu ui show` command reuses it.

### 12. Angular renderer

`web/` is created with the spike's command (`ng new karu-web --style tailwind --minimal --routing --ssr=false
--zoneless --skip-git`) plus `@angular/cdk` and `@playwright/test`. Ported and trimmed from the spike:
`app.config.ts` (initializer loads metadata, injects before `await`, `Router.resetConfig`), `registry.ts`
(`list`, `form`, unknown), `list-template.ts` (CDK table + phone cards, `httpResource` for server sort/paging,
no filters, no row actions), `form-template.ts` (create only; Reactive Forms; no sections, child grids or
lookups), `decimal.ts`, `format.ts`, `metadata.ts` (types matching §11). Not ported: `conditions.ts`, `lookup.ts`,
theme switching, i18n service (labels show `text`; keys are kept for later), role switching, the stub server.
`styles.css` keeps `@import 'tailwindcss' source(none); @source "./app";` and `@theme static` with semantic
tokens (surface, ink, muted, line, link, danger, primary scale, on-primary, radius). Dev uses
`proxy.conf.json` to the runtime on `http://localhost:5180`.

Playwright: projects `desktop` (1280×800) and `phone` (390×844); `webServer` runs `web/e2e/serve.sh`, which
builds nothing itself; it copies `samples/backoffice` into a temp dir, runs `karu migrate` there, and starts
the runtime with `--web-root web/dist/karu-web/browser --urls http://localhost:5180`. `playwright.config.ts`
prepends `web/.pw-libs/root/usr/lib/x86_64-linux-gnu` to `LD_LIBRARY_PATH` when present (git-ignored), as in
the spike. Until group 14, the group 13 tests mock `/api/*` with `page.route` and serve the app with
`ng serve`.

### 13. Build and test commands (AGENTS.md)

```text
Backend build:     export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx
Backend tests:     export PATH=$HOME/.dotnet:$PATH && dotnet test Karu.slnx
Frontend tests:    cd web && npm ci && npm run build && npx playwright test
Model validation:  export PATH=$HOME/.dotnet:$PATH && dotnet run --project src/Karu.Cli -- validate samples/backoffice
```

Group 1 writes these; the model-validation command prints usage until group 9 lands, and the frontend tests
run against mocks until group 14 switches `webServer` to the real runtime. The frontend test command needs a
built backend (`dotnet build`) first once group 14 lands; `serve.sh` runs `dotnet build` itself if needed.

### 14. Layer rules

The application model file holds entities only; `datasources.yaml` (infrastructure) names the dialect and
file; no file references the UI. In code, `Karu.Metamodel` keeps `DataSource` beside, not inside, feature and
entity definitions, and `Karu.Ui` reads the metamodel without the metamodel knowing it exists.

## Risks / Trade-offs

- REAL decimals give inexact SQL arithmetic → no SQL aggregation of money in this change; the precision ≤ 15
  load rule keeps stored values exact; revisit before the first money `SUM` (orders feature).
- ADR-0021 is still Proposed → the change implements it as written; if it changes on review, only
  `Karu.Data` contracts and `Karu.Data.Sqlite` move.
- SqlKata has no release since February 2025 → it stays behind `IQueryCompiler`, and the golden-SQL test
  catches behaviour changes on any upgrade.
- Snapshot-based drift check misses manual changes to the database → acceptable until the schema reader
  (ADR-0021) exists.
- Git CLI missing or slow on `/mnt/d` → 5-second timeout, falls back to `unknown` with a warning; the runtime
  still starts.
- Playwright system libraries on WSL → the `.pw-libs` workaround; CI must use an image with them installed.
- Builds on `/mnt/d` are slow under WSL → known; moving the repository to `~/src` is a separate step.
- Group count (14) → each group is sized for one subagent session; dependencies are explicit in tasks.md.

## Migration Plan

Greenfield: no data or deployed system to migrate. Rollback is reverting the change's commits. The pilot
database under `samples/backoffice/data/` is disposable and git-ignored.

## Open Questions

- Whether the spikes stay in the repository after this change lands (they are not referenced either way).
- Wording of ADR amendments proposed in the spike findings (ADR-0001, 0002, 0003, 0007, 0008, 0015, 0016);
  this change follows those findings but does not edit those ADRs.
