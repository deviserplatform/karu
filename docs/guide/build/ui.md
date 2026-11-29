# The UI

Karu computes a complete web UI from the application model: a list, a create form and a detail page for every entity,
a navigation group per feature, and the buttons each user may use on each record. You do not write screens. When the
defaults are not what you want, a feature's `<feature>.ui.yaml` file overrides them: which columns a list shows, how a
form is split into sections, named views such as "Draft products", the navigation, and hints for command buttons.
The UI file holds no logic and no styling; colours and fonts belong in a [theme](themes.md). See
[ADR 0007](../../adr/0007-computed-default-ui.md) and [ADR 0024](../../adr/0024-ui-actions-and-views.md) for why.

## The default UI

For each entity that is not a child entity, the platform computes three pages:

| Page | Route | Shows |
| --- | --- | --- |
| `<Entity>List` | `<feature>/<entity>` | every field except value fields as a column, sorted by id, with a New button |
| `<Entity>Create` | `<feature>/<entity>/new` | a form with every field except state fields and computed fields |
| `<Entity>Detail` | `<feature>/<entity>/:id` | the record's fields, editable when the user may update it |

Routes use the entity name in kebab case: `PriceChange` in `catalogue` is `catalogue/price-change`.

The defaults also cover:

- **Forms** follow the field rules: required fields, lengths, number ranges, decimal scale, enum choices and a lookup
  picker for references. Value fields show their parts; child collections show as a grid on the parent's form.
  `requiredWhen` and `readonlyWhen` are shown as the record changes; the server still enforces them.
- **Buttons.** Each record shows Edit, Delete and command buttons only when its state, the command's `availableWhen`,
  `readonlyWhen` and the user's roles allow them: row buttons on lists, header buttons on the detail page. A command
  with `input` opens a dialog for it. Every delete asks for confirmation. `[System]` commands never show.
- **State.** A detail page whose entity has a state machine shows the states as a progress bar. State fields and
  computed fields are read-only.
- **Navigation.** One group per feature, in the order of `features` in `app.yaml`, labelled with the feature name and
  holding the list page of each entity.
- **Platform pages.** My approvals appears when the model has approvals, and the notification bell and My
  notifications when it has notification rules. A detail page of an entity with an approval lists its approval runs.
- **Labels** come from names: `warrantyMonths` is "Warranty months", the list page of `Product` is "Products".
- **Per user.** Pages of entities the user may not read are left out, along with their navigation items. The create
  page and the New button appear only for users who may create.

A new field appears in the default pages on the next start, without touching any UI file.

## See the effective UI

Because the screens are computed, Git shows only your overrides. Print the full result with `karu ui`:

```
karu ui .                          # every feature
karu ui . catalogue                # one feature's pages and navigation
karu ui . catalogue --user warehouse.dev
```

It prints the same JSON the runtime serves to the web app. With `--user` it shows what that development user of
`infra/identity.yaml` sees. Without `--user` it ignores permissions and shows every page and every non-System action.
An excerpt:

```json
{
  "name": "ProductList",
  "template": "list",
  "route": "catalogue/product",
  "isDefault": false,
  "query": "Catalogue.AllProducts",
  "views": [
    { "name": "DraftProducts",
      "label": { "key": "catalogue.pages.ProductList.views.DraftProducts", "text": "Draft products" },
      "where": { "field": "status", "op": "eq", "value": "Draft" } }
  ]
}
```

`isDefault: false` marks a page your UI file overrides. An unknown feature or user exits with code 2; a model with
errors prints its diagnostics and exits 1. Use it in reviews to see what a change does to the screens.

## The UI file

`<feature>.ui.yaml` has three optional sections. This is the sample's catalogue file:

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
  ProductDetail:
    template: detail
    form:
      entity: Product
      sections:
        - { title: Identity, fields: [sku, name, brand, category] }
        - { title: Pricing and warranty, fields: [price, warrantyMonths] }
  BrandSummaryReport:
    template: list
    grid:
      query: BrandSummary
      columns: [brand, products, averagePrice]
navigation:
  - label: Catalogue
    icon: package
    items:
      - ProductList
      - { page: ProductList, view: DraftProducts }
      - { page: ProductList, view: ActiveProducts }
      - { page: ProductList, view: DiscontinuedProducts }
      - Brand
      - Category
      - BrandSummaryReport
actions:
  DiscontinueProduct: { intent: danger, confirm: true }
```

A page named like a default page (`ProductList`, `ProductDetail`) replaces it and keeps its route. Any other name adds
a page with the route `<feature>/<page name in kebab case>`, here `catalogue/brand-summary-report`. Page names must
not clash with entity or query names of the feature.

## List pages

A list page has `template: list` and a `grid`:

| Key | Meaning |
| --- | --- |
| `grid.query` | The query whose rows the list shows: a query of this feature, or `Feature.Query`. Required. |
| `grid.columns` | The query's `select` paths to show, in order. Default: every select path. |
| `grid.userFilters` | Field paths of the query's entity that users may filter on. They need not be columns. |
| `views` | Named filter presets; see below. |

A page named `<Entity>List` must use a query whose `from` is that entity. Rows open the entity's detail page. The New
button opens the entity's create page. If the query has parameters, the page shows a form for them.

The operators a user filter offers depend on the field type:

| Field type | Operators |
| --- | --- |
| string | `contains`, `startsWith`, `eq`, `ne` |
| enum | `eq`, `ne` |
| int, decimal, date, datetime | `eq`, `ne`, `lt`, `le`, `gt`, `ge` |
| bool, reference | `eq` (a reference filter uses a lookup picker) |

A field that is not required also offers `isNull`. `id` cannot be a user filter, nor can a computed field that is not
stored.

### Views

A view is a named filter preset on a list page, shown in a view picker. Use one query and one page with several views
instead of a query and a page per state:

```yaml
    views:
      DraftProducts: { where: { status: Draft } }
      WebOrders:     { where: { field: number, op: startsWith, value: 'WEB-' } }
```

- View names are PascalCase; labels come from the name ("Draft products").
- `where` uses the [condition syntax](entities-and-fields.md#writing-conditions), but may compare only fields listed in
  the page's `userFilters`, written exactly as listed, with the operators those filters offer (or `in` where `eq` is
  offered).
- A reference field in a view can only be tested with `isNull`, and only when it is optional, because record ids
  are not written in YAML. Filter on a field of the referenced entity instead, such as `brand.name`.
- Views take no query parameters.
- A view combines with the user's own filters. It cannot show rows that the entity's row filter hides.

## Detail pages

A detail page has `template: detail` and a `form`:

```yaml
  ProductDetail:
    template: detail
    form:
      entity: Product
      sections:
        - { title: Identity, fields: [sku, name, brand, category] }
        - { title: Pricing and warranty, fields: [price, warrantyMonths] }
```

- The page must be named `<Entity>Detail` after its entity, an entity of the same feature. Each entity has one detail
  page.
- Each section has a `title` and a list of the entity's `fields`. A field may appear in one section only.
- Fields that no section names follow in a final untitled section, so a new field still shows up.
- The create form uses the same sections, without state fields and computed fields, and drops a section left empty.
  You cannot declare `<Entity>Create` yourself.

A section shows its fields in two columns. For a short summary that reads top to bottom, such as an order's amounts,
declare `layout: stacked`. The section then shows one field per line, in a narrow column:

```yaml
        - title: Amounts
          layout: stacked
          fields: [subtotal, totalExclVAT, totalVAT, total]
```

`layout` is `grid` (the default) or `stacked`; any other value is an error (KARU204). The create form keeps each
section's layout.

## Report pages

A list page whose grid names a SQL query is a report: it shows the query's columns, a form for its parameters and at
most the query's row limit. A report takes no `userFilters` and no `views`, and cannot be named `<Entity>List`
(KARU411). Users without the SQL query's permission do not see the page. See
[Queries and reports](queries-and-reports.md#sql-queries).

## Navigation

Declaring `navigation` in a feature's UI file replaces that feature's default group. Other features keep theirs.

```yaml
navigation:
  - label: Customers
    icon: users
    items: [Customer]
```

Each group has a `label`, an optional `icon` and a list of `items`. An item is one of:

| Item | Opens |
| --- | --- |
| `ProductList` | a page of this feature |
| `Brand` | the list page of an entity (`BrandList`) |
| `{ page: ProductList, view: DraftProducts }` | a list page with a view applied |
| `Catalogue.ProductList` | a page of another feature |

A detail page cannot be an item, because it needs a record. Pages that no item names still work through their routes;
in the sample, `PriceChangeList` has no navigation item. The first item becomes the start page.

`icon` is one of a fixed set: `boxes`, `package`, `users`, `contact`, `shopping-cart`, `receipt`,
`chart-no-axes-combined`, `clipboard-check`, `calendar-days`, `warehouse`, `truck`, `settings`, `file-text`,
`folder-open`, `circle-help`, `layout-dashboard`. Without an icon, the activity bar shows the first letter of the label.
Items have no icons.

## Action hints

Buttons are not listed per page; they follow from the commands, states and roles. The `actions` section only adds
hints, keyed by command name (including an explicit standard command such as `DeleteOrder`):

```yaml
actions:
  CancelOrder: { intent: danger, confirm: true }
  SubmitOrder: { intent: primary }
  DeleteOrder: { hidden: true }
```

| Hint | Meaning |
| --- | --- |
| `intent` | Button emphasis: `primary` (filled), `neutral` (outlined, the default) or `danger`. |
| `confirm` | Ask the user to confirm before running the command. Default `false`. |
| `hidden` | Show no button for the command. Permissions still apply, and the command can still be run over the API. |

Every key must name a command of the feature; a typo gets a "did you mean" hint.

## Checks

`karu validate` checks the UI file against the application model: every query, entity, field, page, view and command it
names must exist, with "did you mean" hints for typos. The UI file is checked only once the feature's application
file has no errors, so one mistake does not cause a cascade of errors.

## Related records on a detail page

A detail page can show independent related entities as read-only query tables, without changing them into child collections:

```yaml
pages:
  OrderDetail:
    template: detail
    form:
      entity: Order
      sections:
        - { title: Order summary, fields: [customer, status, total] }
        - { title: Shipment, fields: [shipping, carrier, tracking] }
    related:
      - title: Order lines
        query: OrderItems
        parameter: orderId
        columns: [sku, quantity, unitPrice, total]
      - title: Payments
        query: OrderPayments
        parameter: orderId
        columns: [outcome, reference, at]
```

Each query must be a YAML query with a required reference parameter pointing to the detail entity. Its `where` must constrain a direct parent reference to that parameter, for example `where: { order: { param: orderId } }`. This constraint may also occur inside `all`; an `any` or `not` cannot substitute for it. Additional required parameters and SQL queries are not supported. `columns` must be selected paths; omit it to use the query's selection.

The renderer binds the current record ID, paginates each table independently and reloads the tables after an order action or save. Empty tables and load failures appear within their own section, with a Retry button for failures. Related tables appear only on detail pages, after the form, and cannot edit or create records. Commands remain on the parent record.

A table is omitted from metadata when the caller cannot read its source entity. Requests use the ordinary authenticated query API, including its permissions, soft-delete handling and row filters; UI configuration grants no extra access.
