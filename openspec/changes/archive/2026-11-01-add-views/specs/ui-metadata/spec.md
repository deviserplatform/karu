## MODIFIED Requirements

### Requirement: Navigation
Metadata SHALL contain navigation with, per feature in manifest order, the groups its UI file declares, or, when it
declares none, one default group labelled with the feature qualifier that holds the list page of each entity of the
feature in declaration order. The start route MUST be the route of the first navigation item, followed by
`?view=<View>` when that item names a view.

#### Scenario: Pilot navigation
- **WHEN** metadata is requested
- **THEN** navigation has a `Catalogue` group with items `Products`, `Draft products`, `Active products`, `Discontinued products`, `Brands` and `Categories`, the first four pointing to `ProductList` (the last three with the views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts`) and the others to `BrandList` and `CategoryList`, and the start route is `catalogue/product`

#### Scenario: Declared navigation replaces only its feature's default group
- **GIVEN** features `catalogue`, whose UI file declares the group `Products` with the item `ProductList`, and `sales` with entity `Customer` and no UI file
- **WHEN** metadata is requested
- **THEN** navigation is the group `Products` with item `ProductList`, then the group `Sales` with item `CustomerList`, and `BrandList` keeps its route although no navigation item points to it

#### Scenario: Start on a view
- **GIVEN** a catalogue UI file whose first navigation item is `{ page: ProductList, view: DraftProducts }`
- **WHEN** metadata is requested
- **THEN** the start route is `catalogue/product?view=DraftProducts`

### Requirement: Effective UI command
`karu ui <folder>` SHALL print the effective UI as indented JSON, equal to the runtime's `GET /api/metadata` body
except `modelCommit`, which is empty. `--user <name>` SHALL print it for that dev user, and without it for a user with
every role. `karu ui <folder> <feature>` SHALL print only that feature's pages and navigation. A model with errors MUST
print its diagnostics and exit 1; an unlisted feature or an unknown user MUST exit 2.

#### Scenario: Print the catalogue UI
- **WHEN** `karu ui samples/backoffice catalogue` runs
- **THEN** it exits 0 and prints JSON whose pages include `ProductList` with `isDefault: false` and `BrandList` with `isDefault: true`

#### Scenario: Same as the runtime
- **GIVEN** the runtime serving the pilot model, with `warehouse.dev` signed in
- **WHEN** `karu ui samples/backoffice --user warehouse.dev` runs
- **THEN** its JSON equals the `GET /api/metadata` body of that session apart from `modelCommit`

#### Scenario: Unknown feature
- **WHEN** `karu ui samples/backoffice orders` runs
- **THEN** it prints an error naming `orders` and exits 2

#### Scenario: Unknown user
- **WHEN** `karu ui samples/backoffice --user boss.dev` runs
- **THEN** it prints an error naming `boss.dev` and the dev users, and exits 2

#### Scenario: Views printed
- **WHEN** `karu ui samples/backoffice catalogue` runs
- **THEN** `ProductList` in its JSON lists the views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts` with their labels and conditions, and the navigation items carry their `view`

### Requirement: Metadata for the signed-in user
With access checks on, metadata SHALL be computed for the caller's roles. A page whose entity the caller may not read
MUST be left out of `pages` and navigation, and a group left empty MUST be dropped. The `<Entity>Create` page and the
`create` action MUST appear only with create permission. The start route SHALL be the first remaining item's route.

#### Scenario: Warehouse metadata
- **GIVEN** the pilot model and a caller with role Warehouse, who may read products but not brands or categories
- **WHEN** the caller requests `GET /api/metadata`
- **THEN** the pages are `ProductList` and `ProductDetail` only, navigation is the `Catalogue` group with the items `Products`, `Draft products`, `Active products` and `Discontinued products`, `ProductList` keeps its three views, and `ProductList` has no `create` action

#### Scenario: Same metadata for the same roles
- **GIVEN** two sessions whose users hold the same roles
- **WHEN** both request metadata
- **THEN** the bodies are equal

## ADDED Requirements

### Requirement: Views in list metadata
A list page that declares views SHALL carry `views` in declaration order, each with `name`, `label` (key
`<feature>.pages.<Page>.views.<View>`, text the name split into words) and `where`, the condition in explicit form:
`{ field, op, value }`, `{ all }`, `{ any }` or `{ not }`, with the shorthand expanded. A page without views MUST carry
no `views`.

#### Scenario: Product views in metadata
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductList` has views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts` in that order, the first with label key `catalogue.pages.ProductList.views.DraftProducts`, text `Draft products` and `where: { "field": "status", "op": "eq", "value": "Draft" }`

#### Scenario: No views
- **WHEN** metadata is requested for the pilot model
- **THEN** `BrandList` and `ProductDetail` have no `views`

#### Scenario: View values in metadata
- **GIVEN** a view `Pricey: { where: { all: [ { field: price, op: ge, value: 1000 }, { status: [Draft, Active] } ] } }`
- **WHEN** metadata is requested
- **THEN** its `where` is `{ "all": [ { "field": "price", "op": "ge", "value": "1000" }, { "field": "status", "op": "in", "value": ["Draft", "Active"] } ] }`, with the decimal as a string

### Requirement: View navigation items
A navigation item that names a view SHALL carry `page` and `view`, and use the view's label instead of the page title.
An item without a view MUST carry no `view`. Items whose page the caller may not see MUST be left out with their
views.

#### Scenario: Draft products item
- **WHEN** metadata is requested for the pilot model
- **THEN** the second item of the `Catalogue` group has `page: "ProductList"`, `view: "DraftProducts"` and label key `catalogue.pages.ProductList.views.DraftProducts` with text `Draft products`, and the first item has no `view`
