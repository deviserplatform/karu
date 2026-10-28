# Tasks

Conventions for every group: run commands from the repository root; `export PATH=$HOME/.dotnet:$PATH` once
per shell. Read proposal.md, design.md and the specs named in the group before editing. Port spike code by
copying it into the new project and adapting it; never reference `spikes/`. Packages may be added only where a
group lists them (they are named in proposal.md).

Dependency overview: 1 → {2, 13}; 2 → {3, 5, 10}; 3 → 4; 5 → 6 → 7; {6} → 8; {4, 8} → 9; {7} → 11;
{9, 10, 11} → 12; {12, 13} → 14.

## 1. Solution, toolchain and AGENTS.md commands

Depends on: nothing.
Files: `Karu.slnx`, `Directory.Build.props`, `global.json`, `.gitattributes`, `.gitignore`,
`src/Karu.{Metamodel,Model,Data,Data.Sqlite,Ui,Runtime,Cli}/*.csproj`,
`tests/Karu.{Metamodel,Model,Data,Data.Sqlite,Ui,Runtime,Cli}.Tests/*.csproj`, `web/` (Angular scaffold,
`playwright.config.ts`, `e2e/scaffold.spec.ts`), `AGENTS.md`.
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test Karu.slnx && (cd web && npm ci && npm run build && npx playwright test)`

- [x] 1.1 Create `global.json` (SDK 10.0.403, rollForward latestFeature), `Directory.Build.props` (net10.0, nullable, implicit usings, LangVersion latest, TreatWarningsAsErrors true) and `.gitattributes` (`*.sql text eol=lf`, `*.yaml text eol=lf`); verify `dotnet --version` in the repo prints 10.0.403
- [x] 1.2 Create the seven src projects and seven xunit test projects with the references from design §1 and packages: YamlDotNet 18.1.0 and NJsonSchema 11.6.1 (Model), Dapper 2.1.89 (Data), SqlKata 4.0.1 and Microsoft.Data.Sqlite 10.0.14 with `PrivateAssets="compile"` (Data.Sqlite), Web SDK for Runtime, Exe for Cli (assembly name `karu`); test projects get xunit 2.9.3, xunit.runner.visualstudio 3.1.5, Microsoft.NET.Test.Sdk 18.11.0, and Runtime.Tests also Microsoft.AspNetCore.Mvc.Testing 10.0.x; add all to `Karu.slnx`; verify `dotnet build Karu.slnx` has 0 warnings and `dotnet test Karu.slnx` exits 0
- [x] 1.3 Make `Karu.Runtime` start an empty host and `Karu.Cli` print usage and exit 2; verify `dotnet run --project src/Karu.Cli` prints usage with exit code 2
- [x] 1.4 Scaffold `web/` with `npx -y @angular/cli@22.2.4 new karu-web --directory web --style tailwind --minimal --skip-git --routing --ssr=false --zoneless --ai-config none --package-manager npm --interactive=false`, add `@angular/cdk@22.2.4` and dev `@playwright/test@1.64.1`; set `styles.css` to `@import 'tailwindcss' source(none); @source "./app";`; verify `npm run build` succeeds
- [x] 1.5 Add `playwright.config.ts` (projects desktop 1280×800 and phone 390×844, `webServer` = `ng serve` on port 4310 for now, `.pw-libs` `LD_LIBRARY_PATH` hook from the spike) and `e2e/scaffold.spec.ts` checking the page title; install Chromium; verify `npx playwright test` passes in both projects
- [x] 1.6 Extend `.gitignore` (`bin/`, `obj/`, `web/node_modules/`, `web/dist/`, `web/.angular/`, `web/.pw-libs/`, `web/test-results/`, `web/playwright-report/`, `samples/*/data/`)
- [x] 1.7 Replace the four `<command>` placeholders in AGENTS.md with the commands in design §13 and add one line on the PATH export and the `.pw-libs` workaround; verify each command runs from the repo root (model validation prints usage until group 9)

## 2. Metamodel types and naming

Depends on: after group 1.
Specs: metamodel.
Files: `src/Karu.Metamodel/*.cs` (AppModel, FeatureDef, EntityDef, FieldDef, FieldType, Label, DataSourceDef, Naming), `tests/Karu.Metamodel.Tests/*.cs`.
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests`

- [x] 2.1 Implement the immutable records from design §4, including the platform `id` field placed first and the safe-identifier check ported from `spikes/data-access/src/Karu.DataAccess/Metamodel.cs`; verify tests that an unsafe table or column name throws and that `id` is first and read-only
- [x] 2.2 Implement `Naming`: snake_case columns, `<feature>_<entity>` tables, kebab-case routes, PascalCase feature qualifier, label text word-splitting, English plural, and rejection of the `karu_` prefix; verify unit tests for `warrantyMonths` → `warranty_months`, `Product` → `catalogue_product`, label `Warranty months`, plurals `Product`→`Products`, `Category`→`Categories`, `Box`→`Boxes`
- [x] 2.3 Implement labels for entities, fields and enum values with the keys from the metamodel spec; verify a test asserting key `catalogue.Product.warrantyMonths` and enum key `catalogue.Product.category.Televisions`

## 3. YAML loading, schemas and diagnostics

Depends on: after group 2.
Specs: model-loading (layout, UI files, schema version, YAML syntax, schema validation, diagnostic format, editor schemas).
Files: `schemas/manifest.schema.json`, `schemas/app.schema.json`, `schemas/datasources.schema.json`, `src/Karu.Model/Yaml/*.cs`, `src/Karu.Model/Schema/*.cs`, `src/Karu.Model/Diagnostics/*.cs`, `src/Karu.Model/ModelLoader.cs`, `src/Karu.Model/Karu.Model.csproj` (embedded schemas), `tests/Karu.Model.Tests/**` (fixtures under `fixtures/`).
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`

- [x] 3.1 Port `YamlTree.cs` from `spikes/yaml-validator/src/Karu.Validator/` with its position, duplicate-key, anchor and tab handling; verify ported position tests and new tests for duplicate key and anchor rejection pass
- [x] 3.2 Write the three schemas for this change (manifest: schemaVersion, name, label, features; app: entities → fields with type, required, unique, min, max, values, precision, scale; datasources: `default` with dialect and file) and embed them; port `SchemaKeywordTests`; verify the guard fails when `const` is inserted into a schema and passes otherwise
- [x] 3.3 Port `SchemaCheck.cs` without the condition `oneOf` post-processing, and `Diagnostic`/code list (`Diagnostics/Codes.cs`) with the format from the spec; verify fixtures for unknown key, unknown type, wrong value type and missing required each yield exactly one diagnostic at the expected `file:line:col`
- [x] 3.4 Implement `ModelLoader` file discovery: schemaVersion first (missing, quoted, unsupported each one error), listed feature missing (error), unlisted folder and stray file (warnings), `*.ui.yaml` rejected, `infra/datasources.yaml` required; verify one fixture per scenario in the model-loading spec

## 4. Model rules, metamodel build and the pilot model

Depends on: after group 3.
Specs: model-loading (field declarations, names, datasource, dialect limits), metamodel (built only from a valid model, entities and fields, storage names).
Files: `src/Karu.Model/Rules/*.cs`, `src/Karu.Model/DialectLimits.cs`, `src/Karu.Model/MetamodelBuilder.cs`, `samples/backoffice/app.yaml`, `samples/backoffice/features/catalogue/catalogue.app.yaml`, `samples/backoffice/infra/datasources.yaml`, `tests/Karu.Model.Tests/**`.
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`

- [x] 4.1 Implement rules: precision/scale on non-decimal, enum without values, scale > precision, field named `id`, name casing, duplicate entity names, reserved `karu_` table names, dialect not sqlite, precision above `DialectLimits.MaxDecimalPrecision`; verify one fixture per rule with exact location and no other codes
- [x] 4.2 Implement `MetamodelBuilder` (defaults: required/unique false, precision 15, scale 2) returning a metamodel only when there are no errors; verify a test that a model with one error yields diagnostics and no metamodel
- [x] 4.3 Add the pilot model files from design §2; verify a test loads `samples/backoffice` with no diagnostics and asserts `Catalogue.Product` fields in order, `price` precision 12 scale 2, table `catalogue_product`

## 5. Data engine contracts and list query resolver

Depends on: after group 2.
Specs: sqlite-dialect (query compilation, identifiers and values), data-api (list parameters).
Files: `src/Karu.Data/Dialect/*.cs` (IDialectProvider and its parts from design §5, DialectLimits mirror if needed, CompiledSql, CompiledQuery), `src/Karu.Data/Query/*.cs` (ResolvedQuery, conditions, ListRequest, QueryResolver), `src/Karu.Data/Schema/SchemaOperation.cs`, `tests/Karu.Data.Tests/**`.
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Tests`

- [x] 5.1 Declare the provider contracts from design §5 with platform types only; verify the project builds with only Dapper and Karu.Metamodel referenced
- [x] 5.2 Port `ResolvedQuery`, the condition tree and `QueryResolver` from `spikes/data-access/src/Karu.DataAccess/` reduced to the list case: all non-id columns plus id, sort allow-list, `id` tie-break, size default 20 and cap 100, page ≥ 1; verify unit tests for default list, sorted page, unknown sort field, `dir=up` and `size=500` rejected with the parameter named
- [x] 5.3 Define `SchemaOperation` (`CreateTable`, `CreateUniqueIndex`) built from an `EntityDef`; verify a test that Product yields one create-table and one unique index for `sku`

## 6. SQLite provider: connection, values, types, DDL

Depends on: after group 5.
Specs: sqlite-dialect (storage form, decimals read back, column types, connections, engines stay neutral).
Files: `src/Karu.Data.Sqlite/{SqliteProvider,SqliteConnectionFactory,SqliteValueConverter,SqliteTypeMapper,SqliteDdlGenerator,SqliteJournalSql,TypeHandlers}.cs`, `tests/Karu.Data.Sqlite.Tests/**` (golden DDL under `golden/`), `docs/adr/0021-database-dialect-provider.md` (note only).
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests`

- [x] 6.1 Implement the connection factory (new connection per call, foreign keys on, pooling off) and `RegisterTypeHandlers()` (Guid and UTC DateTime handlers ported from `spikes/data-access/src/Karu.DataAccess/Audit.cs`, idempotent); verify a test that after a unit of work the file opens for writing from a second connection immediately
- [x] 6.2 Port `SqliteValueConverter` with REAL decimals, `"R"` round-trip reads, rejection (not rounding) of values beyond precision or scale, fixed-width UTC datetime; verify tests for 1234567890123.45 round-trip, integer 150 read as 150.00, price sort 9.99 < 50.00 < 129.00, and the datetime scenario from the spec
- [x] 6.3 Implement the type mapper and DDL generator for `CreateTable` and `CreateUniqueIndex` with quoted identifiers; verify `golden/create_product.sqlite.sql` matches byte for byte and the DDL executes on a temp database
- [x] 6.4 Implement journal SQL for `karu_migrations` (name TEXT PRIMARY KEY, checksum TEXT NOT NULL, applied_at TEXT NOT NULL); verify create, insert and select run on a temp database
- [x] 6.5 Add `ProjectBoundaryTests` parsing `src/*/*.csproj` as in design §5; verify it passes, and fails when a SqlKata reference is temporarily added to `Karu.Data`
- [x] 6.6 Add a line under "Open points" in ADR-0021 recording that SQLite decimals are stored as REAL (decided in change add-walking-skeleton); verify the ADR still renders and only that line changed

## 7. SQLite provider: query compiler, write builder, error mapping, golden SQL

Depends on: after group 6.
Specs: sqlite-dialect (identifiers quoted and values parameterised, insert returns id, unique violations, query compilation, golden SQL).
Files: `src/Karu.Data.Sqlite/{SqlKataQueryCompiler,SqliteWriteBuilder,SqliteErrorMapper}.cs`, `tests/Karu.Data.Sqlite.Tests/**` (golden SQL under `golden/`).
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests`

- [ ] 7.1 Port `SqlKataQueryCompiler` (internal, `caseSensitive: true`, data and count statements, LIMIT/OFFSET as parameters); verify the paged-sorted scenario from the spec and a test that no value literal appears in compiled SQL
- [ ] 7.2 Implement the write builder (`INSERT ... RETURNING "id"`) and run it in a transaction; verify two inserts get increasing ids and the injection-name scenario stores the exact text with the table intact
- [ ] 7.3 Implement the unique-violation mapper; verify a duplicate SKU insert maps to field `sku`
- [ ] 7.4 Add `GoldenSqlTests` compiling the default and paged-sorted Product list with SqlKata's SQLite, PostgreSQL and SQL Server compilers against `golden/*.sql`, with `KARU_UPDATE_GOLDEN=1` to rewrite; verify it passes and fails with a readable diff after a deliberate change to one golden file

## 8. Migrations engine

Depends on: after group 6.
Specs: schema-migrations (snapshot, generate, unsupported changes, plain SQL, apply with journal, startup check logic).
Files: `src/Karu.Data/Migrations/{ModelSnapshot,SnapshotDiff,ScriptWriter,MigrationRunner,MigrationStatus,Checksum}.cs`, `tests/Karu.Data.Tests/Migrations/**`, `tests/Karu.Data.Sqlite.Tests/Migrations/**`.
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests`

- [ ] 8.1 Implement `ModelSnapshot` (format from design §7, stable order, LF, 2-space indent); verify computing it twice gives identical bytes
- [ ] 8.2 Implement `SnapshotDiff` (new tables supported; removed entities and added, removed or changed fields reported as unsupported with qualified names); verify unit tests for empty → Product, no change, and field added
- [ ] 8.3 Implement `ScriptWriter` (next number, default name `create_<entity snake>`, header comment, provider DDL); verify against a golden `0001_create_product.sql`
- [ ] 8.4 Implement `MigrationRunner` (numeric order, one transaction per script with its journal row, LF-normalised SHA-256, stop on failure); verify with temp databases: fresh migrate, second run applies nothing, hand-appended INSERT applied, syntax error rolled back and not journalled
- [ ] 8.5 Implement `MigrationStatus.Check` (pending scripts, changed checksums, snapshot mismatch, missing database file); verify one test per startup scenario in the spec

## 9. CLI and the pilot migration

Depends on: after groups 4 and 8.
Specs: model-loading (diagnostic format and validate command), schema-migrations (generate, apply).
Files: `src/Karu.Cli/**`, `tests/Karu.Cli.Tests/**`, `samples/backoffice/migrations/model-snapshot.json`, `samples/backoffice/migrations/sqlite/0001_create_product.sql`.
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Cli.Tests && dotnet run --project src/Karu.Cli -- validate samples/backoffice`

- [ ] 9.1 Implement `karu validate <folder>` with the output and exit codes from the spec, passing the SQLite provider's limits; verify CLI tests (in-process `Program` entry, temp model copies) for valid (0), invalid (1, summary line) and missing argument (2)
- [ ] 9.2 Implement `karu migrations add <folder> [name]` and `karu migrate <folder> [--database <file>]`, validating the model first; verify CLI tests for first migration, `no schema changes`, unsupported change (exit 1, no files), migrate fresh and migrate twice
- [ ] 9.3 Run `karu migrations add samples/backoffice` and commit the generated snapshot and `0001_create_product.sql` unedited; verify `karu migrate samples/backoffice` then a second `karu migrations add` prints `no schema changes`
- [ ] 9.4 Make usage text list the three commands with one-line descriptions; verify `karu` with no arguments prints it and exits 2

## 10. Default UI metadata

Depends on: after group 2.
Specs: ui-metadata (pages, list content, form content, navigation, envelope shape apart from `modelCommit`).
Files: `src/Karu.Ui/**`, `tests/Karu.Ui.Tests/**`.
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests`

- [x] 10.1 Define the `UiMetadata` record tree from design §11 (decimal bounds as strings, labels `{key, text}`, `isDefault`); verify serialising a sample with System.Text.Json camelCase matches a golden JSON file
- [x] 10.2 Implement `DefaultUi.Compute(AppModel)`: list and create pages per entity, routes, columns, form fields with mapped rules, enum labels, navigation and start route; verify tests for each ui-metadata scenario using a hand-built Product metamodel, plus one with an extra `ean` field appearing last

## 11. Record service and field rules

Depends on: after group 7.
Specs: data-api (list, value formats, create, field rules, error shape apart from HTTP).
Files: `src/Karu.Data/Records/{RecordService,FieldRules,FieldError,ListResult,RecordJson}.cs`, `tests/Karu.Data.Tests/Records/**`, `tests/Karu.Data.Sqlite.Tests/Records/**`.
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests`

- [ ] 11.1 Implement `FieldRules.Validate` collecting all errors with the codes and label-based messages from design §8 (decimals as string or number, no rounding, unknown field, client `id`); verify unit tests for each data-api rule scenario
- [ ] 11.2 Implement `RecordService.List` (resolver → compiler → Dapper → conversion) and the JSON value formats (decimal string with scale digits, ISO dates); verify integration tests on a migrated temp database: 25 products default page, sorted second page, price `"1299.00"`
- [ ] 11.3 Implement `RecordService.Create` (validate, insert in a transaction, map unique violation, read back); verify integration tests for a valid create, duplicate SKU (error on `sku`, nothing inserted) and invalid input (nothing inserted)

## 12. Runtime host, data and metadata endpoints, commit stamp

Depends on: after groups 9, 10 and 11.
Specs: data-api (addressing, HTTP codes, malformed JSON), ui-metadata (envelope), model-traceability (resolve, logs, header), schema-migrations (startup refuses to serve), metamodel (built only from a valid model).
Files: `src/Karu.Runtime/**` (Program, RuntimeHost, RuntimeOptions, endpoints, ModelCommitMiddleware, ModelCommitResolver, SPA fallback), `tests/Karu.Runtime.Tests/**`.
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Runtime.Tests`

- [ ] 12.1 Implement `ModelCommitResolver` (env override, git HEAD, `-dirty`, `unknown`, 5-second timeout); verify tests with a temp `git init` repo for clean, dirty, env override and non-repo cases
- [ ] 12.2 Implement `RuntimeHost.Build(options)` with the startup order from design §9, exit code 2 on model errors and 3 on migration status problems, startup log line with model name, commit and dialect; verify tests for invalid model, unapplied script, model changed without migration and edited applied script
- [ ] 12.3 Map `GET /api/metadata` and `GET|POST /api/data/{feature}/{entity}` over the record service and default UI, with the error body shape, 404 for unknown entities and `/api/*`, 400 for bad list parameters and malformed JSON; verify `WebApplicationFactory` tests for every data-api and ui-metadata scenario
- [ ] 12.4 Add the commit middleware (header on every `/api/` response including errors, logging scope `ModelCommit`) and `modelCommit` in metadata; verify tests that 200, 404 and 422 responses carry the header and that metadata's `modelCommit` equals it
- [ ] 12.5 Serve static files from `--web-root` with SPA fallback for non-API paths; verify a test with a temp web root that `/catalogue/product` returns its `index.html` and `/api/nope` returns the 404 error body
- [ ] 12.6 Run the runtime against `samples/backoffice` after `karu migrate`; verify by hand with `curl` that `/api/metadata` and a POST then GET of a product work, and note the commands in `src/Karu.Runtime/README.md`

## 13. Angular renderer with list and form templates

Depends on: after group 1 (works against mocked API responses shaped as design §11 and the data-api spec).
Specs: web-renderer (routes, list, form, browser rules, server errors, layout and theme), model-traceability (UI footer).
Files: `web/src/app/**` (app.config.ts, app.ts, core/metadata.ts, core/decimal.ts, core/format.ts, templates/registry.ts, templates/list-template.ts, templates/form-template.ts, templates/unknown-template.ts), `web/src/styles.css`, `web/proxy.conf.json`, `web/angular.json`, `web/e2e/**` (fixtures with mocked `/api/*`).
Test command: `cd web && npm run build && npx playwright test`

- [x] 13.1 Port the metadata types and loader from `spikes/angular-renderer/src/app/core/metadata.ts` and `app.config.ts` (inject before `await`, `Router.resetConfig`, start route, load-failure message); verify Playwright tests for the start page and the metadata-500 scenario with mocked responses
- [x] 13.2 Port and trim the list template (CDK table from `md`, cards below, server sort and paging via `httpResource`, total, empty state, create action) and `decimal.ts`/`format.ts`; verify tests for sort by Name twice, large price `1,234,567,890,123.45`, empty list and phone cards without horizontal scroll
- [x] 13.3 Port and trim the form template for create (controls by type, required marks, browser rules incl. decimal scale, POST, return to list on 201, 422 mapping and clearing); verify tests for a valid create, `Sku is required.` with no request sent, and the duplicate-SKU server error
- [x] 13.4 Add the shell with navigation from metadata and the footer stamp (12 characters plus `-dirty`, full value as tooltip), the default theme's semantic tokens in `styles.css`, and `proxy.conf.json` to `http://localhost:5180`; verify the footer scenario test and that `npm run build` reports no Tailwind warnings

## 14. End-to-end against the real runtime

Depends on: after groups 12 and 13.
Specs: web-renderer (smoke tests per template), model-traceability, all others through the running stack.
Files: `web/e2e/serve.sh`, `web/playwright.config.ts`, `web/e2e/*.spec.ts`, `AGENTS.md` (only if a command changed), `README.md` (quickstart).
Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test Karu.slnx && (cd web && npm ci && npm run build && npx playwright test)`

- [ ] 14.1 Write `web/e2e/serve.sh` (copy `samples/backoffice` to a temp dir, `karu migrate` there, start the runtime with `--web-root dist/karu-web/browser --urls http://localhost:5180`) and point Playwright's `webServer` at it; verify the runtime starts from the script and `/api/metadata` answers
- [ ] 14.2 Replace the mocked smoke specs with real-runtime specs for both projects: start page, create a product and see it in the list, duplicate SKU error on `Sku`, footer stamp equal to the `X-Karu-Model-Commit` header; verify `npx playwright test` passes in desktop and phone
- [ ] 14.3 Add a root `README.md` quickstart (prerequisites, validate, migrations add, migrate, run runtime, run web) and confirm AGENTS.md commands; verify every command in both files runs as written from a clean clone path
- [ ] 14.4 Run the full backend and frontend test commands and `karu validate samples/backoffice`; verify all pass with 0 build warnings

## Workflow follow-up

- Run `openspec validate add-walking-skeleton` before apply and after the last group.
- Archive the change after review, then decide whether to accept ADR-0021.
