# Tasks: references and queries

Dependency overview (a wave is every group whose dependencies are done):

- Group 1: no dependency
- Group 2: no dependency
- Group 3: after group 1
- Group 4: after groups 1 and 3
- Group 5: after group 4
- Group 6: after group 3
- Group 7: after group 6
- Group 8: after groups 2, 5, 6 and 7
- Group 9: after group 8

Waves: {1, 2}, {3}, {4, 6}, {5, 7}, {8}, {9}.

Shared rules for every group: read proposal.md, design.md and the delta specs first; follow AGENTS.md (no new
NuGet or npm package); never edit `openspec/`; spikes are reference only, never referenced by production code.
`TreatWarningsAsErrors` is on. Tests that copy model folders delete their temp folders on teardown. Commit as
`add-references-and-queries: group <n>`.

Backend gate for every backend group: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test Karu.slnx`.

## 1. Model loading and metamodel for references and queries

Files: `src/Karu.Metamodel/{FieldType,FieldDef,EntityDef,FeatureDef,AppModel,Naming}.cs`, new
`src/Karu.Metamodel/{QueryDef,ConditionDef}.cs`; `src/Karu.Model/MetamodelBuilder.cs`,
`src/Karu.Model/Rules/{FieldRules,NameRules,ModelRules}.cs`, new `src/Karu.Model/Rules/{ReferenceRules,QueryRules}.cs`,
`src/Karu.Model/Diagnostics/Codes.cs`; `schemas/app.schema.json`; `tests/Karu.Metamodel.Tests/**`,
`tests/Karu.Model.Tests/**` (new fixtures under `fixtures/`). Exhaustive `FieldType` switches elsewhere get only
a `FieldType.Ref => throw new NotSupportedException(...)` arm when the build requires it. Keep existing
constructors source-compatible (new parameters optional) so other projects compile untouched. Do not change
`samples/backoffice`.

Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [x] 1.1 Add `FieldType.Ref`, `ReferenceTarget`, `FieldDef.Target`, `Naming.ReferenceColumn` (`brand` → `brand_id`) and `EntityDef.DisplayField` (design D1); verify with Metamodel tests for the column name and the three display-convention cases (`name`, first string field, id)
- [x] 1.2 Add `QueryDef`, `OrderDef`, `ConditionDef` (`CondCompare`, `CondAll`, `CondAny`, `CondNot`, `CondOp`) and `FeatureDef.Queries` / `AppModel.FindQuery` (design D1); verify with a Metamodel test constructing a query
- [x] 1.3 Extend `schemas/app.schema.json` with `ref` on fields (`type` no longer schema-required) and a top-level `queries` section with the condition definitions ported from `spikes/yaml-validator/schemas/condition.schema.json` (design D2); verify `SchemaKeywordTests` still pass and a fixture with `params:` in a query gives an unknown-key error listing from, select, where and orderBy
- [x] 1.4 Add the field rules "either `type` or `ref`" (neither or both is an error) and "reference fields do not take type/unique/min/max/values/precision/scale", and reserve `deletedAt` in `NameRules` (codes KARU307–KARU309); verify with fixtures for each scenario in the model-loading delta, the entity-references "Reference field declaration" requirement and the soft-delete "deletedAt is reserved" requirement
- [x] 1.5 Port reference resolution from `spikes/yaml-validator/src/Karu.Validator/ModelRules.cs` into `ReferenceRules`: per-feature symbol table of entities and queries, unqualified and `Feature.Entity` lookup, did-you-mean, qualify-it hint, "reference must name an entity", duplicate names across kinds (KARU310, KARU311, KARU505); verify with fixtures for every scenario of "References resolved at load" (including a two-feature orders/customers fixture) and "Names unique across element kinds"
- [x] 1.6 Make the storage-collision check use the reference column (`brandId` vs `brand` → `brand_id`); verify with the "Column collision" fixture
- [x] 1.7 Add `QueryRules`: resolve `from`, every path in `select`/`where`/`orderBy` (any depth through references), type-check condition values against the terminal field (enum values, numbers, text, `isNull` only for paths ending in a reference), reject `{ param: }` (KARU320–KARU323); verify with fixtures for each named-queries scenario about loading (misspelt segment, path through non-reference, two-level path, unknown enum value, parameter value, unknown source entity)
- [x] 1.8 Build references (with `ReferenceTarget` qualified name and table) and queries (typed `ConditionDef` values, `orderBy` string or `{ field, dir }` form) in `MetamodelBuilder`; verify with a Model test that builds a fixture model with Brand, Category (self `parent`) and Product with `AllProducts` and `ActiveProducts`, and asserts targets, paths, typed values and order items

## 2. Drift: database built from other scripts

Files: `src/Karu.Data/Migrations/{MigrationStatus,MigrationRunner}.cs`, `src/Karu.Cli/Program.cs` (only if the
message is not passed through already), `tests/Karu.Data.Sqlite.Tests/Migrations/{MigrationStatusTests,MigrationRunnerTests}.cs`,
`tests/Karu.Cli.Tests/CliTests.cs`, `tests/Karu.Runtime.Tests/RuntimeHostTests.cs`. Do not touch other files under
`tests/Karu.Data.Sqlite.Tests/`.

Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Migrations" && dotnet test tests/Karu.Cli.Tests && dotnet test tests/Karu.Runtime.Tests`, then the backend gate.

- [x] 2.1 Add `MigrationProblemKind.UnknownScript` to `MigrationStatus.Check` for each journalled name without a file, with the message from design D6; verify with a MigrationStatus test whose journal lists `0001_create_product.sql` and whose folder holds only `0001_create_catalogue.sql`
- [x] 2.2 Make `MigrationRunner` refuse to apply anything when the journal lists an unknown script and report the same message; verify with a runner test that nothing is applied and the result is a failure
- [x] 2.3 Verify the user-facing behaviour: a CLI test that `karu migrate` exits 1 naming the script and "delete" plus "karu migrate", and a runtime test that startup throws with exit code 3 and the same message

## 3. Soft-delete field and storage DDL (after group 1)

Files: `src/Karu.Metamodel/{FieldDef,EntityDef}.cs`; `src/Karu.Data/Migrations/{ModelSnapshot,SnapshotDiff,ScriptWriter,MigrationStatus}.cs`,
`src/Karu.Data/Schema/SchemaOperation.cs`, `src/Karu.Data/Query/QueryResolver.cs` (one line: list select skips
`deletedAt`), `src/Karu.Data/Records/RecordJson.cs` (skip `deletedAt`), `src/Karu.Data/Records/FieldRules.cs`
(only if needed for `readOnly` on `deletedAt`); `src/Karu.Data.Sqlite/{SqliteDdlGenerator,SqliteTypeMapper,SqliteValueConverter}.cs`;
`src/Karu.Cli/Program.cs` (snapshot-format message); `src/Karu.Ui/DefaultUi.cs` (one line: skip platform fields);
`samples/backoffice/migrations/**` (regenerated, model unchanged); tests `tests/Karu.Data.Tests/Migrations/**`,
`tests/Karu.Data.Sqlite.Tests/{DdlTests,ValueConverterTests}.cs`, `tests/Karu.Data.Sqlite.Tests/golden/create_product.sqlite.sql`,
`tests/Karu.Data.Sqlite.Tests/Migrations/{ScriptWriterTests.cs,golden/}`, assertions on field order in
`tests/Karu.Model.Tests/PilotModelTests.cs` and `tests/Karu.Metamodel.Tests/`, and `tests/Karu.Cli.Tests/CliTests.cs`
only for the snapshot-format scenario.

Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Cli.Tests`, then the backend gate.

- [x] 3.1 Add `FieldDef.PlatformDeletedAt`, `IsPlatform`, `EntityDef.DeletedAt` and `DeclaredFields`; `Fields` becomes `[id, deletedAt, ...declared]` (design D1); update field-order assertions and verify the soft-delete "Product fields" scenario in a Metamodel test
- [x] 3.2 Keep `deletedAt` out of the API and UI: `RecordJson` skips it, `DefaultUi` skips platform fields, the list query does not select it, and a client-sent `deletedAt` gets `readOnly`; verify the existing Ui golden and API tests are unchanged, and add a FieldRules test for `readOnly` on `deletedAt`
- [x] 3.3 Snapshot format 2 with `references` per column and `SnapshotFormatException` for other versions; `karu migrations add` and `MigrationStatus` print the regenerate-and-recreate message (design D6); verify with snapshot round-trip tests and the "Snapshot of the walking skeleton" scenario as a CLI test
- [x] 3.4 Schema operations: inline `REFERENCES` for reference columns, partial `CreateUniqueIndex` (`WHERE "deleted_at" IS NULL`), new `CreateIndex` (`ix_<table>_<column>`) for reference columns; SQLite type mapper and value converter handle `Ref` like `Id`; verify with a DDL golden for a fixture Product with a `brand` reference matching the sqlite-dialect "Create-table DDL for Product" scenario
- [x] 3.5 `SnapshotDiff` creates new tables in reference order (self references allowed, edges to existing tables ignored, cycles among new tables refused as "reference cycle"); `ScriptWriter.DefaultName` follows creation order; verify with diff tests for the catalogue order, the A↔B cycle and an enum-to-reference change refused as a changed field
- [x] 3.6 Regenerate `samples/backoffice/migrations/` from an empty folder (`dotnet run --project src/Karu.Cli -- migrations add samples/backoffice`) and update the migration golden copy; verify `dotnet run --project src/Karu.Cli -- migrate` on a temp copy succeeds and the backend gate passes
- [x] 3.7 Verify a partial unique index lets a deleted SKU be reused: a Data.Sqlite test inserts a product, sets `deleted_at` by SQL, and inserts the same SKU again

## 4. Query resolution and compilation with joins (after groups 1 and 3)

Files: `src/Karu.Data/Query/{ResolvedQuery,QueryResolver,ListRequest}.cs`, new `src/Karu.Data/Query/LikePattern.cs`,
`src/Karu.Data/Dialect/CompiledQuery.cs`, `src/Karu.Data.Sqlite/SqlKataQueryCompiler.cs`,
`src/Karu.Data/Records/RecordService.cs` (only to compile against the new `ResolvedField` shape);
tests `tests/Karu.Data.Tests/QueryResolverTests.cs` (+ a fixture model folder under `tests/Karu.Data.Tests/fixtures/`),
`tests/Karu.Data.Sqlite.Tests/{GoldenSqlTests,QueryAndWriteTests,TestSupport}.cs`, `tests/Karu.Data.Sqlite.Tests/golden/**`.
Group 6 runs in parallel and owns `src/Karu.Ui/` and `tests/Karu.Ui.Tests/`.

Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests`, then the backend gate.

- [x] 4.1 Port `ResolvedField(Path, TableAlias, Column, Field, OutputName)`, `ResolvedJoin` and `RootAlias` from `spikes/data-access/src/Karu.DataAccess/QueryResolver.cs`; output names `c0, c1, ...`; `CompiledQuery.Select` maps them back to paths (design D3); verify resolver tests for one join per distinct prefix and aliases `t0`, `j_brand`, `j_category_parent`
- [x] 4.2 The resolver ANDs `t0.deleted_at IS NULL` first into every query and count; verify a resolver test and a Data.Sqlite test where one of three products deleted by SQL leaves `total` 2
- [x] 4.3 Translate `ConditionDef` into resolved conditions with paths, with LIKE escaping ported from the spike; verify with Data.Sqlite tests for `startsWith` on `brand.name` (ASCII case-insensitive) and a literal `%` in a value
- [x] 4.4 `ListQuery`: display joins for reference fields and `sort=<ref>` ordering by display text then id; `NamedQuery`: select paths plus id and display joins, `sort` limited to select paths (400 listing them), `orderBy` with `dir`, id tie-break; `Lookup(entity, q, size)` and `Exists(target, id)` (design D3); verify resolver tests for each named-queries sort scenario and lookup id-display rule
- [x] 4.5 SqlKata compiler: `from ... as t0`, LEFT JOINs, qualified columns; update the product-list goldens and add goldens for a join query and a lookup query for SQLite, PostgreSQL and SQL Server; verify `GoldenSqlTests` and the sqlite-dialect "Reference path join" scenario

## 5. Records, query and lookup endpoints (after group 4)

Files: `src/Karu.Data/Records/{RecordService,RecordJson,FieldRules,ListResult}.cs` (new `RefValue`, `QueryRow`
types beside them), `src/Karu.Runtime/{ApiEndpoints,RuntimeHost}.cs`; tests `tests/Karu.Data.Sqlite.Tests/Records/**`,
`tests/Karu.Data.Tests/Records/FieldRulesTests.cs`, `tests/Karu.Runtime.Tests/**` (a fixture model with references
under `tests/Karu.Runtime.Tests/fixtures/`, migrations generated into a temp copy at test setup, not committed).
Group 7 runs in parallel and owns `web/`.

Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Runtime.Tests`, then the backend gate.

- [x] 5.1 Read references as `RefValue(id, display)` and write them as `{ "id", "display" }` or null; verify the data-api "Reference as object" and entity-references "Category without parent" scenarios
- [x] 5.2 Accept a JSON integer for a reference (`type` error otherwise) and check each non-null reference with `Exists` inside the insert transaction, collecting `reference` errors with all other errors; verify the "Unknown brand", "Deleted brand", "Reference that is not a number" and "Several invalid fields" scenarios
- [x] 5.3 `RecordService` runs named queries (rows keyed by path, typed JSON per terminal field, null through unset references) and lookups; verify the named-queries "Active products", "Unset reference on a path", "Decimal in a query row" scenarios as service tests
- [x] 5.4 Map `GET /api/query/{feature}/{query}` and `GET /api/lookup/{feature}/{entity}` before the catch-all, with 400/404 bodies like the data API; verify runtime tests for every lookup scenario (picker order, `q`, `%25`, invalid size), "Unknown query", "Sort by a selected path", "Sort by a path not selected" and the `X-Karu-Model-Commit` header on both endpoints
- [x] 5.5 Verify the soft-delete read scenarios end to end in runtime tests: a product deleted by SQL is missing from the list, `AllProducts` and lookups; a deleted SKU can be reused (201) and a live one cannot (422 `unique`); no response contains `deletedAt`

## 6. Default UI metadata for references (after group 3)

Files: `src/Karu.Ui/{UiMetadata,DefaultUi}.cs`, `tests/Karu.Ui.Tests/**` (models built in code; leave
`golden/product-metadata.json` as is unless the flat sample's output changes). Group 4 runs in parallel and owns
`src/Karu.Data*` and their tests.

Test command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests`, then the backend gate.

- [x] 6.1 Map reference fields to type `ref` with `Lookup` = `/api/lookup/<feature>/<Entity>` of the target on form fields and as sortable `ref` columns on lists; verify Ui tests for the ui-metadata "Product list columns" and "Product form fields" scenarios against a code-built Product/Brand/Category model
- [x] 6.2 Verify navigation and pages for three entities: a Ui test asserting the "Pilot navigation" scenario (Products, Brands, Categories; start route `catalogue/product`) on the code-built model, and that no page contains `deletedAt`

## 7. Renderer: reference cells and lookup control (after group 6)

Files: `web/src/app/core/metadata.ts`, `web/src/app/templates/{list-template,form-template}.ts`, new
`web/src/app/templates/lookup.ts` (ported from `spikes/angular-renderer/src/app/templates/lookup.ts`),
`web/e2e/fixtures.ts`, `web/e2e/renderer.spec.ts`. Do not touch `web/e2e/smoke.spec.ts` (group 8). Match the
metadata shape in `src/Karu.Ui/UiMetadata.cs` from group 6 and the lookup response `{ items: [{ id, display }], total }`
from design D3/D4; report any divergence in notes. If `web/.pw-libs` is missing in the worktree, copy it from the
main checkout's `web/.pw-libs`.

Test command: `cd web && npm ci && npm run build && npx playwright test e2e/renderer.spec.ts`.

- [x] 7.1 Add `'ref'` and `lookup` to the metadata types and show `display` (empty when null) in list cells and cards; verify a mocked renderer test for the web-renderer "Reference cell" scenario at both viewports
- [x] 7.2 Implement the lookup control (debounced `q` request, listbox, mouse and Enter selection, holds `{ id, display }`, posts `id`, required rule on the chosen value) in the form template; verify mocked renderer tests for "Lookup search" and that the create request body carries the brand id, and that a required empty lookup shows `Brand is required.` and sends nothing

## 8. Sample catalogue and integration (after groups 2, 5, 6 and 7)

Files: `samples/backoffice/features/catalogue/catalogue.app.yaml`, `samples/backoffice/migrations/**`
(regenerated as `0001_create_catalogue.sql`), `tests/Karu.Data.Sqlite.Tests/Migrations/golden/` (replace the old
golden), tests that read the sample (`tests/Karu.Model.Tests/PilotModelTests.cs`, `tests/Karu.Ui.Tests/golden/product-metadata.json`
and `DefaultUiTests.cs`, `tests/Karu.Runtime.Tests/**`, `tests/Karu.Cli.Tests/CliTests.cs`,
`tests/Karu.Data.Sqlite.Tests/Migrations/ScriptWriterTests.cs`), `web/e2e/smoke.spec.ts`, `src/Karu.Runtime/README.md`.

Test command: the backend gate, then `export PATH=$HOME/.dotnet:$PATH && dotnet run --project src/Karu.Cli -- validate samples/backoffice`, then `cd web && npm ci && npm run build && npx playwright test`.

- [x] 8.1 Write the sample catalogue per design D9 (Product first with `brand`/`category` references and `status`, Brand, Category with `parent`, queries `AllProducts` and `ActiveProducts`); verify `karu validate samples/backoffice` prints `model is valid`
- [x] 8.2 Delete `samples/backoffice/migrations/` and run `dotnet run --project src/Karu.Cli -- migrations add samples/backoffice create_catalogue`; replace the migration golden with `0001_create_catalogue.sql`; verify the "First migration for the pilot" and "Catalogue order" scenarios in CLI/ScriptWriter tests and `karu migrate` on a temp copy
- [x] 8.3 Update sample-based tests to the new model (fields order with `status`, Ui golden with references and three nav items, API tests creating a brand and category before products); verify the metamodel "Product in the pilot model", "Reference target" and "Queries in the metamodel" scenarios and the data-api "Create a product" and "Sort by a reference" scenarios
- [x] 8.4 Update `web/e2e/smoke.spec.ts` to create a brand and a category through the data API before filling the product form with the lookups; verify the full Playwright suite passes in both viewport projects
- [x] 8.5 Update `src/Karu.Runtime/README.md` (endpoints `/api/query`, `/api/lookup`; recreate the dev database after this change); verify the documented commands run as written on a temp copy

## 9. Documentation and final verification (after group 8)

Files: `docs/design/pilot-model/README.md` (questions 9 and 14: settled for development by recreating the
database; the "What is new" table marks `ref` and `queries` with `select/where/orderBy` as built),
`docs/adr/0022-soft-delete.md` (More Information: the walking-skeleton open point was settled by recreating the
development database in change add-references-and-queries; status and decision unchanged).

Test command: the backend gate, then `export PATH=$HOME/.dotnet:$PATH && dotnet run --project src/Karu.Cli -- validate samples/backoffice`, then `cd web && npm ci && npm run build && npx playwright test`.

- [ ] 9.1 Update the pilot-model README and the ADR-0022 note as listed; verify that `git diff --stat` touches only those two docs files in this group
- [ ] 9.2 Run all three test commands on the merged branch and recreate a dev database from scratch (`rm -f samples/backoffice/data/backoffice.db && dotnet run --project src/Karu.Cli -- migrate samples/backoffice`); verify all pass and `git status --short` is clean afterwards

## Workflow follow-up

- Review, then archive the change with `openspec archive add-references-and-queries` and validate the main specs.
- ADR-0022's open point on alter-column migrations stays open for a later change.
