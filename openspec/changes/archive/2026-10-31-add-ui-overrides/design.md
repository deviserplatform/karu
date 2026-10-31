# Design: add-ui-overrides

## Context

See proposal.md for why. Current state that shapes the approach:

- `ModelLoader` (src/Karu.Model/ModelLoader.cs) rejects any `*.ui.yaml` with KARU605. `SchemaCheck` loads three
  embedded schemas (manifest, app, datasources) from `schemas/`, and `SchemaKeywordTests` expects exactly three files.
- `DefaultUi.Compute(AppModel)` (src/Karu.Ui/DefaultUi.cs) computes `<Entity>List` and `<Entity>Create` per entity and
  one navigation group per feature. The runtime serialises it once at start (`ApiEndpoints.Map(..., metadataJson)`).
- `RecordService` (src/Karu.Data/Records/RecordService.cs) lists, creates, runs named queries and lookups. A private
  `Get(connection, entity, id)` already reads one live record through `QueryResolver.ById`. `IWriteBuilder` has only
  `Insert`, implemented by `SqliteWriteBuilder` and `PostgreSqlWriteBuilder` (hand-built SQL with every value as a
  parameter and identifiers from the metamodel).
- `QueryResolver.NamedQuery` resolves a `QueryDef` plus `ListRequest(page, size, sort, dir)`. It has no user filters.
  Its private `Condition(ConditionDef, scope, values)` already turns ADR-0002 conditions into resolved conditions,
  including LIKE escaping and storage conversion.
- The renderer (web/src/app) has `list` and `form` templates. `TEMPLATES` maps names to components, routes are built
  from `meta.pages` in order, and `renderer.spec.ts` runs mock-only cases through `fixtures.ts`. `smoke.spec.ts` runs
  against the real runtime over a migrated copy of `samples/backoffice`.
- The angular-renderer spike validated the filter bar, the server-side filter allow-list, and detail-as-form
  (spikes/angular-renderer/FINDINGS.md, Q2 and surprise 3). Its `list-template.ts` and `stub/model.mjs` are reference
  only.

## Goals / Non-Goals

**Goals:**
- Load, validate and resolve `<feature>.ui.yaml` with exactly the keywords listed in the proposal.
- One function computes the effective UI (defaults merged with overrides). The runtime metadata and `karu ui` both
  use it (ADR-0007).
- Records can be opened and edited. List pages on queries have server-enforced user filters with the same results
  on SQLite and PostgreSQL.
- Every wave of the apply phase stays green, and the sample switches to a UI file only in the last group.

**Non-Goals:**
- Views, `actions` hints, buttons by state and role, permissions and identity (steps 3 and 4).
- `children`, children grids, related lists, `visibleWhen`, `readonly` sections, list `parameters`.
- Delete, restore, optimistic concurrency (ETag / version column), partial update (PATCH).
- Filters on `/api/query` (it keeps ignoring unknown parameters), `in` and OR across filters.
- Choosing which fields a list or form hides beyond `columns` (no `hidden` keyword).

## Decisions

### D1. UI override definitions live in `Karu.Metamodel.Ui`, apart from `AppModel`

New records in `src/Karu.Metamodel/Ui/`:

- `UiOverrides(IReadOnlyList<FeatureUi> Features)`, with `Empty` and `For(featureFolder)`.
- `FeatureUi(string Feature, IReadOnlyList<PageDef> Pages, IReadOnlyList<NavGroupDef>? Navigation)`. Null means
  the feature declares no navigation.
- `PageDef(string Name, string Feature, PageTemplate Template, GridDef? Grid, FormDef? Form)`, with
  `enum PageTemplate { List, Detail }`.
- `GridDef(string Query, IReadOnlyList<string> Columns, IReadOnlyList<string> UserFilters)`. `Query` is the
  qualified name `Catalogue.AllProducts`. `Columns` is already defaulted to the query's select when omitted.
- `FormDef(string Entity, IReadOnlyList<SectionDef> Sections)`, where `Entity` is qualified, and
  `SectionDef(string Title, IReadOnlyList<string> Fields)`.
- `NavGroupDef(string Label, IReadOnlyList<NavItemDef> Items)` and `NavItemDef(string Feature, string Page)`. An item
  is resolved to a page name. An entity item becomes `<Entity>List` of the entity's feature.

References are qualified names (strings), as in `QueryDef.From`, so no object cycles. `BuildResult` gains an
init-only `UiOverrides Ui { get; init; } = UiOverrides.Empty`. The positional constructor stays, so existing callers
compile unchanged.

The layer rule is enforced by a reflection test in `Karu.Metamodel.Tests`. No public property, constructor parameter
or method parameter or return type of a type in namespace `Karu.Metamodel` (outside `.Ui`) may use a type from
`Karu.Metamodel.Ui`.

Alternatives: put the definitions in `Karu.Ui`. That was rejected because `Karu.Model` would then reference the
computation layer, while infrastructure definitions (`DataSourceDef`) already live in the metamodel. Fold pages into
`AppModel`: rejected, it breaks the rule that the application model never references the UI model.

### D2. Loading: `<feature>.ui.yaml` and a fourth schema

- `ModelLoader` reads `features/<name>/<name>.ui.yaml` when present and validates it with schema key `ui`.
  `LoadedFeature` gains an init property `YamlFile? Ui`. Other `*.ui.yaml` names fall into the existing stray-file
  warning (KARU604), with the message "holds <name>.app.yaml and <name>.ui.yaml only". KARU605 is deleted from
  `Codes.cs` and left as a "retired" comment, never reused.
- `SchemaCheck` adds `public const string Ui = "ui"` and loads `ui.schema.json`. `SchemaKeywordTests` expects 4 files,
  and the embedded-equals-file test covers `ui`.
- `schemas/ui.schema.json` (draft-07, keywords limited per the model-loading spec) contains only:
  - top-level `pages` and `navigation`
  - page: `template` (enum list, detail), `grid` (`query`, `columns`, `userFilters`; `required: [query]`),
    `form` (`entity`, `sections`; `required: [entity]`); `required: [template]`
  - section: `title`, `fields` (`minItems: 1`); both required
  - `columns`, `userFilters` and `fields`: `uniqueItems: true`
  - navigation group: `label`, `items` (`minItems: 1`); both required
  - Everything else: `additionalProperties: false`.
- A navigation item is a string or `{ page }`, written without `oneOf`. The schema is
  `{ "type": ["string", "object"], "pattern": "<Name or Feature.Name>", "properties": { "page": ... }, "required": ["page"], "additionalProperties": false }`.
  `pattern` applies only to strings, and `properties`/`required` only to objects. This avoids the poor oneOf errors
  (see the Karu notes on `SchemaCheck` branch scoring). Group 1 tests the messages for an object with `view` and for
  a number item.
- Page names are casing-checked in C# (KARU305, PascalCase), as entity and query names are. The schema uses
  `additionalProperties` for the page map, not `patternProperties`.

### D3. UI reference rules (`src/Karu.Model/Rules/UiRules.cs`)

They run from `ModelRules.Apply` after the application rules. They use the same symbol table, the query-path
resolver from `QueryRules` (its private `ResolvePath`; group 5 makes a shared helper) and the existing did-you-mean
helper. Order per page: shape first (KARU403). When the shape fails, the page's other checks are skipped. A feature
whose application file or UI file has any error gets no UI reference checks. A reference into another feature whose
application file has errors is not reported either.

| Code | Name | Meaning |
| --- | --- | --- |
| KARU401 | `UiReferenceUnresolved` | `grid.query`, `form.entity` or a navigation item names nothing, or the wrong kind (entity for a query) |
| KARU402 | `UiFieldUnresolved` | a column not in the query's select, a user filter path or a section field that does not resolve, or `id`/`deletedAt` used as one |
| KARU403 | `UiPageShape` | list page without `grid` or with `form`; detail page without `form` or with `grid`; a detail page as a navigation item |
| KARU404 | `UiPageName` | detail page not named `<Entity>Detail` or on another feature's entity; `<Entity>Create` declared; `<Entity>List` on a query from another entity |
| KARU405 | `UiFieldTwice` | a field in two sections of one page |
| KARU505 | `DuplicateElementName` (widened) | a page named like an entity or query of its feature |

Bare navigation names are resolved in this order: declared page of the feature, computed page name
(`<Entity>List`), entity. A name cannot be both a page and an entity of one feature (KARU505), so the order never
changes a result.

### D4. Effective UI: `EffectiveUi.Compute(AppModel, UiOverrides)` in `Karu.Ui`

- `DefaultUi.Compute(model)` stays as `EffectiveUi.Compute(model, UiOverrides.Empty)`, so existing tests compile.
  `EffectiveUi.ComputeFeature(model, ui, feature)` returns the same shape restricted to one feature's pages and
  navigation, for `karu ui <folder> <feature>`.
- Page order in metadata: per feature in manifest order, per entity `List`, `Create`, `Detail`, then the feature's
  added pages in UI-file order. Because `Create` comes before `Detail`, the router matches `.../new` before `.../:id`.
- Computed detail page: name `<Entity>Detail`, title = the entity label (`Product`), key
  `<feature>.pages.<Entity>Detail`, `listPage` = `<Entity>List`, fields = the create fields, one untitled section.
- Override page by name: it keeps route and title, and gets `isDefault: false`. A new page gets route
  `<feature>/<kebab(name)>` and title `Naming` words of the name.
- List page on a query: `query`, `dataEndpoint` `/api/list/<feature>/<Page>`, `defaultSort` null, `columns` mapped
  from each path's last field with `Sortable = true`, the path label rule from the spec, `actions` = the create action
  of the source entity (opening the source entity's `<Entity>Create`), `detailPage` = the source entity's
  `<Entity>Detail`, and `filters` from `userFilters`.
- Sections: declared sections, plus a trailing untitled section with the remaining declared fields in declaration
  order (left out when empty). `fields` keeps the flat list in section order. The create page copies the detail
  page's sections.
- Navigation: per feature, the declared groups (label key `<feature>.navigation.<n>`) or the default group. Items use
  the target page's title. The start route is the first item's route, or `""` when there are no pages.
- New metadata members (all optional, `WhenWritingNull`). `UiPage` gets `Query`, `DetailPage`, `ListPage`,
  `Sections` (`UiSection(UiLabel? Title, IReadOnlyList<string> Fields)`) and `Filters` (`UiField` list). `UiField`
  gets `Ops`. Existing keys keep their meaning, so a wave-1 renderer and the current e2e tests keep working.
- `tests/Karu.Ui.Tests/golden/product-metadata.json` is regenerated (detail pages, sections, `detailPage`).

### D5. Filter operators by type live in `Karu.Metamodel/FilterOps.cs`

`FilterOps.For(FieldDef)` returns the ordered op names from the ui-metadata spec. The effective UI uses it for
`ops`, and the query engine uses it to enforce them, so the two cannot drift. Group 3 owns it, and group 6 consumes
it.

### D6. Read and update records

- `RecordService.Get(EntityDef, long id)` is the public wrapper of the existing private `Get`. It returns null when no
  live record exists.
- `RecordService.Update(EntityDef, long id, JsonElement body)` returns `UpdateResult(Record? Record,
  IReadOnlyList<FieldError> Errors, bool NotFound)`. Flow, in one transaction:
  1. `FieldRules.Validate` (the create rules, which already reject unknown fields, `id` and `deletedAt`).
  2. A live-existence check with `QueryResolver.Exists(entity, id)`. When missing, return NotFound.
  3. Reference checks, as create does.
  4. `Writes.Update(entity, id, values)`. Every declared field is written, and a field left out is null.
  5. Zero rows affected means NotFound. A unique violation goes through `Errors.TryMapUnique`, then commit and read
     back.
  Errors are sorted in field order, as create does.
- `IWriteBuilder.Update(EntityDef, long id, IReadOnlyDictionary<string, object?> values)` produces
  `UPDATE "<table>" SET "<col>" = @p0, ... WHERE "id" = @id AND "deleted_at" IS NULL`, with identifiers from the
  metamodel and every value a parameter. It is implemented in both providers, with golden SQL files
  `update_product.sqlite.sql` and `update_product.postgresql.sql`.
- Unique among other live records needs no extra query: the partial unique index already ignores the row itself and
  deleted rows.
- Last write wins. There is no concurrency token (non-goal), noted as a risk.

### D7. User filters in the query engine

- `ListRequest` gains init-only `Filters` (`IReadOnlyList<string>`, raw `f` values, default empty) and
  `AllowedFilters` (`IReadOnlyList<string>?`, default null). Null means the caller offers no filters, so any `f` is a
  400 `filterNotAllowed`. `RecordService.Query` passes the request through unchanged, so `RecordService.cs` is not
  touched by this group.
- `src/Karu.Data/Query/UserFilters.cs` parses each raw filter:
  - Split at the first two `:`; fewer parts gives `filterSyntax`.
  - Check the path against `AllowedFilters` (`filterNotAllowed`, listing them) and the op against
    `FilterOps.For(terminal field)` (`filterOp`, listing them).
  - Read the value by type (`filterValue`):
    - string: as is
    - enum: a declared value
    - int: invariant integer
    - decimal: invariant `-?digits[.digits]`
    - date: `yyyy-MM-dd`
    - datetime: ISO 8601 with `Z` or an offset, converted to UTC
    - bool: `true`/`false`
    - ref: a positive integer id
    - `isNull`: `true`/`false`
  - The result is a `CondCompare`, so the existing `Condition(...)` path does the storage conversion and LIKE escaping
    unchanged.
- `NamedQuery` ANDs the filters after the query's `where`: `Live(entity, All(where, f1, f2, ...))`. The live-row
  filter stays first, and filters cannot widen `where`.
- A reference `eq` compares the foreign-key column with the id. Group 3 checks that `Condition` supports `eq` on a
  reference path ending in a reference field (load-time rules only allow `isNull` there for queries), and adds the case
  in the resolver if needed.
- Parity hazards, each with a test on both providers, run with `KARU_TEST_POSTGRES` set:
  1. ASCII-only case folding for `contains`/`startsWith`. Test with `Ålesund`/`alesund`; PostgreSQL already uses
     `translate(...)`.
  2. `isNull` on an optional reference and an optional text field.
  3. Decimal compare on SQLite REAL vs PostgreSQL numeric. Test `price:ge:1299.00` with values 1299.00 and 1298.99.
  4. Datetime compare when the stored text has fractional seconds on SQLite (data-access spike: `datetime()` drops the
     fraction). Compare through the value converter's storage form, never through SQL date functions. Test
     `ge` with `2026-10-01T09:00:00Z` against a row at `09:00:00.500`.
  5. Combined with `sort`: NULL ordering is already fixed in the compilers. One test filters and sorts on a nullable
     reference.
  A golden SQL test per dialect pins a filtered query and asserts that no filter literal appears in the SQL text.

### D8. Runtime endpoints

- `ApiEndpoints.Map(app, model, ui, metadataJson)` adds:
  - `GET` and `PUT /api/data/{feature}/{entity}/{id}`. A non-numeric or non-positive id gives 404 in the error shape;
    a malformed body on PUT gives 400.
  - `GET /api/list/{feature}/{page}`. It finds the `PageDef` with a grid in `ui.For(feature)`, else 404 "Unknown list
    page 'catalogue/BrandList'". It builds `ListRequest` with `Filters` = all `f` values and `AllowedFilters` =
    `grid.UserFilters`, then calls `RecordService.Query`.
- `RuntimeHost` computes metadata with `EffectiveUi.Compute(model, build.Ui)` and passes `build.Ui` to the endpoints.
- `/api/query` is unchanged and still ignores `f`.

### D9. CLI `karu ui <folder> [feature]`

The model is built as `validate` builds it. On errors it prints the diagnostics and the summary, and exits 1. An
unlisted feature prints `unknown feature '<name>'` and exits 2. Otherwise it prints `UiMetadata` serialised with
`UiMetadata.JsonOptions` plus `WriteIndented`, where `modelCommit` is `""`. The usage text gains the line. The test
compares the CLI JSON with the runtime's `/api/metadata` as parsed JSON, ignoring `modelCommit`.

### D10. Renderer

- `core/metadata.ts` gets every new key: `sections`, `detailPage`, `listPage`, `query`, `filters`, `ops`. Group 4
  adds them all, so group 7 only consumes them.
- The form controls and validators move from `form-template.ts` into a shared `form-fields.ts` (component plus
  `buildForm(fields)`). The create form and the new `detail-template.ts` render sections through it. A page without
  `sections` renders its `fields` as one untitled section, which keeps wave-1 compatibility with today's runtime.
- Detail flow:
  - `GET <dataEndpoint>/<id>`, then patch the form. A reference control gets `{ id, display }`.
  - `PUT` every field; references post the id and decimals post their string.
  - 200: patch with the stored record and show "Saved".
  - 422: errors go on fields, exactly as on create.
  - 404: "not found" plus a link to `listPage`.
- List rows: when `detailPage` is set, the table row and the phone card become activatable (click, Enter) and
  navigate to the detail route with `:id` replaced.
- Filter bar (group 7): ported from the spike's `list-template.ts` into `filter-bar.ts`, adapted to `filters[].ops`.
  It reuses `LookupControl` for references, sends repeated `f` through `HttpParams.append`, resets to page 1, and
  shows 400 messages in `list-errors`. Cells are already read by whole key (`r[c.field]`); group 7 adds a test for
  `brand.name`.
- Tailwind keeps `source(none)` with `@source "./app"`, and no class comes from metadata (ADR-0008).

### D11. Sample UI file (group 10)

`samples/backoffice/features/catalogue/catalogue.ui.yaml` is the catalogue draft without `views`, `actions` and the
view navigation entries:

```yaml
pages:
  ProductList:
    template: list
    grid:
      query: AllProducts
      columns: [sku, name, brand.name, category.name, price, status]
      userFilters: [sku, name, brand, category, status]
  ProductDetail:
    template: detail
    form:
      entity: Product
      sections:
        - { title: Identity, fields: [sku, name, brand, category] }
        - { title: Pricing and warranty, fields: [price, warrantyMonths] }
navigation:
  - label: Catalogue
    items: [ProductList, Brand, Category]
```

`status` is in no section, so the sample shows the trailing untitled section. The navigation result equals today's
default group, so the start route and the nav labels in the smoke tests stay the same.

## Risks / Trade-offs

- [PUT replaces every field, so a client that leaves a field out nulls it] → The spec says so, the renderer always
  sends every field, and `required` still protects mandatory fields.
- [Two users editing one record: last write wins] → Accepted for the MVP and listed as a non-goal. A version column
  needs a storage change and comes with a later slice.
- [Route clash `.../new` vs `.../:id`] → Page order puts `Create` before `Detail`, and a renderer test opens `/new`.
- [The metadata grows with a detail page per entity] → Small (one page per entity). Additive keys only.
- [`type: ["string","object"]` messages from NJsonSchema may read poorly] → Group 1 tests the two messages and, if
  needed, adds a targeted rewrite in `SchemaCheck` for that node, without oneOf.
- [Filter values with `:` (datetimes)] → Split at the first two colons only, with a spec scenario.
- [Filter parity masked by the local Alpine PostgreSQL image (bytewise collation)] → The filter tests assert
  case-folding behaviour explicitly, independent of collation; ordering is already pinned by `COLLATE "C"`.
- [Shared outputs change mid-apply: default detail pages appear in metadata in wave 2] → Group 6 runs the whole
  backend suite and fixes any assertion that enumerates pages. Group 4 (wave 1) already renders the `detail` template,
  so the smoke suite stays green.

## Migration Plan

No database or snapshot change: no migration script, and the dev database stays as it is. Models without UI files
behave as before, apart from the extra default detail pages and additive metadata keys. Rollback: revert the
change. No stored data depends on it.

## Open Questions

- Section and navigation label keys count positions (`sections.<n>`, `navigation.<n>`), so reordering sections
  renames keys. This is acceptable until the first translation file exists (ADR-0018). It can switch to named keys
  later without changing behaviour.
