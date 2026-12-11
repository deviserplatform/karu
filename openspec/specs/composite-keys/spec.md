# composite-keys Specification

## Purpose
Lets an entity that no other entity references declare a natural key of its own fields, in key order, instead of the
surrogate `id`, and defines how that composite key is built, matched and stored on every read, write and platform
path.

## Requirements

### Requirement: Composite key declaration
An entity MAY declare `key: [field, ...]` instead of `id:`, naming two or more of its own fields in key order. Each
named field MUST be required, non-computed, and of type `int`, `string` (with `max`), `uuid`, or a reference to an
entity whose own key has one part. A `date`, `datetime`, `decimal`, `bool` or `enum` field named in `key` MUST be
KARU342. An entity MUST NOT declare both `id:` and `key:`.

#### Scenario: Order line keyed by order and product
- **GIVEN** `OrderLine` with `key: [order, product]`, `order: Order` and `product: Product` both required
- **WHEN** the model is loaded
- **THEN** loading succeeds and `OrderLine`'s key has two parts, `order` then `product`

#### Scenario: Date part refused
- **GIVEN** an entity with `key: [date, warehouse]` where `date` is of type `date`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU342 at `date` naming the allowed key part types

#### Scenario: Both id and key declared
- **GIVEN** an entity with both `id: int` and `key: [a, b]`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU342 saying an entity declares either `id` or `key`, not both

### Requirement: Composite key fields are assigned and read-only
Every part of a composite key MUST be given by the caller on create; Karu generates no part of a composite key. A
write that changes any key field of a live record MUST be refused as 422 `readOnly` at that field.

#### Scenario: Create requires every key part
- **GIVEN** `OrderLine` keyed by `[order, product]`
- **WHEN** a client posts an order line without `product`
- **THEN** the response is 422 with `{ "field": "product", "code": "required" }` and nothing is written

#### Scenario: Update cannot change a key part
- **GIVEN** a live order line for order 10248, product 11
- **WHEN** a client sends an update with `product` 72 and the same `order`
- **THEN** the response is 422 with `{ "field": "product", "code": "readOnly" }` and the row is unchanged

### Requirement: No entity may reference a composite-keyed entity
A reference field, a query `from`, a command or approval `on`, and a child collection's entity MUST NOT name an
entity that declares `key:`. Each MUST be a positioned error naming the entity and that it has a composite key.

#### Scenario: Reference to a composite entity refused
- **GIVEN** `OrderLine` with `key: [order, product]` and a field `line: { ref: OrderLine }` on another entity
- **WHEN** the model is loaded
- **THEN** loading fails at `OrderLine` saying it has a composite key and cannot be referenced

#### Scenario: Approval on a composite entity refused
- **GIVEN** `OrderLine` with `key: [order, product]` and an approval rule `on: OrderLine`
- **WHEN** the model is loaded
- **THEN** loading fails at `OrderLine` saying approval rules are refused on a composite-keyed entity

### Requirement: A composite-keyed entity has no children of its own
An entity that declares `key:` MUST NOT declare `children:`, and MUST NOT be named as the `entity` of another
entity's child collection unless it is itself the collection's child (a composite-keyed entity may be a child of a
single-key root). Each violation MUST be a positioned error.

#### Scenario: Composite entity with children refused
- **GIVEN** `OrderLine` with `key: [order, product]` and `children: { notes: OrderLineNote }`
- **WHEN** the model is loaded
- **THEN** loading fails at `children` saying a composite-keyed entity cannot own children

#### Scenario: Composite entity as a child of a single-key root
- **GIVEN** `Order` with a default id and `children: { lines: OrderLine }`, and `OrderLine` with `key: [order, product]`
- **WHEN** the model is loaded
- **THEN** loading succeeds and `OrderLine` is a child of `Order`

### Requirement: Composite key reads
A get-by-key of a composite-keyed entity SHALL match every key column with `AND`, each compared with its own storage
form. The default sort tie-break SHALL append every key column, in key order, after any other sort field.

#### Scenario: Get an order line by its composite key
- **GIVEN** a live order line for order 10248, product 11
- **WHEN** a client reads it by its composite key `10248,11`
- **THEN** the SQL matches `order_id = @order AND product_id = @product`, and the response is that order line

#### Scenario: Sort tie-break on two columns
- **GIVEN** order lines sorted by quantity, with ties
- **WHEN** the list query is compiled
- **THEN** the ORDER BY ends with the order column then the product column, both ascending

### Requirement: Composite key writes
An `INSERT` of a composite-keyed entity SHALL include every key column as given. An `UPDATE`, a soft delete and a
hard delete SHALL match every key column, ANDed, plus the live condition where one applies. `AggregateWriter` and a
collection command SHALL match the rows of a composite child entity by every key column, never by one.

#### Scenario: Insert names every key column
- **WHEN** a client creates an order line for order 10248, product 11, quantity 5
- **THEN** the INSERT statement names both `order_id` and `product_id` with the given values

#### Scenario: Update matches both columns
- **GIVEN** a live order line for order 10248, product 11
- **WHEN** its quantity is updated
- **THEN** the UPDATE's WHERE clause is `order_id = @order AND product_id = @product AND <live condition>`

#### Scenario: Aggregate child matched by both columns
- **GIVEN** `Order` 10248 with children `OrderLine`, keyed by `[order, product]`
- **WHEN** a client updates order 10248 and removes the line for product 11 by leaving it out of the submitted array
- **THEN** the soft-delete statement matches `order_id = 10248 AND product_id = 11`, and no other line is touched

### Requirement: Composite keys in platform records
Audit entries, notifications and idempotent command requests for a composite-keyed record SHALL store the
`RecordKey` composite text in `record_key` (`add-record-keys` ADR-0045), exactly as a single-part key does.

#### Scenario: Audit entry for an order line
- **GIVEN** a live order line for order 10248, product 11 is updated
- **THEN** the audit entry's `record_key` is `10248,11`
