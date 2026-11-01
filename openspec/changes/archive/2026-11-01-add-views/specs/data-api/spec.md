## ADDED Requirements

### Requirement: View parameter on list pages
`GET /api/list/{feature}/{Page}` SHALL accept one `view=<View>` parameter naming a view of that page and AND its
condition with the query's `where` and every `f` filter, after the live-record rule, so a view only narrows. Paging,
sort, totals and value formats MUST stay as without a view. An empty `view` MUST mean no view.

#### Scenario: Draft products
- **GIVEN** the pilot model with products `TV-55-OLED` named `OLED 55` (Active), `TV-65-OLED` named `OLED 65` (Draft) and `SB-200` named `Soundbar 200` (Draft)
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?view=DraftProducts`
- **THEN** the items are `TV-65-OLED` then `SB-200`, by the query's order on name, and `total` is 2

#### Scenario: View and user filter combined
- **GIVEN** the same products
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?view=DraftProducts&f=sku:startsWith:tv`
- **THEN** the only item is `TV-65-OLED` and `total` is 1

#### Scenario: Filter cannot widen a view
- **GIVEN** the same products
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?view=DraftProducts&f=status:eq:Active`
- **THEN** the response is 200 with no items

#### Scenario: Empty view parameter
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?view=`
- **THEN** the response equals the one without `view`

#### Scenario: Deleted records stay hidden in a view
- **GIVEN** a soft-deleted Draft product with SKU `TV-75-OLED`
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?view=DraftProducts`
- **THEN** `TV-75-OLED` is not among the items and does not count in `total`

### Requirement: Invalid view parameter
A `view` that the page does not declare MUST give a 400 error with field `view` and code `unknownView`, naming the page
and listing its views, or saying it has none. More than one `view` parameter MUST give a 400 error with field `view`
and code `viewRepeated`. Neither error runs a query.

#### Scenario: Unknown view
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?view=Drafts`
- **THEN** the response is 400 with code `unknownView` on `view`, naming `catalogue/ProductList` and listing DraftProducts, ActiveProducts and DiscontinuedProducts

#### Scenario: Two views
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?view=DraftProducts&view=ActiveProducts`
- **THEN** the response is 400 with code `viewRepeated` on `view`

### Requirement: Views need no permission of their own
A view SHALL be usable by every caller who may read the page's entity. A caller who may not read it MUST get the same
403 `forbidden` as without a view, before the view is looked up.

#### Scenario: Warehouse uses a view
- **GIVEN** the pilot model and a caller with role Warehouse, who may read products
- **WHEN** the caller sends `GET /api/list/catalogue/ProductList?view=ActiveProducts`
- **THEN** the response is 200 with the Active products only

#### Scenario: Finance cannot read products
- **GIVEN** a caller with role Finance, who may not read products
- **WHEN** the caller sends `GET /api/list/catalogue/ProductList?view=Bogus`
- **THEN** the response is 403 `forbidden`, not 400

### Requirement: View results on every provider
A view SHALL return the same rows, totals and order on every data source provider. Its condition MUST follow the
ADR-0002 rules as query conditions do: ASCII-only case folding for `contains` and `startsWith`, and a `ne` or `not`
over a null field is not true. View values MUST be passed as parameters, never as SQL text.

#### Scenario: Non-ASCII text in a view
- **GIVEN** a list page with `userFilters: [name]` and the view `Ale: { where: { field: name, op: contains, value: ALE } }`, and brands `Ålesund` and `alesund`
- **WHEN** the view is listed on SQLite and on PostgreSQL
- **THEN** both return only `alesund`

#### Scenario: Not over a null field
- **GIVEN** a list page with an optional enum user filter `grade` and the view `NotB: { where: { not: { grade: B } } }`, and rows with grade `A`, `B` and none
- **WHEN** the view is listed on SQLite and on PostgreSQL
- **THEN** both return only the row with grade `A`

#### Scenario: View value not in the SQL text
- **GIVEN** a view `Quoted: { where: { field: name, op: eq, value: "'; DROP TABLE x; --" } }`
- **WHEN** its list query is compiled for SQLite and for PostgreSQL
- **THEN** the SQL text holds no part of the value, which is bound as a parameter
