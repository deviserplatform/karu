# data-api Specification

## Purpose
Generic JSON endpoints that list and create records of any entity in the metamodel, with the model's field
rules enforced on the server, so the renderer and other clients need no entity-specific code.

## Requirements

### Requirement: Entity addressing
Data endpoints SHALL address an entity as `/api/data/{feature}/{Entity}` using the feature folder name and the
entity name. An unknown feature or entity MUST return 404 with an error body naming it.

#### Scenario: Unknown entity
- **WHEN** a client sends `GET /api/data/catalogue/Gadget`
- **THEN** the response is 404 with an error message naming `catalogue/Gadget`

### Requirement: List records with paging and sort
`GET /api/data/{feature}/{Entity}` SHALL return `{ items, total, page, size }` where items hold every field
including `id`, except `deletedAt`. Query parameters `page` (default 1), `size` (default 20, maximum 100), `sort`
(a field name, default `id`) and `dir` (`asc` or `desc`, default `asc`) MUST be supported. Sorting by a reference
field MUST order by the referenced record's display text.

#### Scenario: Default list
- **GIVEN** 25 products
- **WHEN** a client sends `GET /api/data/catalogue/Product`
- **THEN** the response is 200 with 20 items ordered by id, `total` 25, `page` 1 and `size` 20

#### Scenario: Sorted second page
- **GIVEN** 25 products
- **WHEN** a client sends `GET /api/data/catalogue/Product?sort=name&dir=desc&page=2&size=10`
- **THEN** the response holds items 11 to 20 in descending name order, ties broken by id

#### Scenario: Invalid list parameters
- **WHEN** a client sends `size=500`, `sort=cost` or `dir=up`
- **THEN** the response is 400 with an error per invalid parameter naming the parameter

#### Scenario: Sort by a reference
- **GIVEN** products of brands `Sonora`, `Lumina` and `Aurel`
- **WHEN** a client sends `GET /api/data/catalogue/Product?sort=brand`
- **THEN** the products of `Aurel` come first and those of `Sonora` last

### Requirement: JSON value formats
Responses SHALL encode int as JSON numbers, an id as its key's JSON form (a number for an integer key, a string for
a uuid or string key), bool as true or false, string and enum as strings, date as `yyyy-MM-dd`, datetime as ISO 8601
UTC with `Z`, decimal as a string with exactly the field's scale digits, so no decimal passes through a binary
floating-point number in a client, and a reference as `{ id, display }` or null.

#### Scenario: Price as string
- **GIVEN** a product with price 1299
- **WHEN** it is listed
- **THEN** its `price` is the JSON string `"1299.00"`

#### Scenario: Reference as object
- **GIVEN** a product of brand `Lumina` with id 3
- **WHEN** it is listed
- **THEN** its `brand` is `{ "id": 3, "display": "Lumina" }`

#### Scenario: Uuid id as string
- **GIVEN** a shipper whose uuid key is `<u>`
- **WHEN** shippers are listed
- **THEN** its `id` is the JSON string `"<u>"`

### Requirement: Create a record
`POST /api/data/{feature}/{Entity}` with a JSON object of field values SHALL validate it, insert one record
and return 201 with the stored record including its `id`: the generated key, or for an entity with an assigned key the
key the client gave.

#### Scenario: Create a product
- **GIVEN** brand `Lumina` with id 3 and category `Televisions` with id 5
- **WHEN** a client posts `{ "sku": "TV-55-OLED", "name": "55\" OLED TV", "brand": 3, "category": 5, "price": "1299.00", "warrantyMonths": 24 }`
- **THEN** the response is 201 with that record, a numeric `id`, `status` `"Draft"` and `brand` `{ "id": 3, "display": "Lumina" }`, and a following list contains it

#### Scenario: Create with a generated uuid
- **GIVEN** `Shipper` with `id: uuid`
- **WHEN** a client posts `{ "name": "Speedy Express" }`
- **THEN** the response is 201 with an `id` that is a lowercase hyphenated uuid string

### Requirement: Server-side field rules
Before inserting, the server MUST check each field's type, `required`, `min` and `max` (length for strings,
value for numbers), enum values, decimal precision and scale, that each reference names a live record, and
`unique`. Unknown fields, a client-sent `id` and a client-sent `deletedAt` MUST be rejected. Decimals MAY arrive
as a string or a JSON number.

#### Scenario: Several invalid fields
- **WHEN** a client posts a product without `sku`, with `price` `"-1"`, `status` `"Toys"` and `category` 999, where no category 999 exists
- **THEN** the response is 422 with one error each for `sku`, `price`, `status` and `category`, and nothing is inserted

#### Scenario: Too many decimal places
- **WHEN** a client posts `price` `"9.999"` for a field with scale 2
- **THEN** the response is 422 with an error on `price` saying at most 2 decimal places are allowed; the value is not rounded

#### Scenario: Unknown field
- **WHEN** a client posts a product with an extra field `colour`
- **THEN** the response is 422 with an error on `colour` saying the entity has no such field

#### Scenario: Duplicate unique value
- **GIVEN** an existing product with SKU `TV-55-OLED`
- **WHEN** a client posts another product with SKU `TV-55-OLED`
- **THEN** the response is 422 with an error on `sku` saying the value is already used

### Requirement: Error body shape
Every 400, 401, 403, 404, 405, 409 and 422 response SHALL have the body `{ errors: [{ field, code, message }] }`, where
`field` is null for errors that do not belong to one field and `code` is a stable identifier such as `required`,
`maxLength`, `unique`, `unauthenticated`, `forbidden`, `notAvailable`, `referenced`, `readOnlyEntity` or `deleteDisabled`.

#### Scenario: Missing required field
- **WHEN** a client posts a product without `name`
- **THEN** the body contains `{ "field": "name", "code": "required", "message": "Name is required." }`

#### Scenario: Malformed JSON
- **WHEN** a client posts a body that is not valid JSON
- **THEN** the response is 400 with one error whose `field` is null

#### Scenario: Refused command
- **WHEN** a permitted caller runs a command that the record's state does not allow
- **THEN** the response is 409 with one error whose `field` is null and whose `code` is `notAvailable`

### Requirement: Read one record
`GET /api/data/{feature}/{Entity}/{id}` SHALL return 200 with the live record of that key, in the shape of a list
item, plus, for an aggregate root, each child collection as an array of its live children. When the key is not the
canonical text of a key of the entity's key type, or no live record has it (never created or soft-deleted), the
response MUST be 404 with an error naming the entity and the key.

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

#### Scenario: Read a root with its children
- **GIVEN** customer 4 with addresses `Home` and `Office`
- **WHEN** a client sends `GET /api/data/customers/Customer/4`
- **THEN** the response is 200 with the customer's fields and `addresses` holding both addresses in id order

#### Scenario: Read by a string key with a slash
- **GIVEN** a territory with key `EU/WEST`
- **WHEN** a client sends `GET /api/data/sales/Territory/EU%2FWEST`
- **THEN** the response is 200 with `id` `"EU/WEST"`

### Requirement: Update one record
`PUT /api/data/{feature}/{Entity}/{id}` with a JSON object SHALL replace every declared field of that live record
except its state fields and computed fields, with the create rules: a field left out becomes null, and `required` still
applies; a field that is read-only now (field `readonlyWhen`) keeps its stored value when left out. It SHALL return 200 with the stored record. An id with no live record MUST return 404, and nothing is written.

#### Scenario: Change a price
- **GIVEN** Draft product 7 with price `"1299.00"`
- **WHEN** a client sends `PUT /api/data/catalogue/Product/7` with all its fields except `status` and `price` `"1199.00"`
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
`{ items, total, page, size }`, the same paging, sort and value formats; a report page on a sql query answers
`{ items, truncated }` as sql-queries says. An unknown page, or a page without a grid query, MUST return 404 naming
`<feature>/<Page>`.

#### Scenario: Product list rows
- **GIVEN** the pilot model and products `Beta` and `Alpha`
- **WHEN** a client sends `GET /api/list/catalogue/ProductList`
- **THEN** the items are `Alpha` then `Beta`, each with `id` and the keys sku, name, brand.name, category.name, price and status

#### Scenario: Computed list page
- **WHEN** a client sends `GET /api/list/catalogue/BrandList`
- **THEN** the response is 404 naming `catalogue/BrandList`

#### Scenario: Report rows
- **GIVEN** the sample and brands `Lumina` and `Sonora`, each with a live product priced 300.00
- **WHEN** manager.dev sends `GET /api/list/catalogue/BrandSummaryReport?p.minPrice=100`
- **THEN** the items are Lumina then Sonora, each with exactly the keys brand, products and averagePrice and no `id` or `_actions`, and `truncated` is false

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

### Requirement: Delete a record
`DELETE /api/data/{feature}/{Entity}/{id}` SHALL delete that live record by the entity's delete strategy (a soft delete
for managed entities) and return 204 with no body. An id with no live record MUST return 404. When the entity has a
`kind: delete` command whose `availableWhen` is false for the record, the response MUST be 409 `notAvailable` and
nothing is written.

#### Scenario: Delete a product
- **GIVEN** product 7 that no record references, and a caller allowed to delete products
- **WHEN** the caller sends `DELETE /api/data/catalogue/Product/7`
- **THEN** the response is 204, and a following `GET /api/data/catalogue/Product/7` is 404

#### Scenario: Delete twice
- **GIVEN** product 7 already deleted
- **WHEN** a client sends `DELETE /api/data/catalogue/Product/7`
- **THEN** the response is 404

#### Scenario: Delete refused by condition
- **GIVEN** a command `DeleteOrder` with `kind: delete` and `availableWhen: { status: Draft }`, and order 3 in state Submitted
- **WHEN** a permitted caller deletes order 3
- **THEN** the response is 409 with code `notAvailable`, and order 3 is still live

### Requirement: Referenced records cannot be deleted
A delete MUST be refused with 409 `referenced` while a live record of any entity references the record through a
reference field, other than the record itself. The message SHALL name the referencing entity and how many live records
reference it.

#### Scenario: Brand in use
- **GIVEN** brand `Lumina` with id 3 and two live products of brand Lumina
- **WHEN** a permitted caller deletes brand 3
- **THEN** the response is 409 with code `referenced` whose message names Products and 2, and brand 3 is still live

#### Scenario: References from deleted records do not count
- **GIVEN** brand 3 whose only product is soft-deleted
- **WHEN** a permitted caller deletes brand 3
- **THEN** the response is 204

#### Scenario: Category used as a parent
- **GIVEN** category `Audio` with id 2 and a live category `Headphones` whose `parent` is 2
- **WHEN** a permitted caller deletes category 2
- **THEN** the response is 409 with code `referenced` naming Categories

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

### Requirement: Read-only entities refuse writes
A create, update or delete of a read-only entity MUST return 405 with code `readOnlyEntity`, field null, and a message
naming the entity, before permissions are checked and before the body is read. Reads are unchanged.

#### Scenario: Create a read-only employee
- **GIVEN** `Sales.Employee` with `readOnly: true`
- **WHEN** any caller sends `POST /api/data/sales/Employee`
- **THEN** the response is 405 with code `readOnlyEntity` and nothing is written

#### Scenario: Read a read-only employee
- **GIVEN** `Sales.Employee` with `readOnly: true` and employee 2
- **WHEN** a permitted caller sends `GET /api/data/sales/Employee/2`
- **THEN** the response is 200 with the employee

### Requirement: Disabled deletes refused
A delete of an entity whose deletes are disabled MUST return 405 with code `deleteDisabled`, field null, and a message
naming the entity, before permissions are checked. Create and update are unchanged.

#### Scenario: Delete a customer
- **GIVEN** `Sales.Customer` with no soft delete and no `delete` key, and customer 4
- **WHEN** a caller sends `DELETE /api/data/sales/Customer/4`
- **THEN** the response is 405 with code `deleteDisabled`, and customer 4 is unchanged

### Requirement: Assigned keys on create
For an entity with an assigned key, a create request SHALL carry `id`. It is required, and it MUST be a canonical key of
the entity's type within its range or `max` length (422 `required`, `type`, `outOfRange` or `maxLength` on `id`).
A key already used by a row of the table, live or not, is 422 `unique` on `id`. An update MUST NOT change the key: an
update body whose `id` differs from the record's key is 422 `readOnly` on `id`, and the same `id` is accepted.

#### Scenario: Create a territory
- **GIVEN** `Territory` with `id: { type: string, assigned: true, max: 20 }`
- **WHEN** a client posts `{ "id": "EU/WEST", "name": "Western Europe" }`
- **THEN** the response is 201 with `id` `"EU/WEST"`

#### Scenario: Missing assigned key
- **WHEN** a client posts a territory without `id`
- **THEN** the response is 422 with code `required` on `id` and nothing is inserted

#### Scenario: Duplicate assigned key
- **GIVEN** a territory `EU/WEST`
- **WHEN** a client posts another territory with `id` `"EU/WEST"`
- **THEN** the response is 422 with code `unique` on `id` and nothing is inserted

#### Scenario: Key too long
- **WHEN** a client posts a territory whose `id` has 21 characters
- **THEN** the response is 422 with code `maxLength` on `id`

#### Scenario: Update cannot change the key
- **GIVEN** a territory `EU/WEST`
- **WHEN** a client sends `PUT /api/data/sales/Territory/EU%2FWEST` with `{ "id": "EU/EAST", "name": "West" }`, then with `{ "id": "EU/WEST", "name": "West" }`
- **THEN** the first is 422 with code `readOnly` on `id` and changes nothing, and the second is 200 with key `EU/WEST` and name `West`
