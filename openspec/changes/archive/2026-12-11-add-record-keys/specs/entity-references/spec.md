# Spec Delta

## MODIFIED Requirements

### Requirement: Reference storage
A reference field SHALL be stored in the column `<field in snake_case>_id`, holding the target's key, with a
foreign key to the target table's key column. The column type MUST follow the target's key type. The column MUST be
nullable unless the field is required. A declared field whose column name equals a reference column MUST be a
storage-collision error. A reference to the entity itself MUST be allowed.

#### Scenario: Brand column
- **WHEN** the metamodel is built for the pilot model
- **THEN** Product's field `brand` maps to column `brand_id`, which references table `catalogue_brand`

#### Scenario: Column collision
- **GIVEN** entity `Product` with fields `brandId: { type: int }` and `brand: { ref: Brand }`
- **WHEN** the model is loaded
- **THEN** loading fails with a storage-collision error naming column `brand_id`

#### Scenario: Self reference
- **GIVEN** `parent: { ref: Category }` in entity `Category`
- **WHEN** the model is loaded and migrated
- **THEN** loading succeeds and a category can reference another category

#### Scenario: Reference to a uuid key
- **GIVEN** a managed entity `Parcel` with `shipper: { ref: Shipper }` and `Shipper` declaring `id: uuid`
- **WHEN** the migration is generated
- **THEN** column `shipper_id` is `uuid` on PostgreSQL and `TEXT` on SQLite, referencing the `Shipper` table

### Requirement: Reference values on write
A create request SHALL give a reference as the target's key: a JSON integer for an integer key, a JSON string in
canonical form for a uuid or string key. The server MUST check that the key belongs to a live record of the target
entity and otherwise report a 422 error on the field with code `reference`, collected together with all other field
errors.

#### Scenario: Unknown brand
- **GIVEN** no brand with id 999
- **WHEN** a client posts a product with `brand` 999 and otherwise valid values
- **THEN** the response is 422 with `{ "field": "brand", "code": "reference", "message": "Brand 999 does not exist." }` and nothing is inserted

#### Scenario: Deleted brand
- **GIVEN** a brand with id 3 whose `deletedAt` is set
- **WHEN** a client posts a product with `brand` 3
- **THEN** the response is 422 with code `reference` on `brand`

#### Scenario: Reference that is not a number
- **WHEN** a client posts a product with `brand` `"Lumina"`
- **THEN** the response is 422 with code `type` on `brand`

#### Scenario: Reference to a uuid key
- **GIVEN** a shipper with uuid key `<u>` and entity `Territory` with `shipper: { ref: Shipper }`
- **WHEN** a client posts a territory with `shipper` `"<u>"`, and another with `shipper` 5
- **THEN** the first is created with that shipper, and the second is 422 with code `type` on `shipper`

### Requirement: Reference values on read
Every response that returns a reference field directly SHALL encode it as `{ "id": <key>, "display": <string> }`, where
`id` is the target's key in its JSON form (a number for an integer key, a string otherwise) and `display` is the display
text of the target record, or as `null` when no record is referenced.

#### Scenario: Product with brand
- **GIVEN** a product whose brand is the brand `Lumina` with id 3
- **WHEN** the product is listed
- **THEN** its `brand` is `{ "id": 3, "display": "Lumina" }`

#### Scenario: Category without parent
- **GIVEN** a category `Televisions` with no parent
- **WHEN** categories are listed
- **THEN** its `parent` is `null`

#### Scenario: Territory with a uuid shipper
- **GIVEN** a territory whose shipper `Speedy Express` has uuid key `<u>`
- **WHEN** the territory is read
- **THEN** its `shipper` is `{ "id": "<u>", "display": "Speedy Express" }`
