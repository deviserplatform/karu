# entity-references Specification

## Purpose
Lets one entity point to another by name, so the model can express relations such as a product's brand. Covers
declaring and resolving references at load, storing them, checking them on write, reading them back with a
display text, and looking up candidate records.

## Requirements

### Requirement: Reference field declaration
A field SHALL declare `ref: <Entity>` or `ref: <Feature>.<Entity>` instead of `type`, and MAY declare `required`.
A reference field MUST NOT declare `type`, `unique`, `min`, `max`, `values`, `precision` or `scale`; each such key
MUST be an error at that key.

#### Scenario: Product brand as a reference
- **GIVEN** `brand: { ref: Brand, required: true }` in entity `Product` and an entity `Brand` in the same feature
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Reference with a type
- **GIVEN** `brand: { ref: Brand, type: string }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `type` saying a field declares either `type` or `ref`

#### Scenario: Unique reference
- **GIVEN** `brand: { ref: Brand, unique: true }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `unique` saying it does not apply to reference fields

### Requirement: References resolved at load
The loader SHALL resolve every `ref` when the model is loaded. An unqualified name MUST resolve only to an entity
of the same feature; `<Feature>.<Entity>` MUST resolve to an entity of the named feature. An unresolved name MUST
be an error at the value that suggests the closest entity name, or the qualified name when the entity exists in
another feature.

#### Scenario: Misspelt reference
- **GIVEN** `brand: { ref: Brnd }` and an entity `Brand` in the same feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Brnd` saying no entity `Brnd` exists and asking "did you mean 'Brand'?"

#### Scenario: Unqualified cross-feature reference
- **GIVEN** a feature `orders` with `customer: { ref: Customer }` and the entity `Customer` only in feature `customers`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Customer` telling the author to write `Customers.Customer`

#### Scenario: Qualified reference
- **GIVEN** a feature `orders` with `customer: { ref: Customers.Customer }` and feature `customers` declaring `Customer`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Reference to a query
- **GIVEN** `product: { ref: AllProducts }` where `AllProducts` is a query of the same feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `AllProducts` saying a reference must name an entity, and `AllProducts` is a query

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

### Requirement: Display text convention
The display text of a record SHALL be the value of its field `name` when the entity declares a string field
`name`; otherwise the value of its first declared string field; otherwise its id as text. A null display value
MUST be shown as the id as text. The model has no keyword to choose another field.

#### Scenario: Entity with a name
- **WHEN** a product is listed
- **THEN** the display text of its brand is the brand's `name`

#### Scenario: Entity without a name field
- **GIVEN** an entity `Voucher` with fields `code: { type: string }` and `amount: { type: decimal }`
- **WHEN** a record referencing voucher 7 with code `SPRING` is listed
- **THEN** the reference's display text is `SPRING`

#### Scenario: Entity without a string field
- **GIVEN** an entity `Slot` with only `number: { type: int }`
- **WHEN** a record referencing slot 12 is listed
- **THEN** the reference's display text is `12`

### Requirement: Lookup endpoint
`GET /api/lookup/{feature}/{Entity}` SHALL return `{ items: [{ id, display }], total }` for live records of the
entity, ordered by display text, then id. Parameter `q` MUST keep only records whose display text contains it
(ADR-0002 `contains` rules), or, when the display text is the id, equal the id; `size` defaults to 20, maximum 100. An unknown entity MUST return 404.

#### Scenario: Brands for a picker
- **GIVEN** brands `Sonora`, `Lumina` and `Lumen`, and `Lumen` is deleted
- **WHEN** a client sends `GET /api/lookup/catalogue/Brand`
- **THEN** the items are `Lumina` then `Sonora`, each with its id, and `total` is 2

#### Scenario: Search text
- **GIVEN** brands `Lumina` and `Sonora`
- **WHEN** a client sends `GET /api/lookup/catalogue/Brand?q=lum`
- **THEN** the only item is `Lumina`

#### Scenario: Wildcard in search text
- **GIVEN** brands `Lumina` and `100% Audio`
- **WHEN** a client sends `GET /api/lookup/catalogue/Brand?q=%25` (the text `%`)
- **THEN** the only item is `100% Audio`

#### Scenario: Invalid size
- **WHEN** a client sends `GET /api/lookup/catalogue/Brand?size=500`
- **THEN** the response is 400 with an error naming `size`

### Requirement: Reference condition declaration
A reference field of an entity or child entity MAY declare `refWhen: <condition>`, an ADR-0002 condition on the target's fields and reference paths. A parameter in it, `refWhen` on a field that is not a reference or on a command input, and a path the target does not have MUST be KARU340.

#### Scenario: Active products only
- **GIVEN** CartLine with `product: { ref: Catalogue.Product, refWhen: { status: Active } }`
- **WHEN** the metamodel is built
- **THEN** `product` has the reference condition `status = Active` on Product

#### Scenario: Unknown target field
- **GIVEN** `product: { ref: Catalogue.Product, refWhen: { state: Active } }` and Product with the field `status`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU340 at `state`, asking "did you mean 'status'?"

#### Scenario: Parameter in a reference condition
- **GIVEN** `refWhen: { status: { param: wanted } }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU340 at `param`, saying a reference condition has no parameters

### Requirement: Reference conditions checked when the reference is set
A reference with `refWhen` SHALL be checked, after liveness and ownership, whenever it is set or changed: on create, on an update or handler change that changes it, on a new or re-linked child item, on a collection command's added item, and on trusted platform writes. A target that does not match MUST be the error `reference` saying "<Target> <id> is not available.". An unchanged reference SHALL NOT be checked.

#### Scenario: Add a discontinued product
- **GIVEN** an open cart and product 4 with `status` Discontinued
- **WHEN** the owner runs AddItem with product 4
- **THEN** the response is 422 with `reference` at `product`, saying "Product 4 is not available.", and the cart is unchanged

#### Scenario: Product discontinued after it was added
- **GIVEN** a cart line for product 4, added while it was Active, and product 4 now Discontinued
- **WHEN** the owner runs AddItem with product 4 (merged into the line) and then RemoveItem for another product
- **THEN** both succeed, because the line's reference does not change

#### Scenario: Nested create by a handler
- **GIVEN** that cart
- **WHEN** the owner places the order and the handler creates the Order with a line for product 4
- **THEN** the response is 422 with a `handler` error saying "Product 4 is not available.", and nothing is written

#### Scenario: Same answers on every provider
- **WHEN** the scenarios above run on SQLite and on PostgreSQL
- **THEN** the responses are equal

### Requirement: No reference to a composite-keyed entity
A reference field (`ref: <Entity>`) MUST NOT resolve to an entity that declares `key:`. The violation MUST be an
error at the reference value naming the target and saying it has a composite key and cannot be referenced.

#### Scenario: Reference to a composite entity
- **GIVEN** `OrderLine` with `key: [order, product]` and a field `line: { ref: OrderLine }` on another entity
- **WHEN** the model is loaded
- **THEN** loading fails at `OrderLine` saying it has a composite key and cannot be referenced

#### Scenario: Reference to a single-key entity still works
- **GIVEN** `Order` with a default id and a field `order: { ref: Order }` on `OrderLine`
- **WHEN** the model is loaded
- **THEN** loading succeeds
