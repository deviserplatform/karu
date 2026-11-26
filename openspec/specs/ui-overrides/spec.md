# ui-overrides Specification

## Purpose
Defines the feature UI file (`<feature>.ui.yaml`): the override keywords it may hold (pages and navigation) and the
load-time checks that every page, query, entity and field it names exists in the application model.

## Requirements

### Requirement: UI file keywords
A UI file SHALL be a mapping with the optional keys `pages`, `navigation` and `actions`. A page SHALL declare
`template` (`list` or `detail`) and MAY declare `grid` (`query`, `columns`, `userFilters`), `form` (`entity`,
`sections` with `title` and `fields`) and `views` (each with exactly `where`). An `actions` entry, keyed by a
command name, MAY declare `intent` (`primary`, `neutral`, `danger`), `confirm` and `hidden`. Any other key MUST be a
schema error at that key listing the allowed keys.

#### Scenario: Catalogue overrides load
- **GIVEN** a catalogue UI file with page `ProductList` (template `list`, grid on `AllProducts` with columns and userFilters, views `DraftProducts` and `ActiveProducts`), page `ProductDetail` (template `detail`, form on `Product` with two sections), one navigation group and the hints `PublishProduct: { intent: primary }` and `DiscontinueProduct: { intent: danger, confirm: true }`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: Views not supported yet
- **GIVEN** page `ProductList` that declares the view `DraftProducts: { where: { status: Draft }, orderBy: [name] }`, a per-view sort this change does not build
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `orderBy` listing the allowed key where

#### Scenario: Action hints not supported yet
- **GIVEN** an action hint with a key this change does not build, `PublishProduct: { intent: primary, placement: header }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `placement` listing the allowed keys intent, confirm and hidden

#### Scenario: Unknown intent
- **GIVEN** an action hint `PublishProduct: { intent: loud }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `loud` listing primary, neutral and danger

#### Scenario: Unknown template
- **GIVEN** a page with `template: kanban`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `kanban` listing the templates list and detail

### Requirement: Page shape follows its template
A `list` page MUST declare `grid` and MUST NOT declare `form`. A `detail` page MUST declare `form` and MUST NOT
declare `grid`. A violation MUST be an error at the page name that names the template and the missing or extra key.

#### Scenario: List page without grid
- **GIVEN** a page `ProductList` with `template: list` and only a `form`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `ProductList` saying a list page declares `grid`, not `form`

### Requirement: Grid query resolves
A grid's `query` SHALL name a query of the same feature, or `<Feature>.<Query>` of another listed feature. A name that
resolves to nothing MUST be an error at the name with a did-you-mean hint, and a name of an entity MUST be an error
saying a grid takes a query.

#### Scenario: Misspelt query
- **GIVEN** `grid: { query: AllProduct }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `AllProduct` asking "did you mean 'AllProducts'?"

#### Scenario: Entity instead of query
- **GIVEN** `grid: { query: Product }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Product` saying it is an entity and a grid takes a query

### Requirement: Grid columns are selected paths
Each grid column MUST be one of the `select` paths of the grid's query, or for a sql query one of its `columns`. A
column that is not selected MUST be an error at the column that lists the query's select paths or columns. When
`columns` is omitted the grid SHALL show every select path, or every column, in query order. Listing a column twice
MUST be an error.

#### Scenario: Column not selected
- **GIVEN** a grid on `AllProducts` with column `warrantyMonths`, which `AllProducts` does not select
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `warrantyMonths` listing sku, name, brand.name, category.name, price and status

#### Scenario: Column a sql query does not declare
- **GIVEN** a grid on the sql query `BrandSummary` with column `revenue`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `revenue` listing brand, products and averagePrice

### Requirement: User filters resolve on the query's entity
Each `userFilters` item SHALL be a field path of the grid query's source entity, by the query path rules. It need not
be selected. An unresolved segment MUST be an error at the item that names the entity searched, with a did-you-mean
hint. `id` and `deletedAt` MUST NOT be user filters.

#### Scenario: Reference field as a user filter
- **GIVEN** a grid on `AllProducts` with `userFilters: [sku, name, brand, category, status]`
- **WHEN** the model is loaded
- **THEN** loading succeeds, although `brand` and `category` are not select paths

#### Scenario: Misspelt user filter
- **GIVEN** `userFilters: [stauts]` on a grid on `AllProducts`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `stauts` saying `Product` has no field `stauts` and asking "did you mean 'status'?"

### Requirement: Detail form entity and page name
A detail page's `form.entity` MUST be an entity of the same feature, and the page MUST be named `<Entity>Detail` after
it, so each entity has exactly one detail page. A detail page for another feature's entity, or with another name, MUST
be an error at the page name.

#### Scenario: Detail page with another name
- **GIVEN** page `ProductCard` with `template: detail` and `form: { entity: Product }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `ProductCard` saying the detail page of `Product` is named `ProductDetail`

#### Scenario: Unknown form entity
- **GIVEN** page `ProdutDetail` with `form: { entity: Produt }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Produt` asking "did you mean 'Product'?"

### Requirement: Section fields
Each section field MUST be a declared field of the form entity. `id` and `deletedAt` are not declared fields. A field
MUST NOT appear in more than one section of a page, and a violation MUST be an error at its second occurrence.

#### Scenario: Unknown section field
- **GIVEN** a section of `ProductDetail` listing `warranty`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `warranty` saying `Product` has no field `warranty` and asking "did you mean 'warrantyMonths'?"

#### Scenario: Field in two sections
- **GIVEN** sections `Identity` and `Pricing` that both list `price`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the `price` item of `Pricing` saying `price` is already in section `Identity`

### Requirement: Default page names keep their meaning
A page named like a computed default page of an entity in its feature overrides that page. `<Entity>List` MUST be a
list page whose query's source is that entity. `<Entity>Create` MUST NOT be declared, because the create form follows
the detail page's sections. A violation MUST be an error at the page name.

#### Scenario: Create page declared
- **GIVEN** a page `ProductCreate` with `template: detail`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `ProductCreate` saying the create page is computed and follows `ProductDetail`

#### Scenario: Default list name on another entity's query
- **GIVEN** a page `BrandList` with a grid on `AllProducts`, whose source is `Product`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `BrandList` saying it overrides the list page of `Brand` and needs a query from `Brand`

### Requirement: Page names unique across element kinds
Within a feature, page names MUST be unique together with entity and query names (ADR-0015). A page named like an
entity or query of its feature MUST be an error at the page name.

#### Scenario: Page named like an entity
- **GIVEN** an entity `Brand` and a page `Brand` in the catalogue feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the page name saying `Brand` is already an entity in this feature

### Requirement: Navigation items resolve
A navigation group SHALL have a `label` and a non-empty `items` list. An item SHALL be a page name, an entity name
(meaning that entity's list page), or `{ page: <Page> }` with an optional `view`, unqualified for its feature or
`<Feature>.<Name>`. An unresolved item MUST be an error with a did-you-mean hint. A detail page MUST NOT be an item,
because it needs a record.

#### Scenario: Pages and entities mixed
- **GIVEN** navigation items `ProductList`, `Brand` and `{ page: CategoryList }` in the catalogue feature
- **WHEN** the model is loaded
- **THEN** loading succeeds, and the items point to `ProductList`, `BrandList` and `CategoryList`

#### Scenario: Unknown navigation item
- **GIVEN** a navigation item `Brnd`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Brnd` asking "did you mean 'Brand'?"

#### Scenario: Detail page in navigation
- **GIVEN** a navigation item `ProductDetail`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `ProductDetail` saying a detail page opens from a record and cannot be a navigation item

#### Scenario: View in navigation not supported yet
- **GIVEN** a navigation item `{ page: ProductList, view: DraftProducts, badge: count }`, a count badge this change does not build
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `badge` listing the allowed keys page and view

### Requirement: UI checks wait for a valid application file
When a feature's application file has errors, the loader SHALL report the UI file's YAML and schema errors but MUST
NOT report its reference errors, so one mistake in the application file does not cascade into the UI file.

#### Scenario: Broken query, UI file names it
- **GIVEN** query `AllProducts` with an unknown select path, and a UI grid on `AllProducts` with column `sku`
- **WHEN** the model is loaded
- **THEN** loading reports the select-path error in the application file and no error in the UI file

### Requirement: Action hints name commands of the feature
Each `actions` key MUST name a command declared in the same feature's application file, including an explicit standard
command. A name that is no command of the feature MUST be an error at the key with a did-you-mean hint.

#### Scenario: Misspelt command
- **GIVEN** an action hint `PublishProdct: { intent: primary }` in the catalogue UI file
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `PublishProdct` asking "did you mean 'PublishProduct'?"

#### Scenario: Hint on an explicit delete
- **GIVEN** a command `DeleteOrder` with `kind: delete` and the hint `DeleteOrder: { intent: danger, confirm: true }` in the orders UI file
- **WHEN** the model is loaded
- **THEN** loading succeeds

### Requirement: Views on list pages
`views` SHALL be allowed on a `list` page only, and each view name MUST be PascalCase. Views on a `detail` page MUST
be an error at `views` saying views belong to a list page. A wrongly cased view name MUST be an error at the name.
View names are scoped to their page, so two pages MAY declare views of the same name.

#### Scenario: Product views load
- **GIVEN** page `ProductList` on `AllProducts` with `userFilters: [sku, name, brand, category, status]` and the views `DraftProducts: { where: { status: Draft } }` and `ActiveProducts: { where: { status: Active } }`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: Views on a detail page
- **GIVEN** page `ProductDetail` with `template: detail`, a form on `Product` and `views: { Drafts: { where: { status: Draft } } }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `views` saying views belong to a list page

#### Scenario: View name casing
- **GIVEN** page `ProductList` with a view named `draftProducts`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `draftProducts` saying view names are PascalCase, e.g. `DraftProducts`

### Requirement: View conditions use only user filters
A view's `where` SHALL use the ADR-0002 condition grammar. Every field it compares MUST be one of the page's
`userFilters` paths, written exactly as listed. Any other path MUST be an error at the path that names the page and
lists its user filters, with a did-you-mean hint; a page without `userFilters` MUST say so.

#### Scenario: Field not a user filter
- **GIVEN** page `ProductList` with `userFilters: [sku, name, brand, category, status]` and the view `Cheap: { where: { field: price, op: lt, value: 100 } }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `price` saying views of `ProductList` may use only its user filters sku, name, brand, category and status

#### Scenario: Misspelt view field
- **GIVEN** the view `Drafts: { where: { stauts: Draft } }` on `ProductList`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `stauts` asking "did you mean 'status'?"

#### Scenario: Combined condition
- **GIVEN** the view `OpenTelevisions: { where: { all: [ { status: [Draft, Active] }, { not: { field: name, op: contains, value: refurbished } } ] } }` on a page whose user filters include `status` and `name`
- **WHEN** the model is loaded
- **THEN** loading succeeds

### Requirement: View operators follow the user-filter allow-list
A view comparison MUST use an operator that the page's user filters offer for the field's type, or `in` where `eq`
is offered. A reference field MAY only use `isNull`, and only when it is optional, because record ids are not written in
YAML. Any other operator MUST be an error at the operator that lists the operators offered for that field.

#### Scenario: Operator not offered
- **GIVEN** the view `Act: { where: { field: status, op: contains, value: Act } }` on `ProductList`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `contains` listing eq, ne and in for `status`

#### Scenario: Reference compared with an id
- **GIVEN** the view `Lumina: { where: { field: brand, op: eq, value: 3 } }` on `ProductList`, where `brand` is a required reference
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `eq` saying a view cannot compare a reference with a record id and suggesting a user filter on a field of the referenced entity, such as `brand.name`

#### Scenario: isNull on a required field
- **GIVEN** the view `NoSku: { where: { field: sku, op: isNull } }` on `ProductList`, where `sku` is required
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `isNull` listing contains, startsWith, eq, ne and in

### Requirement: View values fit the field
A view's values SHALL be checked at load like query condition values: enum values against the declared values, numbers
for numeric fields, text for string fields, dates and datetimes in ISO form. A wrong value MUST be an error at the value.
A `{ param: ... }` value MUST be an error saying views take no parameters.

#### Scenario: Unknown enum value in a view
- **GIVEN** the view `Drafts: { where: { status: Drafts } }` on `ProductList`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Drafts` listing the values Draft, Active and Discontinued and asking "did you mean 'Draft'?"

#### Scenario: Parameter in a view
- **GIVEN** the view `Named: { where: { field: name, op: eq, value: { param: name } } }` on `ProductList`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `param` saying views take no parameters

### Requirement: Navigation views resolve
A navigation item's `view` SHALL name a view declared on the item's page. A name that the page does not declare MUST
be an error at the view name with a did-you-mean hint and the page's views. A view on a page that declares no views,
such as a computed list page, MUST be an error at the view name saying so.

#### Scenario: Page and view
- **GIVEN** the views `DraftProducts` and `ActiveProducts` on `ProductList` and the navigation items `ProductList`, `{ page: ProductList, view: DraftProducts }` and `{ page: ProductList, view: ActiveProducts }`
- **WHEN** the model is loaded
- **THEN** loading succeeds, and the items point to `ProductList` without a view, then with `DraftProducts`, then with `ActiveProducts`

#### Scenario: Misspelt view in navigation
- **GIVEN** the navigation item `{ page: ProductList, view: DraftProduct }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `DraftProduct` asking "did you mean 'DraftProducts'?"

#### Scenario: View on a computed list page
- **GIVEN** the navigation item `{ page: BrandList, view: Popular }`, where `BrandList` is computed
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Popular` saying `BrandList` declares no views

#### Scenario: View of another feature's page
- **GIVEN** an orders UI file with the navigation item `{ page: Catalogue.ProductList, view: DraftProducts }`
- **WHEN** the model is loaded
- **THEN** loading succeeds, and the item points to `ProductList` of the catalogue feature with the view `DraftProducts`

### Requirement: Report grids on sql queries
A list page's grid MAY name a sql query of its feature or `<Feature>.<Query>`; the page is then a report. A report
grid MUST NOT declare `userFilters`, and its page MUST NOT declare `views` or be named `<Entity>List`; each is KARU411
at the key or name, saying a sql query has no user filters, views or records.

#### Scenario: Report page loads
- **GIVEN** a page `BrandSummaryReport` with `template: list` and `grid: { query: BrandSummary, columns: [brand, products, averagePrice] }`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: User filters on a report
- **GIVEN** the report grid with `userFilters: [brand]`
- **WHEN** the model is loaded
- **THEN** KARU411 at `userFilters` says a sql query takes no user filters; filter it with a parameter

#### Scenario: Views on a report
- **GIVEN** the report page with `views: { Big: { where: { products: 10 } } }`
- **WHEN** the model is loaded
- **THEN** KARU411 at `views` says a report page has no views

#### Scenario: Entity list page on a sql query
- **GIVEN** a page `BrandList` with a grid on `BrandSummary`
- **WHEN** the model is loaded
- **THEN** KARU411 at `BrandList` says the list page of `Brand` needs a YAML query from `Brand`, and a sql query needs a page of its own name

### Requirement: Optional navigation group icon
A navigation group SHALL accept optional string `icon` from this vocabulary: boxes, package, users, contact, shopping-cart, receipt, chart-no-axes-combined, clipboard-check, calendar-days, warehouse, truck, settings, file-text, folder-open, circle-help, layout-dashboard. An omitted icon SHALL remain absent. Other names or types MUST fail schema validation at file:line. Item-level icons and CSS classes MUST remain schema errors.

#### Scenario: Group icon loads
- **GIVEN** a UI group `{ label: Catalogue, icon: package, items: [ProductList] }`
- **WHEN** the model is loaded
- **THEN** it succeeds and the group's icon is package without changing its items or order

#### Scenario: Unknown icon
- **GIVEN** a UI group whose icon value is spaceship on line 4
- **WHEN** the model is loaded
- **THEN** KARU204 points to that UI file's line 4 and lists the permitted icon values

#### Scenario: Wrong type and wrong location
- **GIVEN** a group with `icon: 7`, or a navigation item with `icon: package`
- **WHEN** the model is loaded
- **THEN** the former fails string validation and the latter fails the allowed-key check at the offending value or key

#### Scenario: No icon and no future keywords
- **GIVEN** an existing UI file without icons
- **WHEN** it is loaded
- **THEN** it remains valid, while adding class, visibleWhen, placement or parameters at an unsupported location still fails schema validation

### Requirement: Section layout
A form section MAY declare `layout` with the value `grid` (the default) or `stacked`. Any other value MUST be a schema error at the value that lists the allowed values.

#### Scenario: Stacked amounts load
- **GIVEN** `OrderDetail` with a section `Amounts` that declares `layout: stacked`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: Unknown layout
- **GIVEN** a section that declares `layout: columns`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `columns` listing the allowed values grid and stacked
