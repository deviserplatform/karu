# Spec Delta: data-api

## MODIFIED Requirements

### Requirement: Read one record
`GET /api/data/{feature}/{Entity}/{id}` SHALL return 200 with the live record of that id, in the shape of a list
item, plus, for an aggregate root, each child collection as an array of its live children. When the id is not a
positive whole number, or no live record has it (never created or soft-deleted), the response MUST be 404 with an
error naming the entity and the id.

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
