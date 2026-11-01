# Proposal: add-views

## Why

Build step 4 of the pilot model (docs/design/pilot-model/README.md, "Suggested build order") is views. Today a list
page shows every row of its query, and the only way to get "Draft products" or "Orders awaiting approval" is a
separate query and page per state, which ADR-0024 rejects. Users must instead add the same filter by hand every time.
The pilot needs named filter presets on one list page, reachable from the navigation (`{ page: OrderList, view:
Drafts }`), that stay inside the page's user-filter allow-list so they never widen what a user may read. Extensions
(step 5) and approvals (step 6, "awaiting approval" lists) build on this.

## What Changes

- The UI file gains exactly these keywords, the only ones this change adds to the JSON Schemas:
  - `pages.<Page>.views`: named filter presets on a list page, `views: { DraftProducts: { where: { status: Draft } } }`.
    A view has one key, `where`, an ADR-0002 condition (field, operator, value; `all`, `any`, `not`; the shorthand
    `{ field: value }` and `{ field: [values] }`).
  - The navigation item object gains `view`: `{ page: ProductList, view: DraftProducts }`.
  The condition definitions are copied into `ui.schema.json` (no `$ref` across files); a test keeps the copy equal to
  the one in `app.schema.json`. `orderBy` on a view, navigation badges, `visibleWhen`, `parameters` and `placement`
  stay out of the schema; using one is an unknown-key error.
- The validator checks views at load, with file:line errors and new codes in the 4xx (UI reference) range:
  - KARU407: a navigation `view` that names no view of the page (did-you-mean), or a page that declares no views.
  - KARU408: a view condition on a path that is not one of the page's `userFilters` (did-you-mean, listing them).
  - KARU409: an operator that the user-filter allow-list does not offer for the field (listing the offered ones),
    including any comparison of a reference field with a record id.
  - Reused: view name casing (KARU305), views on a detail page (KARU403), values that do not fit the field (KARU322),
    `{ param }` values (KARU323).
- A view only narrows what the user may already read. The list endpoint keeps its read check; a view needs no
  permission of its own.
- Data API: `GET /api/list/{feature}/{Page}?view=<View>` ANDs the view's condition with the query's `where` and the
  user's `f` filters, after the live-record rule, with every value bound as a parameter. Same results on SQLite and
  PostgreSQL. An unknown or repeated `view` is a 400 in the error shape (`unknownView`, `viewRepeated`).
- Metadata: list pages carry `views` (name, label, and the condition in its explicit form, for review). Navigation
  items carry `view`, labelled with the view's label. When the first navigation item names a view, the start route is
  `<route>?view=<View>`. `karu ui` prints the views, because it prints the same metadata.
- Renderer: a navigation item with a view opens the list with that view applied (`?view=` in the URL, sent to the list
  endpoint). A list page with views shows a view picker ("All" first). The user's own filters are sent together with
  the view, so the two combine; switching the view clears them and returns to page 1. Playwright covers it, mocked and
  against the real runtime.
- Sample: `samples/backoffice` gets the product views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts`
  on `ProductList`, and navigation items for them after `ProductList` (last group only). The sample has no orders
  feature, so there are no order views.
- No storage change: no migration, no snapshot change, no dev-database recreation. No new NuGet or npm package.

Out of scope, for later changes: a default sort per view (`orderBy`), count badges in navigation, user-saved personal
views (pilot-model question 20), `visibleWhen`, list `parameters`, `placement` hints, and views on computed list pages
(they have no `userFilters`).

## Capabilities

### New Capabilities

None. Views are UI-file keywords and extend the existing UI, metadata, data API and renderer capabilities.

### Modified Capabilities

- `ui-overrides`: the UI file accepts `views` on pages and `view` on navigation items, with the load-time checks of
  view names, fields, operators, values and navigation view references.
- `metamodel`: the UI overrides hold each list page's views (with resolved conditions) and the view of each navigation
  item.
- `data-api`: the list page endpoint accepts `view`, combines it with user filters, and returns the same rows on every
  provider.
- `ui-metadata`: list pages carry `views`; navigation items carry `view`; the start route may carry a view; `karu ui`
  prints views; the sample navigation scenarios follow the new sample.
- `web-renderer`: navigation opens a list with a view; the view picker; views combined with user filters; smoke
  coverage of views.

## Impact

- Models touched: UI only (`*.ui.yaml`: `views`, navigation `view`). The application and infrastructure models are
  unchanged.
- Design decisions relied on: ADR-0002 (structured conditions, null and case-folding rules), ADR-0007 (computed UI,
  overrides only, `karu ui`), ADR-0015 (references by name), ADR-0018 (label keys), ADR-0021 (same results on every
  dialect), ADR-0022 (soft-deleted rows never shown) and ADR-0024 (views as named filter presets on `userFilters`,
  navigation to a page and a view).
- Code: `schemas/ui.schema.json`, `Karu.Metamodel` (`Ui` view types, `FilterOps` view operators), `Karu.Model`
  (builder, `UiRules`, codes, schema messages), `Karu.Data` (`ListRequest`, `QueryResolver`), `Karu.Ui` (views and
  navigation in metadata), `Karu.Runtime` (`view` parameter), `web/` (navigation, list view picker),
  `samples/backoffice`.
- APIs: new optional `view` query parameter on `/api/list/...` with two new 400 codes; additive metadata keys
  (`views`, navigation `view`); `startRoute` may carry `?view=`.
- Docs: pilot-model README ("Built in" column, question 20), the pilot catalogue draft, the design plan build-status
  table, `src/Karu.Runtime/README.md`.
