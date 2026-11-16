# Spec Delta

## MODIFIED Requirements

### Requirement: Navigation
Metadata SHALL contain navigation with, per feature in manifest order, the groups its UI file declares, or, when it
declares none, one default group labelled with the feature qualifier that holds the list page of each non-child
entity of the feature in declaration order. When metadata includes the My approvals page, the platform group
`Approvals` SHALL follow the feature groups. The start route MUST be the first navigation item's route, followed by
`?view=<View>` when that item names a view.

#### Scenario: Pilot navigation
- **WHEN** a caller with role Manager requests metadata
- **THEN** navigation has a `Catalogue` group with items `Products`, `Draft products`, `Active products`, `Discontinued products`, `Brands`, `Categories` and `Brand summary report`, the first four pointing to `ProductList` (the last three with the views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts`), the next two to `BrandList` and `CategoryList` and the last to `BrandSummaryReport`, and the start route is `catalogue/product`

#### Scenario: Declared navigation replaces only its feature's default group
- **GIVEN** features `catalogue`, whose UI file declares the group `Products` with the item `ProductList`, and `sales` with entity `Customer` and no UI file
- **WHEN** metadata is requested
- **THEN** navigation is the group `Products` with item `ProductList`, then the group `Sales` with item `CustomerList`, and `BrandList` keeps its route although no navigation item points to it

#### Scenario: Start on a view
- **GIVEN** a catalogue UI file whose first navigation item is `{ page: ProductList, view: DraftProducts }`
- **WHEN** metadata is requested
- **THEN** the start route is `catalogue/product?view=DraftProducts`

#### Scenario: Sample customers group
- **GIVEN** the sample, whose `customers` feature has no UI file
- **WHEN** a caller with role Manager requests metadata
- **THEN** a `Customers` group with the single item `Customers` (page `CustomerList`) follows `Catalogue`, and the start route is still `catalogue/product`

## ADDED Requirements

### Requirement: Parameters in list metadata
A list or report page whose query declares parameters SHALL carry `params`, one per parameter in declaration order,
with `field` (the name), `label` (key `<feature>.queries.<Query>.params.<name>`, text from the name), `type`,
`required: true` when required, and for a `ref` parameter type `ref` and the target's `lookup` when the caller may read
the target. A page whose query has no parameters MUST have no `params`.

#### Scenario: Product list parameter
- **WHEN** a Manager requests metadata for the sample
- **THEN** `ProductList` has `params` with one item `{ field: "maxPrice", label: { key: "catalogue.queries.AllProducts.params.maxPrice", text: "Max price" }, type: "decimal" }` and no `required`

#### Scenario: Reference parameter lookup
- **GIVEN** a list page on a query with `params: { brand: { ref: Brand, required: true } }`
- **WHEN** a caller who may read Brand requests metadata
- **THEN** the parameter has type `ref`, `required: true`, `targetLabel` for Brand and `lookup: "/api/lookup/catalogue/Brand"`, and for a caller who may not read Brand it has no `lookup` but retains `targetLabel`

#### Scenario: No parameters
- **WHEN** metadata is requested for the sample
- **THEN** `BrandList` and `ProductDetail` have no `params`

### Requirement: Reference parameter target labels
Reference query parameters SHALL carry `targetLabel` (key and text of the resolved target entity), even when the
caller has no lookup permission. Scalar parameters MUST omit it (decided during apply).

#### Scenario: Parameter label differs from target
- **GIVEN** a reference query parameter labelled Supplier whose target entity is Brand
- **WHEN** metadata is computed for a caller without read on Brand
- **THEN** the parameter has its Supplier label and Brand's `targetLabel`, but no `lookup`

### Requirement: Report pages in metadata
A page on a sql query SHALL have `template: "report"`, its `route` and `title` like any declared page,
`dataEndpoint` `/api/list/<feature>/<Page>`, `query`, `maxRows`, `params` and one column per grid column with
`field`, `label` (key `<feature>.queries.<Query>.columns.<column>`), `type` and, for decimals, `scale`. It MUST have no
`entity`, `actions`, `detailPage`, `recordActions`, `filters`, `views` or `sortable` columns.

#### Scenario: Sample report page
- **WHEN** a Manager requests metadata for the sample
- **THEN** `BrandSummaryReport` has template `report`, route `catalogue/brand-summary-report`, `query: "Catalogue.BrandSummary"`, `maxRows: 1000`, columns brand (string), products (int) and averagePrice (decimal, scale 2), and the required decimal parameter `minPrice`

### Requirement: Who sees a report page
With access checks on, a report page SHALL be left out of pages and navigation for a caller holding no role of its
query's permission entry, whatever entities the caller may read; a navigation group left empty MUST be dropped.

#### Scenario: Report hidden from Sales
- **WHEN** sales.dev requests metadata
- **THEN** no page is named `BrandSummaryReport` and no navigation item points to it

### Requirement: Reports in the effective UI command
`karu ui` SHALL print report pages and `params` as the runtime serves them; without `--user` the report is printed,
and with `--user` only when that dev user holds a role of the query's permission.

#### Scenario: Print the report
- **WHEN** `karu ui samples/backoffice catalogue` runs
- **THEN** its JSON holds `BrandSummaryReport` with template `report` and `ProductList` with the parameter `maxPrice`

#### Scenario: Print for Sales
- **WHEN** `karu ui samples/backoffice --user sales.dev` runs
- **THEN** its JSON has no `BrandSummaryReport`
