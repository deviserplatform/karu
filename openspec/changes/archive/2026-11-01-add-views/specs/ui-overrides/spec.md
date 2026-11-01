## MODIFIED Requirements

### Requirement: UI file keywords
A UI file SHALL be a mapping with the optional keys `pages`, `navigation` and `actions`. A page SHALL declare
`template` (`list` or `detail`) and MAY declare `grid` (`query`, `columns`, `userFilters`), `form` (`entity`,
`sections`, each section with `title` and `fields`) and `views` (by view name, each with exactly `where`). An `actions`
entry SHALL be keyed by a command name and MAY declare `intent` (`primary`, `neutral` or `danger`), `confirm` and
`hidden`. Any other key MUST be a schema error at that key listing the allowed keys.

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

## ADDED Requirements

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
