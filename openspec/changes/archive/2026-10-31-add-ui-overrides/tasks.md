# Tasks: add-ui-overrides

## Dependency overview

```text
wave 1:  1 UI model loading    2 Record read/update    3 User filters    4 Renderer: detail, sections, row links
wave 2:  5 UI rules (after 1)  6 Effective UI (after 1, 3)               7 Renderer: query columns, filter bar (after 4)
wave 3:  8 Runtime endpoints (after 2, 3, 6)           9 CLI `karu ui` (after 6)
wave 4:  10 Sample and integration (after 1-9)
```

Groups in one wave own disjoint files and test projects, so they can run in parallel worktrees.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change. Do not edit anything under
  `openspec/`.
- Treat spikes as reference only. Port and adapt their code; never reference a spike path from production code.
- Add no NuGet or npm package.
- Commit as `add-ui-overrides: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full suite
  green, not only its own project.
- Frontend gate, for groups that touch `web/`, and for group 10:
  `cd web && npm ci && npm run build && npx playwright test`.

## 1. UI model loading: schema, loader, override definitions, builder

Files: `schemas/ui.schema.json` (new), `src/Karu.Metamodel/Ui/*.cs` (new), `src/Karu.Model/ModelLoader.cs`,
`src/Karu.Model/Schema/SchemaCheck.cs`, `src/Karu.Model/Diagnostics/Codes.cs` (retire KARU605 only),
`src/Karu.Model/MetamodelBuilder.cs`, `tests/Karu.Model.Tests/UiLoadingTests.cs` (new),
`tests/Karu.Model.Tests/fixtures/ui-*/` (new), `tests/Karu.Model.Tests/SchemaKeywordTests.cs`,
`tests/Karu.Metamodel.Tests/LayerBoundaryTests.cs` (new).
Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Metamodel.Tests`, then the backend gate.

- [x] 1.1 Add the records of design D1 under `src/Karu.Metamodel/Ui/` (`UiOverrides` with `Empty`/`For`, `FeatureUi`, `PageDef`, `PageTemplate`, `GridDef`, `FormDef`, `SectionDef`, `NavGroupDef`, `NavItemDef`). Add `LayerBoundaryTests`, which fails when a non-`.Ui` metamodel type uses a `.Ui` type in a public member, and shows that it detects a planted violation. Verify with `dotnet test tests/Karu.Metamodel.Tests`.
- [x] 1.2 Write `schemas/ui.schema.json` per design D2: only the keywords of this change, the `type: ["string","object"]` navigation item, no oneOf, no keyword from the forbidden list. Embed it, add `SchemaCheck.Ui`, and update `SchemaKeywordTests` to 4 files including `ui`. Verify that `SchemaKeywordTests` passes.
- [x] 1.3 In `ModelLoader`, read `<name>.ui.yaml` into `LoadedFeature.Ui`, validate it with the `ui` schema, change the stray-file message for other `*.ui.yaml` names, and delete KARU605 (leave a "retired, do not reuse" comment in `Codes.cs`). Tests in `UiLoadingTests`: the catalogue fixture loads with no diagnostics; schema errors at the right line and column for `views`, top-level `actions`, `template: kanban`, section `visibleWhen`, navigation `{ page: ProductList, view: Active }` and a numeric navigation item; `orders.ui.yaml` in the catalogue folder gives a KARU604 warning; a feature without a UI file loads.
- [x] 1.4 In `MetamodelBuilder`, build `UiOverrides` from valid UI files: qualified names, `Columns` defaulted to the query's select, entity navigation items resolved to `<Entity>List`. Expose it as `BuildResult.Ui`, with the positional constructor unchanged. Tests: the catalogue fixture builds `ProductList` on `Catalogue.AllProducts`, `ProductDetail` on `Catalogue.Product`, and one navigation group with items pointing to `ProductList`, `BrandList`, `CategoryList`; a model without UI files has `UiOverrides.Empty`.
- [x] 1.5 Run the backend gate. `samples/backoffice` has no UI file yet, so the sample-based tests must stay unchanged and green.

## 2. Record read and update on both dialects

Files: `src/Karu.Data/Records/RecordService.cs`, `src/Karu.Data/Records/UpdateResult.cs` (new, beside the existing
result records), `src/Karu.Data/Dialect/Contracts.cs` (`IWriteBuilder.Update`),
`src/Karu.Data.Sqlite/SqliteWriteBuilder.cs`, `src/Karu.Data.PostgreSql/PostgreSqlWriteBuilder.cs`,
`tests/Karu.Data.Sqlite.Tests/Records/RecordUpdateTests.cs` (new),
`tests/Karu.Data.Sqlite.Tests/UpdateGoldenSqlTests.cs` (new), `tests/Karu.Data.Sqlite.Tests/golden/update_product.sqlite.sql` (new),
`tests/Karu.Data.PostgreSql.Tests/Records/RecordUpdateTests.cs` (new),
`tests/Karu.Data.PostgreSql.Tests/UpdateGoldenSqlTests.cs` (new),
`tests/Karu.Data.PostgreSql.Tests/golden/update_product.postgresql.sql` (new).
Do not edit the existing `GoldenSqlTests.cs` files; group 3 adds its own.
Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests`, then the backend gate.

- [x] 2.1 Add `IWriteBuilder.Update(EntityDef, long id, IReadOnlyDictionary<string, object?>)` and implement it in both providers per design D6 (`... WHERE "id" = @id AND "deleted_at" IS NULL`, every value a parameter). Pin it with the golden files `update_product.{sqlite,postgresql}.sql` in the new `UpdateGoldenSqlTests`.
- [x] 2.2 Make `RecordService.Get(EntityDef, long)` public. It returns null for a missing or soft-deleted id. Test both on both dialects.
- [x] 2.3 Add `RecordService.Update` and `UpdateResult` per design D6. Write every declared field (a field left out is null); keep validation, the live check, reference checks, the write and the unique mapping in one transaction. Tests per dialect, mirroring the data-api scenarios: change a price; required field left out (record unchanged); missing id → NotFound with no insert; keep its own unique SKU; take another record's SKU → `unique` error and record unchanged; body `id` → error on `id`; reference to a soft-deleted brand → `reference` error; a soft-deleted record → NotFound.
- [x] 2.4 Run the backend gate with `KARU_TEST_POSTGRES` set, and confirm that no PostgreSQL test was skipped.

## 3. User filters in the query engine

Files: `src/Karu.Metamodel/FilterOps.cs` (new), `src/Karu.Data/Query/ListRequest.cs`,
`src/Karu.Data/Query/UserFilters.cs` (new), `src/Karu.Data/Query/QueryResolver.cs`,
`tests/Karu.Metamodel.Tests/FilterOpsTests.cs` (new), `tests/Karu.Data.Tests/UserFilterTests.cs` (new),
`tests/Karu.Data.Sqlite.Tests/UserFilterQueryTests.cs` (new), `tests/Karu.Data.Sqlite.Tests/FilterGoldenSqlTests.cs` (new),
`tests/Karu.Data.Sqlite.Tests/golden/product_filtered_query.sqlite.sql` (new),
`tests/Karu.Data.PostgreSql.Tests/UserFilterQueryTests.cs` (new), `tests/Karu.Data.PostgreSql.Tests/FilterGoldenSqlTests.cs` (new),
`tests/Karu.Data.PostgreSql.Tests/golden/product_filtered_query.postgresql.sql` (new). Do not edit `RecordService.cs`
(group 2 owns it).
Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests`, then the backend gate.

- [x] 3.1 Add `FilterOps.For(FieldDef)` with the ops-by-type table of the ui-metadata spec (`isNull` only for fields that are not required). Verify one `FilterOpsTests` case per type, plus required and optional.
- [x] 3.2 Add the init properties `Filters` and `AllowedFilters` to `ListRequest`, and `UserFilters` parsing per design D7: codes `filterSyntax`, `filterNotAllowed` (lists the allowed paths), `filterOp` (lists the ops), `filterValue` (names the filter and the expected values), all with parameter `f`; split at the first two colons. Unit tests in `Karu.Data.Tests/UserFilterTests.cs`: one per error code, the datetime value with colons, the ref id, `isNull`, and `AllowedFilters` null rejecting any `f`.
- [x] 3.3 AND the parsed filters into `QueryResolver.NamedQuery` after the query's `where`, with the live filter first. Make sure that `eq` on a reference path compares the foreign key with the id, and add that case to the resolver if it is missing. Pin a filtered query in the golden files `product_filtered_query.{sqlite,postgresql}.sql`, and assert that no filter literal appears in the SQL text, including the value `'; DROP TABLE x; --`.
- [x] 3.4 Write the parity tests of design D7 in both `UserFilterQueryTests` files, with code-built fixture models (not the sample) and the same data and expectations: two ANDed filters; reference `eq`; `Ålesund`/`alesund` with `contains:ALE`; `isNull` on an optional reference and an optional string; decimal `ge` at 1299.00/1298.99; datetime `ge` against a row with fractional seconds; filter plus sort on a nullable reference; a filter cannot reveal a soft-deleted row. Run with `KARU_TEST_POSTGRES` set and confirm that none were skipped.
- [x] 3.5 Run the backend gate.

## 4. Renderer: detail template, sections, row links

Files: `web/src/app/core/metadata.ts` (all new metadata keys of design D10, including `filters`/`ops`/`query`, so that
group 7 only consumes them), `web/src/app/templates/form-fields.ts` (new), `web/src/app/templates/form-template.ts`,
`web/src/app/templates/detail-template.ts` (new), `web/src/app/templates/registry.ts`,
`web/src/app/templates/list-template.ts` (row and card activation only), `web/e2e/fixtures.ts` (detail page,
`sections`, `detailPage`, and `GET`/`PUT` by id mocks), `web/e2e/detail.spec.ts` (new). Do not edit `web/e2e/smoke.spec.ts`.
Test: `cd web && npm ci && npm run build && npx playwright test`.

- [x] 4.1 Extend `metadata.ts` with `sections`, `detailPage`, `listPage`, `query`, `filters` and `ops`. Move the controls and validators into `form-fields.ts` and render sections in the create form; a page without `sections` renders `fields` as one untitled section. Verify that `npm run build` passes and that the existing `renderer.spec.ts` and `smoke.spec.ts` still pass unchanged.
- [x] 4.2 Add `detail-template.ts` and register `detail` per design D10: load by `:id`, edit, PUT every field, show "Saved", place 422 errors on fields, and show not-found with a link to `listPage`. In `detail.spec.ts` (mocked), cover: open and save, where the PUT body carries `price` `"1199.00"` and `brand` 3; a duplicate SKU message under `Sku` that clears on edit; 404 not found; `/catalogue/product/new` showing the create form; section headings in order with an untitled final block.
- [x] 4.3 Make list rows (table) and cards (phone) open `detailPage` with the row's id by click and by Enter when `detailPage` is set; leave rows inert otherwise. Add a test in `detail.spec.ts` that opens `/catalogue/product/7` from the list, in both viewport projects.
- [x] 4.4 Run the frontend gate. Both projects must pass, including the smoke suite against today's runtime.

## 5. UI reference rules (after group 1)

Files: `src/Karu.Model/Rules/UiRules.cs` (new), `src/Karu.Model/Rules/ModelRules.cs`,
`src/Karu.Model/Rules/NameRules.cs` (page-name casing and KARU505 across pages), `src/Karu.Model/Rules/QueryRules.cs`
(only to share the path resolver), `src/Karu.Model/Diagnostics/Codes.cs` (KARU401 to KARU405, the widened KARU505 text),
`tests/Karu.Model.Tests/UiRuleTests.cs` (new), `tests/Karu.Model.Tests/fixtures/ui-rules-*/` (new, or in-test temp folders).
Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [x] 5.1 Add the codes of design D3 to `Codes.cs`, and the shape and name rules (KARU403, KARU404, KARU505 for pages, KARU305 casing for page names). Tests, one per ui-overrides scenario: list page without grid; `ProductCard`; `ProductCreate` declared; `BrandList` on `AllProducts`; page `Brand` next to entity `Brand`; detail page as a navigation item.
- [x] 5.2 Add the reference rules (KARU401, KARU402, KARU405), using the shared path resolver and the did-you-mean helper. Tests, one per scenario: `AllProduct`; `query: Product`; column `warrantyMonths` not selected; `userFilters` with `brand`/`category` accepted; `stauts`; `id` as a user filter; `Produt`; section field `warranty`; `price` in two sections (error at the second); navigation `Brnd`; `ProductList`, `Brand`, `{ page: CategoryList }` and a qualified `Catalogue.Brand` accepted.
- [x] 5.3 Skip UI reference checks for a feature whose application or UI file has errors, and for references into a feature whose application file has errors. Test: a broken `AllProducts` select path reports only the application-file error.
- [x] 5.4 Run the backend gate.

## 6. Effective UI (after groups 1 and 3)

Files: `src/Karu.Ui/EffectiveUi.cs` (new), `src/Karu.Ui/DefaultUi.cs` (delegates), `src/Karu.Ui/UiMetadata.cs` (new
optional members of design D4), `tests/Karu.Ui.Tests/EffectiveUiTests.cs` (new),
`tests/Karu.Ui.Tests/DefaultUiTests.cs`, `tests/Karu.Ui.Tests/ReferenceUiTests.cs`,
`tests/Karu.Ui.Tests/golden/product-metadata.json`. Fix only assertions that enumerate pages in
`tests/Karu.Runtime.Tests` and `tests/Karu.Cli.Tests`, if the gate shows any.
Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests`, then the backend gate.

- [x] 6.1 Add the computed `<Entity>Detail` page (route `.../:id`, `listPage`, one untitled section), `sections` on create pages and `detailPage` on list pages, in the page order of design D4 (`List`, `Create`, `Detail`). Regenerate `product-metadata.json` and verify it by review: only additions. Update the existing default-UI assertions.
- [x] 6.2 Add `EffectiveUi.Compute(AppModel, UiOverrides)` and `ComputeFeature`: overrides by name, new pages with kebab routes and word titles, list pages on queries (`query`, `/api/list/...` endpoint, path columns and labels, create action and `detailPage` of the source entity, no default sort), `filters` with `FilterOps`, sections with the trailing untitled section copied to the create page, and per-feature navigation with label keys. Tests from code-built `AppModel` plus `UiOverrides`, one per ui-metadata scenario: overridden product list; `CheapProductList`; `brand.name` label; product list filters; no filters on `BrandList`; `BrandDetail`; product detail sections; entity item label; declared navigation replacing only its feature's group (with a second feature); start route from the first item; the `ean` field in the trailing section.
- [x] 6.3 Run the backend gate. The runtime still uses `DefaultUi.Compute`, so its metadata now carries detail pages; fix any assertion that enumerates pages. Then run the frontend gate once to confirm that the smoke suite passes with detail pages in the metadata.

## 7. Renderer: query columns and filter bar (after group 4)

Files: `web/src/app/templates/filter-bar.ts` (new), `web/src/app/templates/list-template.ts` (filter state and the `f`
params), `web/e2e/fixtures.ts` (query-based `ProductList` with `filters`, plus a `/api/list/catalogue/ProductList` mock
that applies `f`), `web/e2e/filters.spec.ts` (new). Do not edit `web/e2e/smoke.spec.ts`.
Test: `cd web && npm ci && npm run build && npx playwright test`.

- [x] 7.1 Port the spike filter bar into `filter-bar.ts` per design D10: fields and ops from metadata, value control by type, `LookupControl` for references, removable chips, repeated `f` parameters, reset to page 1, and 400 messages in `list-errors`. Tests in `filters.spec.ts`: filter by status (the request has `f=status:eq:Active` and `page=1`, plus chip `Status eq Active`); remove a filter (request without `f`); brand through the lookup (`f=brand:eq:3`, chip `Brand eq Lumina`); a 400 shows its message; a page without `filters` shows no bar.
- [x] 7.2 Add a test that a `brand.name` column shows `Lumina` from a query row, and an empty cell for null, in both viewport projects. Confirm that the phone layout with the filter bar has no horizontal scroll.
- [x] 7.3 Run the frontend gate.

## 8. Runtime endpoints and wiring (after groups 2, 3 and 6)

Files: `src/Karu.Runtime/ApiEndpoints.cs`, `src/Karu.Runtime/RuntimeHost.cs`, `src/Karu.Runtime/README.md` (endpoint
list), `tests/Karu.Runtime.Tests/RecordByIdApiTests.cs` (new), `tests/Karu.Runtime.Tests/ListPageApiTests.cs` (new),
`tests/Karu.Runtime.Tests/PostgresListPageApiTests.cs` (new), `tests/Karu.Runtime.Tests/fixtures/catalogue-ui/` (new: a
copy of the sample with the UI file of design D11 and its migrations).
Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Runtime.Tests`, then the backend gate.

- [x] 8.1 Add `GET` and `PUT /api/data/{feature}/{entity}/{id}` per design D8. Tests, one per data-api scenario: read a product; soft-deleted → 404 naming entity and id; `abc` → 404; change a price; required left out; missing id → 404 with no insert; own unique SKU kept; another record's SKU → 422; body `id` → 422; deleted reference → 422; malformed JSON → 400; the `X-Karu-Model-Commit` header on each.
- [x] 8.2 Add `GET /api/list/{feature}/{page}` with `AllowedFilters` from the page's grid, and switch the metadata to `EffectiveUi.Compute(model, build.Ui)`. Tests on the `catalogue-ui` fixture: product list rows (order and keys); `BrandList` → 404; two filters; filter by reference; `filterValue`, `filterNotAllowed` (listing the allowed paths) and `filterOp`; a deleted product stays hidden; the quote value gives 200 with no items; metadata has `ProductList` with `isDefault: false` and the `ProductDetail` sections. The same filter cases go in `PostgresListPageApiTests`, which runs with `KARU_TEST_POSTGRES` set.
- [x] 8.3 Document the new endpoints in `src/Karu.Runtime/README.md`, and verify the documented `curl` examples against a running runtime on the fixture.
- [x] 8.4 Run the backend gate, and confirm that no PostgreSQL test was skipped.

## 9. CLI `karu ui` (after group 6)

Files: `src/Karu.Cli/Program.cs`, `tests/Karu.Cli.Tests/UiCommandTests.cs` (new), `tests/Karu.Cli.Tests/fixtures/ui/`
(new: a model with a UI file, and one with a schema error in its UI file).
Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Cli.Tests`, then the backend gate.

- [x] 9.1 Add `ui <folder> [feature]` to the dispatcher and the usage text per design D9. Tests: on the fixture, `ui <fixture> catalogue` exits 0 with `ProductList` `isDefault: false` and `BrandList` `isDefault: true`; `ui <fixture> orders` exits 2 naming `orders`; the schema-error fixture prints the diagnostic in the standard format and exits 1; `ui` without a folder prints usage and exits 2.
- [x] 9.2 Test that the CLI JSON for the fixture equals `EffectiveUi.Compute` serialised by the runtime's options, compared as parsed JSON with `modelCommit` ignored. Group 10 adds the end-to-end comparison with a running runtime.
- [x] 9.3 Run the backend gate.

## 10. Sample and integration (after groups 1 to 9)

Files: `samples/backoffice/features/catalogue/catalogue.ui.yaml` (new, design D11),
`tests/Karu.Model.Tests/PilotModelTests.cs`, sample-based assertions in `tests/Karu.Runtime.Tests/*.cs` (for example
`ApiTests.cs`, `ReferenceApiTests.cs`, and the `ean` "UI follows the model" test), `tests/Karu.Cli.Tests/CliTests.cs`
(validate and `ui` on the sample), `web/e2e/smoke.spec.ts`, `docs/design/pilot-model/README.md` ("Built in" column for
the UI row and the Q10 answer), `docs/adr/0007-computed-default-ui.md` (open point on navigation settled),
`docs/design/karu-design-plan.md` (build status row), `web/README.md` if it lists templates.
Test: the backend gate with `KARU_TEST_POSTGRES` set, then the frontend gate.

- [x] 10.1 Add the sample UI file of design D11. Verify that `dotnet run --project src/Karu.Cli -- validate samples/backoffice` prints `model is valid`, and that `PilotModelTests` asserts no diagnostics plus the built overrides (metamodel scenario "Sample overrides built").
- [x] 10.2 Update the sample-based runtime and CLI assertions that the overrides change (the `ProductList` columns are now query paths, and the endpoint is `/api/list/...`). Split the `ean` test into the two ui-metadata scenarios: a copy with the UI file removed, and a copy with it, where `ean` is last in the trailing section. Add the CLI test "same as the runtime", which compares `karu ui samples/backoffice` with a running runtime's `/api/metadata`, ignoring `modelCommit`.
- [x] 10.3 Extend `smoke.spec.ts` against the real runtime in both viewports: the start page and navigation are unchanged (`Catalogue`: Products, Brands, Categories); the Products list shows the `Brand name` column; create a product and see it in the list; filter by status and by SKU `startsWith`; open a product, change its price and save, then confirm the new price after a reload and in the list; a phone layout without horizontal scroll.
- [x] 10.4 Update the docs listed above: pilot-model README "Built in" for `*.ui.yaml` pages and `navigation` (views and actions not yet), the Q10 answer (entity names allowed, ADR-0024), the navigation open point in ADR-0007 marked settled (per-feature replace, amended date), and the build-status row in the design plan. Review the diff with `git diff docs/` for accuracy against the specs.
- [x] 10.5 Run the backend gate with `KARU_TEST_POSTGRES` set, and fail the group if any PostgreSQL test was reported skipped. Then run the frontend gate. Report the test counts of both.
