# Spec Delta

## MODIFIED Requirements

### Requirement: Create a record
`POST /api/data/{feature}/{Entity}` with a JSON object of field values SHALL validate it, insert one record
and return 201 with the stored record including its new `id`.

#### Scenario: Create a product
- **GIVEN** brand `Lumina` with id 3 and category `Televisions` with id 5
- **WHEN** a client posts `{ "sku": "TV-55-OLED", "name": "55\" OLED TV", "brand": 3, "category": 5, "price": "1299.00", "warrantyMonths": 24 }`
- **THEN** the response is 201 with that record, a numeric `id`, `status` `"Draft"` and `brand` `{ "id": 3, "display": "Lumina" }`, and a following list contains it

### Requirement: Update one record
`PUT /api/data/{feature}/{Entity}/{id}` with a JSON object SHALL replace every declared field of that live record
except its state fields, with the create rules: a field left out becomes null, and `required` still applies. It SHALL
return 200 with the stored record. An id with no live record MUST return 404, and nothing is written.

#### Scenario: Change a price
- **GIVEN** product 7 with price `"1299.00"`
- **WHEN** a client sends `PUT /api/data/catalogue/Product/7` with all its fields except `status` and `price` `"1199.00"`
- **THEN** the response is 200 with `price` `"1199.00"` and `id` 7, and a following read returns the new price

#### Scenario: Required field left out
- **WHEN** a client sends a PUT for product 7 without `name`
- **THEN** the response is 422 with `{ "field": "name", "code": "required" }` and product 7 is unchanged

#### Scenario: Update a missing record
- **WHEN** a client sends `PUT /api/data/catalogue/Product/999` with valid fields and no product 999 exists
- **THEN** the response is 404 and no record is inserted

### Requirement: Error body shape
Every 400, 401, 403, 404, 409 and 422 response SHALL have the body `{ errors: [{ field, code, message }] }`, where
`field` is null for errors that do not belong to one field and `code` is a stable identifier such as `required`,
`maxLength`, `unique`, `unauthenticated`, `forbidden`, `notAvailable` or `referenced`.

#### Scenario: Missing required field
- **WHEN** a client posts a product without `name`
- **THEN** the body contains `{ "field": "name", "code": "required", "message": "Name is required." }`

#### Scenario: Malformed JSON
- **WHEN** a client posts a body that is not valid JSON
- **THEN** the response is 400 with one error whose `field` is null

#### Scenario: Refused command
- **WHEN** a permitted caller runs a command that the record's state does not allow
- **THEN** the response is 409 with one error whose `field` is null and whose `code` is `notAvailable`

## ADDED Requirements

### Requirement: Delete a record
`DELETE /api/data/{feature}/{Entity}/{id}` SHALL soft-delete that live record and return 204 with no body. An id with
no live record MUST return 404. When the entity has a `kind: delete` command whose `availableWhen` is false for the
record, the response MUST be 409 `notAvailable` and nothing is written.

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
