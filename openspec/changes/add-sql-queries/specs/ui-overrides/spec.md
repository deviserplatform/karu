# Spec Delta

## MODIFIED Requirements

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

## ADDED Requirements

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
