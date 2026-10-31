## ADDED Requirements

### Requirement: Read one record
`GET /api/data/{feature}/{Entity}/{id}` SHALL return 200 with the live record of that id, in the shape of a list
item. When the id is not a positive whole number, or no live record has it (never created or soft-deleted), the
response MUST be 404 with an error naming the entity and the id.

#### Scenario: Read a product
- **GIVEN** product `TV-55-OLED` with id 7 and brand `Lumina` with id 3
- **WHEN** a client sends `GET /api/data/catalogue/Product/7`
- **THEN** the response is 200 with `id` 7, `sku` `"TV-55-OLED"`, `price` as a string with two decimals and `brand` `{ "id": 3, "display": "Lumina" }`

#### Scenario: Soft-deleted record
- **GIVEN** a product with id 7 whose `deleted_at` is set
- **WHEN** a client sends `GET /api/data/catalogue/Product/7`
- **THEN** the response is 404 with an error naming `catalogue/Product` and `7`

#### Scenario: Id that is not a number
- **WHEN** a client sends `GET /api/data/catalogue/Product/abc`
- **THEN** the response is 404 in the error shape

### Requirement: Update one record
`PUT /api/data/{feature}/{Entity}/{id}` with a JSON object SHALL replace every declared field of that live record,
with the create rules: a field left out becomes null, and `required` still applies. It SHALL return 200 with the
stored record. An id with no live record MUST return 404, and nothing is written.

#### Scenario: Change a price
- **GIVEN** product 7 with price `"1299.00"`
- **WHEN** a client sends `PUT /api/data/catalogue/Product/7` with all its fields and `price` `"1199.00"`
- **THEN** the response is 200 with `price` `"1199.00"` and `id` 7, and a following read returns the new price

#### Scenario: Required field left out
- **WHEN** a client sends a PUT for product 7 without `name`
- **THEN** the response is 422 with `{ "field": "name", "code": "required" }` and product 7 is unchanged

#### Scenario: Update a missing record
- **WHEN** a client sends `PUT /api/data/catalogue/Product/999` with valid fields and no product 999 exists
- **THEN** the response is 404 and no record is inserted

### Requirement: Server-side field rules on update
An update MUST pass the same checks as create: types, `required`, `min`, `max`, enum values, decimal precision and
scale, live reference targets, and `unique` among the other live records. Unknown fields, a body `id` and a body
`deletedAt` MUST be rejected with 422. A body that is not valid JSON MUST be a 400.

#### Scenario: Keep its own unique value
- **GIVEN** product 7 with SKU `TV-55-OLED`
- **WHEN** a client updates product 7 and keeps SKU `TV-55-OLED`
- **THEN** the response is 200

#### Scenario: Take another record's unique value
- **GIVEN** products 7 with SKU `TV-55-OLED` and 8 with SKU `TV-65-OLED`
- **WHEN** a client updates product 8 with SKU `TV-55-OLED`
- **THEN** the response is 422 with an error on `sku` saying the value is already used, and product 8 is unchanged

#### Scenario: Id in the body
- **WHEN** a client updates product 7 with a body that contains `"id": 8`
- **THEN** the response is 422 with an error on `id`, and neither product changes

#### Scenario: Reference to a deleted record
- **GIVEN** brand 4 is soft-deleted
- **WHEN** a client updates product 7 with `brand` 4
- **THEN** the response is 422 with a `reference` error on `brand`

### Requirement: List page endpoint
`GET /api/list/{feature}/{Page}` SHALL run the grid query of that list page and answer like the query endpoint:
`{ items, total, page, size }`, the same paging, sort and value formats. An unknown page, or a page without a grid
query, MUST return 404 naming `<feature>/<Page>`.

#### Scenario: Product list rows
- **GIVEN** the pilot model and products `Beta` and `Alpha`
- **WHEN** a client sends `GET /api/list/catalogue/ProductList`
- **THEN** the items are `Alpha` then `Beta`, each with `id` and the keys sku, name, brand.name, category.name, price and status

#### Scenario: Computed list page
- **WHEN** a client sends `GET /api/list/catalogue/BrandList`
- **THEN** the response is 404 naming `catalogue/BrandList`

### Requirement: User filter parameters
The list page endpoint SHALL accept repeated `f=<path>:<op>:<value>` parameters, split at the first two colons and
ANDed with the query's `where`. The value is text read by the field's type. A reference takes an id, `isNull`
takes `true` or `false`, and `in` is not offered. Each invalid filter MUST give a 400 error with field `f`.

#### Scenario: Two filters
- **GIVEN** products `TV-55-OLED` (Active), `TV-65-OLED` (Draft) and `SB-200` (Active)
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?f=sku:startsWith:tv&f=status:eq:Active`
- **THEN** the only item is `TV-55-OLED` and `total` is 1

#### Scenario: Filter by reference
- **GIVEN** brand `Lumina` with id 3 and products of brands `Lumina` and `Sonora`
- **WHEN** a client sends `f=brand:eq:3`
- **THEN** only the products of `Lumina` are returned

#### Scenario: Value of the wrong type
- **WHEN** a client sends `f=status:eq:Toys` or `f=brand:eq:x`
- **THEN** the response is 400 with code `filterValue` on `f`, naming the filter and the expected values

#### Scenario: Datetime value with colons
- **GIVEN** a list page whose user filters include a datetime field `placedAt`
- **WHEN** a client sends `f=placedAt:ge:2026-10-01T09:00:00Z`
- **THEN** the value is read as `2026-10-01T09:00:00Z` and the filter applies

### Requirement: User filters allow-list
A filter MUST name a path from the page's `userFilters` and an operator offered for its field type. Any other path
MUST be a 400 error with code `filterNotAllowed`, and an operator its type does not offer a 400 error with code
`filterOp`. A filter MUST NOT widen the query's `where` or the live-record rule.

#### Scenario: Path not in userFilters
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?f=price:lt:100`
- **THEN** the response is 400 with code `filterNotAllowed` naming `price` and listing sku, name, brand, category and status

#### Scenario: Operator not offered
- **WHEN** a client sends `f=status:contains:Act`
- **THEN** the response is 400 with code `filterOp` listing eq and ne

#### Scenario: Deleted records stay hidden
- **GIVEN** a soft-deleted product with SKU `TV-55-OLED`
- **WHEN** a client sends `f=sku:eq:TV-55-OLED`
- **THEN** no item is returned

### Requirement: User filter results on every provider
User filters SHALL return the same rows, totals and order on every data source provider. `contains` and
`startsWith` MUST match text with ADR-0002 case folding for ASCII letters only, and other operators MUST behave as in
query conditions. Filter values MUST be passed as parameters, never as SQL text.

#### Scenario: Non-ASCII text
- **GIVEN** a list page on a brand query with `userFilters: [name]`, and brands `Ålesund` and `alesund`
- **WHEN** it is filtered with `f=name:contains:ALE` on SQLite and on PostgreSQL
- **THEN** both return only `alesund`

#### Scenario: Quote in a filter value
- **WHEN** a client sends `f=name:contains:'; DROP TABLE x; --`
- **THEN** the response is 200 with no items, and the SQL text holds no part of the value
