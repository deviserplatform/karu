# Tasks: add-views

## Dependency overview

```text
wave 1:  1 UI model loading: schema, types, builder, codes    2 Query engine: view condition    3 Renderer: navigation views, view picker
wave 2:  4 View and navigation rules (after 1)    5 Effective UI and `karu ui` (after 1)    6 Runtime `view` parameter (after 1, 2)
wave 3:  7 Sample and integration (after 1-6)
```

The groups in one wave own disjoint files and test files, so they can run in parallel worktrees. Only group 3 (wave
1) and group 7 (wave 3) run the Playwright gate; wave 2 has no web group. The parent runs the frontend gate after each
merge.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change. Do not edit anything under
  `openspec/`.
- Add no NuGet or npm package.
- Commit as `add-views: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full suite
  green, not only its own project.
- Frontend gate, for groups 3 and 7 only: `cd web && npm ci && npm run build && npx playwright test`.
- `samples/backoffice` stays unchanged until group 7. Earlier groups test against code-built models or their own
  fixture folders.
- Give `dotnet test` and git merges a timeout of 600 s. They are slow on /mnt/d.

## 1. UI model loading: schema, view types, builder, codes

Files:
- `schemas/ui.schema.json` (page `views`, navigation item `view`, copied condition definitions; design D2).
- `src/Karu.Model/Schema/SchemaCheck.cs` (navigation item type message only).
- `src/Karu.Metamodel/Ui/UiOverrides.cs` (`ViewDef`, `PageDef.Views`, `PageDef.FindView`, `NavItemDef.View`; design D1).
- `src/Karu.Model/MetamodelBuilder.cs`: only `BuildFeatureUi` and `NavItem`, plus new private helpers placed after them.
- `src/Karu.Model/Diagnostics/Codes.cs`: KARU407, KARU408, KARU409 with doc comments (design D3).
- Tests: `tests/Karu.Model.Tests/ViewLoadingTests.cs` (new), `tests/Karu.Model.Tests/SchemaDefinitionsTests.cs`
  (new), `tests/Karu.Model.Tests/fixtures/ui-views*/` (new), and the existing tests that expect `views`/`view` to be
  unknown: `UiLoadingTests.cs` with fixtures `ui-page-views` and `ui-nav-view`, `UiRuleTests.cs`
  (`Ui_file_with_a_schema_error_gets_no_reference_checks`), `tests/Karu.Cli.Tests/UiCommandTests.cs` with
  `tests/Karu.Cli.Tests/fixtures/ui/schema-error/`.
- Do not edit `UiRules.cs` or `QueryRules.cs` (group 4).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Cli.Tests`,
then the backend gate.

- [x] 1.1 Extend `ui.schema.json` per design D2: page `views` (`minProperties: 1`, each view `{ where }` only),
      navigation item `view`, and verbatim copies of the condition definitions. Add `SchemaDefinitionsTests`, which
      fails when any copied definition differs from `app.schema.json`, and show that it catches a planted difference.
      Verify that `SchemaKeywordTests` still passes (no forbidden keyword, five files).
- [x] 1.2 Rewrite the tests that relied on `views` and `view` being unknown: the `ui-page-views` fixture becomes a page
      with `parameters` (rename the fixture to `ui-page-parameters`), `ui-nav-view` becomes an item with `badge`
      (rename to `ui-nav-badge`), `UiRuleTests` uses `parameters: {}`, and the CLI `schema-error` fixture uses
      `parameters`. Update the navigation type message for `{ page: <Page>, view: <View> }` in `SchemaCheck` and in
      the `ui-nav-number` expectation. Verify in `ViewLoadingTests` schema errors at the right line and column for the
      scenarios "Views not supported yet" (view `orderBy`, listing `where`) and "View in navigation not supported yet"
      (`badge`, listing page and view), plus a view without `where` and `views: {}`.
- [x] 1.3 Add the D1 types. Keep every existing constructor signature. Verify that `dotnet build Karu.slnx` compiles
      with no edits outside this group's files and that `LayerBoundaryTests` passes.
- [x] 1.4 Build views and navigation views per design D6. Verify in `ViewLoadingTests` on an `ui-views` fixture (a copy
      of `ui-catalogue` with views and view navigation items) the scenarios "Catalogue overrides load", "Product views
      load" (no diagnostics), and the metamodel scenarios "Draft products view built", "Shorthand list built",
      "Navigation item with a view" and "Combined condition" (`CondAll` of `In` and `Not(Contains)`).
- [x] 1.5 Add KARU407 to KARU409 to `Codes.cs` with their doc comments. Run the backend gate.

## 2. Query engine: view condition on named queries

Files:
- `src/Karu.Data/Query/ListRequest.cs` (`View`), `src/Karu.Data/Query/QueryResolver.cs` (`NamedQuery` only).
- New tests: `tests/Karu.Data.Tests/ViewResolverTests.cs`, `tests/Karu.Data.Sqlite.Tests/ViewGoldenSqlTests.cs`,
  `tests/Karu.Data.Sqlite.Tests/golden/product_view_query.sqlite.sql`, `tests/Karu.Data.Sqlite.Tests/ViewQueryTests.cs`,
  and the same three files under `tests/Karu.Data.PostgreSql.Tests/` (golden `product_view_query.postgresql.sql`).
- Do not edit `RecordService.cs`, `UserFilters.cs` or the existing golden files and test files.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests`,
then the backend gate.

- [x] 2.1 Add `ListRequest.View` and AND it in `NamedQuery` per design D7: `Live(All(where, view, f...))`. Verify with
      `ViewResolverTests` (code-built model): the live rule comes first, then `where`, then the view, then the filters;
      a null view resolves exactly as today; a view on `brand.name` adds the join.
- [x] 2.2 Pin `product_view_query` in golden files for both dialects per design D7, and assert that no view or filter
      literal, including `'; DROP TABLE x; --`, appears in the SQL text (data-api scenario "View value not in the SQL
      text"). Verify that the existing golden files are unchanged.
- [x] 2.3 Write `ViewQueryTests` for both dialects with the same code-built model, data and expectations, one test per
      hazard row of design D7 (case folding, null under `not`/`ne`, `in` and `isNull`, reference path, decimal, view
      plus filter plus sort, soft-deleted rows), covering the data-api scenarios "Non-ASCII text in a view", "Not over
      a null field", "Filter cannot widen a view" and "Deleted records stay hidden in a view". Run with
      `KARU_TEST_POSTGRES` set and confirm that none were skipped. Then run the backend gate.

## 3. Renderer: navigation views, view picker, views with filters

Files:
- `web/src/app/core/metadata.ts` (every new key of design D8, so group 7 only consumes them).
- `web/src/app/app.ts` (navigation links with `view`, tracking, active state), `web/src/app/templates/registry.ts`
  (start-route redirect function), `web/src/app/templates/list-template.ts` (`view` input, request parameter, view
  picker, reset of filters and page, empty state), `web/src/app/templates/view-picker.ts` (new, if the picker is a
  component of its own).
- `web/e2e/fixtures.ts` (a `views` metadata option, view navigation items, a list mock that applies a view table and
  answers 400 `unknownView`), `web/e2e/views.spec.ts` (new).
- Do not edit `web/e2e/smoke.spec.ts` (group 7).

Test: `cd web && npm ci && npm run build && npx playwright test`.

- [x] 3.1 Add the D8 types to `metadata.ts` (`ViewMeta`, `PageMeta.views`, nav item `view`). Verify that
      `npm run build` passes and that every existing spec, including `smoke.spec.ts` against today's runtime, passes
      unchanged.
- [x] 3.2 Navigation per design D10: links with `?view=`, tracking by page and view, active state with exact query
      parameters and `aria-current`, and the start-route redirect function. In `views.spec.ts` (mocked, both
      viewports) cover "Open a view from the navigation", "Start route with a view" and "Runtime without views".
- [x] 3.3 List template per design D10: the `view` input sent as `view`, the view picker (`All` first, current marked,
      none for an unknown name), reset of filters and page on a view change, and the empty-state text. Cover "Pick a
      view on the list", "Back to all", "Unknown view in the address", "Filter inside a view", "Switching the view
      clears filters" and "Empty view". Check that the phone layout with the picker has no horizontal scroll. Then run
      the frontend gate.

## 4. View and navigation rules (after group 1)

Files:
- `src/Karu.Model/Rules/UiRules.cs` (design D5), `src/Karu.Model/Rules/QueryRules.cs` (`Terminal.Required` filled by
  `ResolvePath`; the optional parameter message for `ReadCondition`), `src/Karu.Model/Rules/NameRules.cs` (view name
  casing, if the page casing helper lives there).
- `src/Karu.Metamodel/FilterOps.cs` (`For(FieldType, bool)`, `ForView`; design D4).
- New tests: `tests/Karu.Model.Tests/ViewRuleTests.cs`, `tests/Karu.Metamodel.Tests/FilterOpsViewTests.cs`.
- Do not edit `Codes.cs` (group 1 added the codes), `MetamodelBuilder.cs` or `FilterOpsTests.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests`,
then the backend gate.

- [x] 4.1 Add `FilterOps.For(FieldType, bool)` (with `For(FieldDef)` calling it) and `ForView` per design D4. Verify
      with `FilterOpsViewTests`: one case per type, required and optional; `in` after `ne`; bool without `in`; a
      required reference offers nothing and an optional one only `isNull`; `For(FieldDef)` results unchanged (the
      existing `FilterOpsTests` pass).
- [x] 4.2 View rules per design D5 steps 1 to 4. Write one `ViewRuleTests` case per ui-overrides scenario: "Views on
      a detail page", "View name casing", "Field not a user filter", "Misspelt view field", "Combined condition",
      "Operator not offered", "Reference compared with an id", "isNull on a required field", "Unknown enum value in a
      view" and "Parameter in a view". Add: a page without `userFilters` ("declares no userFilters"); a view on a
      user filter that fails KARU402 reports only the KARU402; a view with a KARU408 gets no value error; a view on
      the path `brand.name` listed in `userFilters` loads.
- [x] 4.3 Navigation view rules (KARU407) per design D5. Write tests for "Page and view", "Misspelt view in navigation",
      "View on a computed list page", "View of another feature's page", a view on a create page, and no report when
      the target feature's UI file has errors. Check every message for file:line and did-you-mean. Then run the
      backend gate.

## 5. Effective UI: views, navigation views, start route, `karu ui` (after group 1)

Files:
- `src/Karu.Ui/EffectiveUi.cs` (views on query list pages, navigation items with views, start route),
  `src/Karu.Ui/UiMetadata.cs` (`UiPage.Views`, `UiView`, `UiNavItem.View`), `src/Karu.Ui/ViewWhere.cs` (new).
- New tests: `tests/Karu.Ui.Tests/ViewUiTests.cs`, `tests/Karu.Cli.Tests/ViewUiCommandTests.cs`,
  `tests/Karu.Cli.Tests/fixtures/ui/catalogue-views/` (new: `catalogue-access` plus the D11 views and navigation).
- Do not edit `tests/Karu.Runtime.Tests` (group 6) or `UiCommandTests.cs` (group 1 already changed it; group 7 owns
  its sample tests).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests && dotnet test tests/Karu.Cli.Tests`, then
the backend gate.

- [x] 5.1 Add `views` to query list pages per design D8 with `ViewWhere` (explicit form, typed values). Write tests from
      code-built models plus overrides: "Product views in metadata", "No views", and "View values in metadata"
      (decimal as a string, `in` as an array, `isNull` without `value`, `not`, a date and a datetime with `Z`).
- [x] 5.2 Navigation items with `view` (view label, `view` key) and the start route with `?view=`. Write tests for
      "Draft products item", "Start on a view", an item without `view` serialising no `view` key, and the
      warehouse-style caller from "Warehouse metadata" (items of a readable page keep their views; items of an
      unreadable page are dropped). Check that `tests/Karu.Ui.Tests/golden/product-metadata.json` is unchanged.
- [x] 5.3 Write `ViewUiCommandTests`: `karu ui <catalogue-views> catalogue` prints the three views with labels and
      `where`, and navigation items with `view` (the "Views printed" scenario on the fixture); `--user` with a role
      that cannot read products prints no view items. Then run the backend gate.

## 6. Runtime `view` parameter (after groups 1 and 2)

Files:
- `src/Karu.Runtime/ApiEndpoints.cs` (the `/api/list` handler only; design D9), `src/Karu.Runtime/README.md` (the
  `view` parameter with a curl example).
- New tests: `tests/Karu.Runtime.Tests/ViewApiTests.cs`, `tests/Karu.Runtime.Tests/PostgresViewApiTests.cs`,
  `tests/Karu.Runtime.Tests/fixtures/catalogue-views/` (a copy of `catalogue-access` plus the D11 views and
  navigation, and a `Quoted` view for the parameter check).
- Do not edit existing test files or `RuntimeHost.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Runtime.Tests`,
then the backend gate.

- [x] 6.1 Read `view` per design D9 after the 404 and 403 checks and pass `ListRequest.View`. Write `ViewApiTests` on
      `catalogue-views` (signed in, Development): "Draft products", "View and user filter combined", "Filter cannot
      widen a view", "Empty view parameter", "Deleted records stay hidden in a view", and that rows still carry
      `_actions` and the `X-Karu-Model-Commit` header.
- [x] 6.2 Errors: "Unknown view", "Two views", a view on a page without views (`BrandList` is 404 already, so use a
      declared list page without views), and the access scenarios "Warehouse uses a view" and "Finance cannot read
      products" (403 before the view lookup). Check the error shape against the data-api spec.
- [x] 6.3 Write `PostgresViewApiTests` ("Draft products", one error, and "Non-ASCII text in a view" over HTTP), run
      with `KARU_TEST_POSTGRES` set. Document the `view` parameter in the runtime README and check the curl example
      against a running runtime on the fixture. Run the backend gate and confirm that no PostgreSQL test was skipped.

## 7. Sample and integration (after groups 1 to 6)

Files:
- `samples/backoffice/features/catalogue/catalogue.ui.yaml` (design D11).
- `tests/Karu.Model.Tests/PilotModelTests.cs`, `tests/Karu.Runtime.Tests/SampleUiTests.cs` and any sample-based
  assertion on navigation items, `tests/Karu.Cli.Tests/UiCommandTests.cs` (sample tests: "Views printed", "Same as the
  runtime").
- `web/e2e/smoke.spec.ts` (navigation now has six items; views end to end).
- Docs: `docs/design/pilot-model/README.md` ("Built in" column of the UI row; question 20 updated: views built, default
  sort, badges and personal views still open), `docs/design/pilot-model/features/catalogue/catalogue.ui.yaml` (view
  names and navigation as in D11), `docs/design/karu-design-plan.md` (build-status table: a row for `add-views`, and
  the `add-commands-and-state-machines` row corrected to build step 3, archived).

Test: the backend gate with `KARU_TEST_POSTGRES` set, then the frontend gate.

- [x] 7.1 Apply the D11 sample change. Verify:
      - `dotnet run --project src/Karu.Cli -- validate samples/backoffice` prints `model is valid`;
      - `dotnet run --project src/Karu.Cli -- migrations add samples/backoffice` prints `no schema changes`;
      - `PilotModelTests` asserts no diagnostics and the metamodel scenario "Sample overrides built" (three views, six
        navigation items).
- [x] 7.2 Update the sample-based backend assertions: run `grep -rn "Brands\|navigation\|Items" tests --include=*.cs`
      and review every hit on the sample. Cover the ui-metadata scenarios "Pilot navigation", "Warehouse metadata",
      "Product views in metadata", "Draft products item" and "Views printed" on the sample, and keep "Same as the
      runtime" green (`karu ui samples/backoffice --user warehouse.dev` equals the session's `/api/metadata` apart from
      `modelCommit`). Add the data-api scenario "Draft products" against the sample through `TestSupport`.
- [x] 7.3 Extend `smoke.spec.ts` against the real runtime in both viewports: the start page still shows Products, the
      navigation shows `Products`, `Draft products`, `Active products`, `Discontinued products`, `Brands` and
      `Categories`; "Views end to end" (open `Draft products`, publish the Draft product from its row, the view empties,
      `Active products` lists both); a user filter inside a view; `warehouse.dev` sees the four product items only.
- [x] 7.4 Update the docs listed above and review `git diff docs/` against the specs for accuracy: the UI row lists
      `views` and navigation `view` as built, with `visibleWhen`, `parameters` and `placement` not yet.
- [x] 7.5 Run the backend gate with `KARU_TEST_POSTGRES` set, and fail the group if any PostgreSQL test was reported
      skipped. Then run the frontend gate. Report the test counts of both.
