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
Responses SHALL encode int and id as JSON numbers, bool as true or false, string and enum as strings, date as
`yyyy-MM-dd`, datetime as ISO 8601 UTC with `Z`, decimal as a string with exactly the field's scale digits, so no
decimal passes through a binary floating-point number in a client, and a reference as `{ id, display }` or null.

#### Scenario: Price as string
- **GIVEN** a product with price 1299
- **WHEN** it is listed
- **THEN** its `price` is the JSON string `"1299.00"`

#### Scenario: Reference as object
- **GIVEN** a product of brand `Lumina` with id 3
- **WHEN** it is listed
- **THEN** its `brand` is `{ "id": 3, "display": "Lumina" }`

### Requirement: Create a record
`POST /api/data/{feature}/{Entity}` with a JSON object of field values SHALL validate it, insert one record
and return 201 with the stored record including its new `id`.

#### Scenario: Create a product
- **GIVEN** brand `Lumina` with id 3 and category `Televisions` with id 5
- **WHEN** a client posts `{ "sku": "TV-55-OLED", "name": "55\" OLED TV", "brand": 3, "category": 5, "price": "1299.00", "warrantyMonths": 24, "status": "Draft" }`
- **THEN** the response is 201 with that record, a numeric `id` and `brand` `{ "id": 3, "display": "Lumina" }`, and a following list contains it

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
Every 400, 404 and 422 response SHALL have the body `{ errors: [{ field, code, message }] }`, where `field` is
null for errors that do not belong to one field and `code` is a stable identifier such as `required`,
`maxLength` or `unique`.

#### Scenario: Missing required field
- **WHEN** a client posts a product without `name`
- **THEN** the body contains `{ "field": "name", "code": "required", "message": "Name is required." }`

#### Scenario: Malformed JSON
- **WHEN** a client posts a body that is not valid JSON
- **THEN** the response is 400 with one error whose `field` is null
