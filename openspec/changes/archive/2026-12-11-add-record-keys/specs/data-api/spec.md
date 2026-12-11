# Spec Delta

## MODIFIED Requirements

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

## ADDED Requirements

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
