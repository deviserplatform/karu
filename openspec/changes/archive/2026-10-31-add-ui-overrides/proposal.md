# Proposal: add-ui-overrides

## Why

Build step 2 of the pilot model (docs/design/pilot-model/README.md, "Suggested build order") is UI overrides. Today
the loader rejects every `*.ui.yaml` file, every list shows every field, a record cannot be opened or edited after
it is created, and the navigation is one fixed group per feature. The catalogue draft
(docs/design/pilot-model/features/catalogue/catalogue.ui.yaml) needs a product list on the `AllProducts` query with
chosen columns and user filters, a sectioned product detail page, and a hand-written navigation group. Step 3
(commands, buttons by state and role) and step 4 (views) build on these pages.

## What Changes

- A feature folder MAY hold `<feature>.ui.yaml` next to its application file. It is validated against a new editor
  schema `schemas/ui.schema.json` and checked against the application model (queries, entities, fields, pages).
  The error "UI overrides are not supported yet" (KARU605) is removed.
- The UI file supports exactly these keywords, the ones this change builds:
  - `pages.<Name>.template`: `list` or `detail`
  - `pages.<Name>.grid`: `query`, `columns`, `userFilters`
  - `pages.<Name>.form`: `entity`, `sections` (each with `title` and `fields`)
  - `navigation`: groups with `label` and `items`. An item is a page name, an entity name (meaning its default list
    page) or `{ page: <Page> }`.
  `views`, `actions`, `visibleWhen`, section `grid`, `readonly` and `parameters` stay out of the schema. They come
  in later changes, and using one now is an unknown-key error.
- The computed default UI gains a detail page per entity (`<Entity>Detail`, route `<feature>/<entity>/:id`). List
  rows open it.
- An override page replaces the default page of the same name, or adds a new page. A list page on a query shows the
  chosen query paths as columns (for example `brand.name`) and offers a filter bar for its `userFilters`. A detail page
  arranges its fields in sections. Fields that no section names are added in a final untitled section. The create
  form uses the same sections.
- A feature that declares `navigation` replaces its own default navigation group. Features without one keep the
  default group. Every page stays routable.
- New data API endpoints:
  - `GET /api/data/{feature}/{Entity}/{id}` reads one live record.
  - `PUT /api/data/{feature}/{Entity}/{id}` replaces one live record's values, with the same server-side field rules
    as create. It works on SQLite and PostgreSQL.
  - `GET /api/list/{feature}/{Page}` runs a list page's query with paging, sort and user filters
    (`f=<path>:<op>:<value>`). Filters are allowed only on the page's `userFilters`, enforced on the server, and give
    the same results on every provider.
- Renderer: a new `detail` template (load, edit, save with PUT, server errors placed on fields), sections on create
  and detail forms, rows that open the detail page, query paths as list columns, and a filter bar.
- CLI: `karu ui <folder> [feature]` prints the effective UI as JSON (ADR-0007: reviewers can see every screen).
- The sample `samples/backoffice` gets `features/catalogue/catalogue.ui.yaml`, the catalogue draft without `views`
  and `actions`.
- No storage change: no migration, no snapshot change, no dev-database recreation.

Out of scope, for later changes: views and navigation entries that use them (build step 4); `actions` hints and
buttons by state and role (step 3); `children` and children grids; related lists of reverse references;
`visibleWhen`; list page `parameters`; optimistic concurrency on update; delete.

## Capabilities

### New Capabilities

- `ui-overrides`: the feature UI file (`*.ui.yaml`): its keywords, schema and the load-time checks of every
  reference it makes into the application model.

### Modified Capabilities

- `model-loading`: feature folder layout accepts `<feature>.ui.yaml`; the "UI model files not yet supported"
  requirement is removed; UI files are schema-validated like the other kinds.
- `metamodel`: UI overrides are built next to the application metamodel, and the application model does not
  reference them.
- `ui-metadata`: default detail pages, list rows that open the detail page, sections on form pages, how override pages
  and navigation combine with the defaults, query list pages with filters, and the `karu ui` command.
- `data-api`: read and update one record; the list-page endpoint with user filters.
- `web-renderer`: detail template, sections, row navigation, query columns, filter bar.

## Impact

- Design decisions relied on: ADR-0007 (computed default UI, overrides only, effective-UI CLI command; this change
  settles its open point on navigation), ADR-0024 (navigation targets and entity names in navigation; userFilters as
  the allow-list that views will later use; buttons stay derived), ADR-0001 (one file per layer per feature), ADR-0002
  (operators for user filters), ADR-0003 (filters go through the query-compiler interface), ADR-0008 (no CSS classes in
  the UI model), ADR-0011 (editor schemas are the validator's schemas), ADR-0015 (references by name,
  `Feature.Element`), ADR-0018 (label keys), ADR-0021 (both dialect providers), ADR-0022 (only live records are read
  or updated).
- Models touched: **UI model** (new: `*.ui.yaml` and its schema). The **application model** is read, not changed: no
  new app keywords, and the app model never references the UI. **Infrastructure model**: not touched.
- Code: `Karu.Metamodel` (UI override definitions), `Karu.Model` (loader, UI schema, UI rules, builder), `Karu.Data`
  (get by id, update, user filters), `Karu.Data.Sqlite` and `Karu.Data.PostgreSql` (UPDATE statements),
  `Karu.Ui` (effective UI), `Karu.Runtime` (endpoints), `Karu.Cli` (`ui` command), `web/` (templates).
- APIs: new endpoints above. `GET /api/metadata` gains default detail pages and the page keys `sections`,
  `detailPage`, `listPage` and `filters`. Existing keys are unchanged, so current clients keep working.
- Dependencies: none added (no NuGet or npm package).
- Diagnostics: KARU605 is retired. New codes KARU401 to KARU405 are added for UI rules, and KARU505 now also covers
  page names.
