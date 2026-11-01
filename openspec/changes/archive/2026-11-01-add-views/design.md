# Design: add-views

## Context

See proposal.md for the motivation. What exists today (archived changes up to add-commands-and-state-machines):

- `schemas/ui.schema.json` has `pages` (`template`, `grid`, `form`), `navigation` (items are a name or `{ page }`,
  typed `["string", "object"]` without oneOf) and `actions`. The ADR-0002 condition definitions (`condition`, `all`,
  `any`, `not`, `compare`, `inList`, `isNull`, `shorthand`, `scalar`, `param`, `path`) live only in
  `app.schema.json`; the embedded loader resolves no `$ref` across files.
- `UiRules` (src/Karu.Model/Rules/UiRules.cs) checks pages, grids (`userFilters` resolve through
  `QueryRules.ResolvePath`), forms and navigation items, skipping a feature whose application or UI file has errors.
  `QueryRules.ReadCondition` reads and type-checks ADR-0002 conditions (KARU320–323); its `Terminal` has the field type
  and enum values, not `required`.
- `MetamodelBuilder.BuildFeatureUi` builds `PageDef`, `GridDef`, `NavGroupDef` and `NavItemDef(Feature, Page)` into
  `UiOverrides` (Karu.Metamodel.Ui, kept apart from `AppModel` by `LayerBoundaryTests`).
- `FilterOps.For(FieldDef)` (Karu.Metamodel) is the user-filter operator table that both the metadata (`ops`) and the
  query engine (`UserFilters.Parse`) read.
- `QueryResolver.NamedQuery` builds `Live(entity, All(where, f1, f2, ...))` and resolves conditions through
  `Condition(...)`, which already joins reference paths, escapes LIKE patterns and applies the ADR-0002 dialect rules.
- `GET /api/list/{feature}/{page}` (ApiEndpoints.cs) finds the page's grid, checks read permission, builds a
  `ListRequest` with `Filters` and `AllowedFilters`, and adds `_actions` per row.
- `EffectiveUi` serves pages, navigation (`UiNavItem(Label, Page)`) and a start route from the first item. The
  renderer builds routes from pages, links navigation items by page route (`track i.page`), and the list template
  sends sort, paging and `f` filters. `withComponentInputBinding()` is on.
- Tests that rely on `views` and navigation `view` being unknown keys: `tests/Karu.Model.Tests/UiLoadingTests.cs`
  (fixtures `ui-page-views`, `ui-nav-view`), `tests/Karu.Model.Tests/UiRuleTests.cs` (`views: {}`), and
  `tests/Karu.Cli.Tests/UiCommandTests.cs` with `fixtures/ui/schema-error`.

Constraints: no new packages (AGENTS.md). The application model is untouched; views are UI-model only. No loops or
branching in YAML: a view is a structured condition, as ADR-0002 and ADR-0024 allow.

## Goals / Non-Goals

**Goals:**
- One condition per view, checked at load against the page's `userFilters`, so the allow-list that protects user
  filters also bounds views. The runtime applies the stored condition and never parses a view from the request.
- The metadata contract (D8) is pinned so the renderer group runs in wave 1 against mocks, compatible with today's
  runtime.
- Every wave stays green; the sample gets its views only in the last group.

**Non-Goals:**
- Default sort per view (`orderBy`), count badges, personal views (pilot-model question 20), `visibleWhen`,
  `parameters`, `placement`.
- Views on computed list pages (they have no `userFilters` and use `/api/data`, not `/api/list`).
- A view `label:` override. The label comes from the name (ADR-0018 key); an override keyword can come with
  localisation.
- Views on `/api/query` or lookups.

## Decisions

### D1. Metamodel types (Karu.Metamodel.Ui)

- `ViewDef(string Name, ConditionDef Where)`. `ConditionDef` is an application metamodel type, so the dependency
  points from UI to application, which the layer rule allows.
- `PageDef.Views: IReadOnlyList<ViewDef>` (init, default `[]`, declaration order) and `PageDef.FindView(name)`.
- `NavItemDef.View: string?` (init, default null). The positional constructors stay, so every existing caller and test
  compiles unchanged.

### D2. Schema keywords (exactly these)

`schemas/ui.schema.json`:
- Page: `views`, `type: object`, `minProperties: 1`, `additionalProperties` → `{ properties: { where:
  #/definitions/condition }, required: [where], additionalProperties: false }`. View names are not constrained by
  the schema; their casing is a C# check (KARU305), as for page names, so a wrong name reads as a naming error, not an
  unknown key.
- `definitions.navItem.properties.view`: `type: string`, pattern `^[A-Z][A-Za-z0-9]*$`. `page` stays required.
- `definitions`: copies of `condition`, `all`, `any`, `not`, `compare`, `inList`, `isNull`, `shorthand`, `scalar` and
  `param` from `app.schema.json`, verbatim (`path` already exists with the same body). The new test
  `SchemaDefinitionsTests` fails when any of these differs between the two files, so the copy cannot drift. Rejected:
  a third shared schema file (`SchemaKeywordTests` pins five files, and the loader resolves no external `$ref`).
- `SchemaCheck`: the type message of a navigation item becomes `a page or entity name, or { page: <Page>, view:
  <View> }`.

Unknown-key tests pin what stays out: view `orderBy`, navigation item `badge`, page `parameters`, section
`visibleWhen` (already), hint `placement` (already). The fixtures and tests listed in Context switch from `views` /
`view` to these keys in group 1.

### D3. Diagnostic codes

Free numbers were checked against `Codes.cs` (4xx ends at KARU406). Group 1 adds the constants with doc comments so
the rule group owns only `UiRules.cs`.

| Code | Name | Meaning |
| --- | --- | --- |
| KARU407 | UiViewUnresolved | a navigation `view` that its page does not declare (did-you-mean, listing the views), or on a page that declares no views (computed, create or list page without `views`) |
| KARU408 | UiViewField | a view condition path that is not one of the page's `userFilters` (did-you-mean, listing them; "declares no userFilters" when empty) |
| KARU409 | UiViewOperator | an operator that `FilterOps.ForView` does not offer for the field (listing the offered ones); a reference compared with a value (ids are not written in YAML; suggest a `userFilters` path of the referenced entity such as `brand.name`) |

Reused: KARU305 for view name casing (message "view names are PascalCase, e.g. `DraftProducts`"); KARU403 for
`views` on a detail page (at the `views` key); KARU322 for values; KARU323 for `{ param }`, with the message
"views take no parameters; write a value instead" (an optional message argument to `ReadCondition`, default the
current query text).

### D4. View operators (`FilterOps.ForView`)

`Karu.Metamodel/FilterOps.cs` gains `For(FieldType, bool required)` (the existing `For(FieldDef)` calls it) and
`ForView(FieldType, bool required)`, derived from it so the two tables cannot drift:
- `For` plus `in` when `eq` is offered, except for bool (string, enum, int, decimal, date, datetime get `in`);
- reference: `isNull` only, and only when optional (`For` offers `eq` on an id, which a view cannot write);
- order: the `For` order with `in` after `ne`, `isNull` last.

`in` is allowed because it is `any` of `eq` items, which the allow-list already permits; `all`, `any` and `not`
combine allowed comparisons and never reach a field outside `userFilters`. The runtime needs no view check: views are
fixed at load. Rejected: the full ADR-0002 operator set (it would let a view use `lt` on text or `contains` on an
enum, which no user filter can, and break the "views only narrow what users can filter" reading of ADR-0024).

### D5. View rules in `UiRules`

Per list page, after `CheckGrid`, only when the grid's query and source resolved:
1. View names: KARU305 for each key that is not PascalCase (also for detail pages, before the shape check, like page
   names).
2. `views` on a detail page: KARU403 at the `views` key, and its views are not checked further.
3. For each view, a walk of the YAML condition (compare form, shorthand keys, `all`, `any`, `not`):
   - the path must equal a `userFilters` item whose path resolved (KARU408; did-you-mean over the user filters);
     a user filter that itself failed (KARU402) makes its views skip, so one mistake does not cascade;
   - the operator (`op`, or `eq`/`in` for the shorthand) must be in `FilterOps.ForView(type, required)` (KARU409, at
     the `op` value or at the shorthand key).
   `QueryRules.Terminal` gains an optional `Required` (default false) that `ResolvePath` fills from the field's
   `required`, so the rule knows whether `isNull` is offered.
4. Only when step 3 found nothing: `QueryRules.ReadCondition` with a resolver over the source entity checks the
   values (KARU322, KARU323). A view with errors never reaches the builder.

Navigation: `CheckNavItem` receives the item map. When `{ page }` resolves to a page and the item has `view`, the view
must be declared on that page (declared list page with `views`), else KARU407 at the view name. Pages of another
feature resolve through that feature's UI file; when that file has errors, nothing is reported (the existing
`UiValid` rule).

The whole UI file keeps the existing guard: a feature whose application or UI file has any earlier error gets no
reference checks.

### D6. Builder

`BuildFeatureUi` reads `views` of list pages: for each entry, `ViewDef(name, Condition(source, where, ctx,
entities))`, using the existing `Condition` helper (`ReadCondition` with diagnostics null, which throws on anything
unvalidated) on the grid query's source entity. Shorthand becomes `CondCompare(path, Eq|In, value)`, several keys a
`CondAll`. `NavItem` sets `View` from the item map.

### D7. Query engine

- `ListRequest.View: ConditionDef?` (init, default null). Only `NamedQuery` reads it.
- `NamedQuery`: `Live(entity, All(where, view, f1, f2, ...))`, with the view resolved through the same
  `Condition(...)` as `where`. The live rule stays first; the view and the filters only narrow.
- Golden SQL per dialect, `product_view_query.{sqlite,postgresql}.sql`, for a code-built view
  `All(status In [Draft, Active], Not(name contains "x"), brand.name startsWith "Lu")` plus `f=sku:startsWith:tv`;
  the test asserts that no view or filter literal (including `'; DROP TABLE x; --`) appears in the SQL text.

Cross-dialect parity hazards, each with a test on both providers in `ViewQueryTests` (same code-built model, data and
expectations, run with `KARU_TEST_POSTGRES` set):

| Hazard | Test |
| --- | --- |
| ASCII-only case folding | view `name contains ALE` on `Ålesund`/`alesund` → only `alesund` |
| Null under `not` / `ne` | `not { grade: B }` and `grade ne B` over A, B and null → only A |
| `in` on enum and `isNull` on an optional reference | `status in [Draft, Active]`; `brand isNull` |
| Reference path in a view | `brand.name startsWith Lu` with a product without brand → excluded on both |
| Decimal compare | `price ge 1299.00` over 1299.00 and 1298.99 |
| View plus filter plus sort | view, `f` and `sort=name&dir=desc` together; same order on both |
| Soft-deleted rows | a deleted row that matches the view is not returned or counted |

### D8. Metadata contract (pinned for the renderer group)

All keys optional; today's renderer ignores them and today's runtime omits them.

```jsonc
// UiPage, list pages that declare views (declaration order)
"views": [
  { "name": "DraftProducts",
    "label": { "key": "catalogue.pages.ProductList.views.DraftProducts", "text": "Draft products" },
    "where": { "field": "status", "op": "eq", "value": "Draft" } }
]
// UiNavItem
{ "label": { "key": "catalogue.pages.ProductList.views.DraftProducts", "text": "Draft products" },
  "page": "ProductList", "view": "DraftProducts" }
// envelope, when the first navigation item names a view
"startRoute": "catalogue/product?view=DraftProducts"
```

- `where` is explicit: `{ field, op, value }` (op names as in ADR-0002; `value` omitted for `isNull`, an array for
  `in`), `{ "all": [...] }`, `{ "any": [...] }`, `{ "not": {...} }`. Values: text and enum as strings, int as a
  number, decimal as an invariant string (metadata decimals are strings), bool, date `yyyy-MM-dd`, datetime ISO 8601
  UTC with `Z`. `src/Karu.Ui/ViewWhere.cs` builds it as a `JsonObject`; it is for review (`karu ui`) and future use,
  and the renderer does not interpret it.
- Label text is `Naming.LabelText(view name)`; the key is `<feature>.pages.<Page>.views.<View>`.
- `UiPage.Views` is null when the page has none. `UiNavItem` gains `View` (null → omitted).
- The per-user rules are unchanged: a nav item whose page the caller cannot see is dropped, with its view.
- `karu ui` needs no code change: it prints the same `UiMetadata`.

Rejected: serving only view names (reviewers of `karu ui` could not see what a view filters), and letting the
renderer translate views into `f` parameters (cannot express `any`/`not`, and would make the view a client-side
convention instead of a server-side allow-listed condition).

### D9. Runtime `view` parameter

In the `/api/list` handler, after the 404 page check and the 403 read check (so a caller without read cannot probe
view names), before the query runs:
- more than one `view` value → 400 `[{ field: "view", code: "viewRepeated", message: "Give at most one view; this
  request names 2." }]`;
- an empty value → no view;
- a name the `PageDef` does not declare → 400 `[{ field: "view", code: "unknownView", message: "Unknown view 'Drafts'
  of list page 'catalogue/ProductList'. Views: DraftProducts, ActiveProducts, DiscontinuedProducts." }]`, or
  "List page 'catalogue/BrandList' declares no views." when it has none;
- otherwise `ListRequest.View = view.Where`. `_actions` and the response shape are unchanged.

Rejected: 404 for an unknown view (the page exists; a bad parameter is a 400, as for `f`).

### D10. Renderer

- `core/metadata.ts`: `ViewMeta { name; label; where }`, `PageMeta.views?`, nav items `{ label; page; view? }`. One
  group (3) adds all of them.
- Navigation (`app.ts`): `track` by page and view; `[routerLink]` the page route with `[queryParams]` `{ view }` when
  the item has one; `routerLinkActive` with `{ paths: 'subset', queryParams: 'exact', matrixParams: 'ignored',
  fragment: 'ignored' }` and `ariaCurrentWhenActive="page"`, so `Products` is not current while a view is shown and
  stays current on a product's detail page.
- Start route (`registry.ts`): the `''` route redirects with a redirect function returning
  `router.parseUrl('/' + meta.startRoute)`, so `?view=` survives (a plain string redirect is not relied on).
- List template: a `view` input bound from the query parameter (component input binding). `params()` adds `view`.
  `filters` and `pageNo` reset when the page or the view changes (`linkedSignal`). A view picker (`<nav
  aria-label="Views" data-testid="view-picker">`, links `view-all` and `view-<Name>`, `aria-current="page"` on the
  shown one, none when the URL names an unknown view) appears when `views` is non-empty. The empty state says
  "No records match the filters." when a view or a filter is applied. A 400 `unknownView` shows in the existing
  `list-errors` area.
- Tests: `web/e2e/views.spec.ts` (new), mocked through `fixtures.ts` (a `views` metadata option, and a list mock that
  filters by a small view table and answers 400 `unknownView`). Both viewport projects; the phone layout must not
  scroll horizontally with the picker.

### D11. Sample (last group)

```yaml
pages:
  ProductList:
    template: list
    grid:
      query: AllProducts
      columns: [sku, name, brand.name, category.name, price, status]
      userFilters: [sku, name, brand, category, status]
    views:
      DraftProducts:        { where: { status: Draft } }
      ActiveProducts:       { where: { status: Active } }
      DiscontinuedProducts: { where: { status: Discontinued } }
navigation:
  - label: Catalogue
    items:
      - ProductList
      - { page: ProductList, view: DraftProducts }
      - { page: ProductList, view: ActiveProducts }
      - { page: ProductList, view: DiscontinuedProducts }
      - Brand
      - Category
```

- `ProductList` stays the first item, so the start route stays `catalogue/product` and the existing "Start page"
  scenario holds; views follow in lifecycle order.
- Names say what they list (`Draft products`), because a navigation item shows the view's label alone. The pilot draft
  (`docs/design/pilot-model/features/catalogue/catalogue.ui.yaml`) is aligned to these names; the orders and returns
  drafts keep theirs (`Drafts`, `AwaitingApproval`), which read well under an "Orders" group.
- The sample has no orders feature, so it gets no order views; those come with the orders slice.
- No storage change: `karu migrations add` must report no changes.

## Risks / Trade-offs

- [The condition definitions now exist in two schema files] → `SchemaDefinitionsTests` fails on any difference.
- [A view on a user filter that a later edit removes from `userFilters`] → It is a load error (KARU408), so it cannot
  ship; the message names the missing filter.
- [Navigation labels of views can be ambiguous ("Active")] → The sample uses descriptive names; a `label:` override is
  a later keyword.
- [A view plus a user filter on the same field can return nothing (Draft view, `status eq Active`)] → Intended: views
  and filters only narrow; the spec pins it.
- [`?view=` in the URL is user-editable] → The server accepts only declared views of the page and the caller still
  needs read permission; an unknown name is a 400.
- [Tests that expected `views` to be an unknown key] → Group 1 rewrites them to `parameters` / `badge` / `orderBy`
  in the same commit (files listed in Context).
- [Sample-based navigation assertions change (six items)] → Only group 7 changes the sample, and it owns
  `smoke.spec.ts`, `SampleUiTests`, `PilotModelTests` and the CLI sample tests.

## Migration Plan

- No database or snapshot change: no migration, no dev-database recreation.
- Models without views behave exactly as before; the metadata only gains optional keys.
- Rollback: revert the change. No stored data depends on it.

## Open Questions

- Whether a view should later get its own `label:` and `orderBy` (pilot-model question 20). Both are additive keys on
  the view object and change nothing decided here.
