# aggregates Specification

## Purpose
Lets an entity be an aggregate root that owns child collections, which are read, validated, written and soft-deleted
only together with the root, in one transaction.

## Requirements

### Requirement: Aggregate and child collection declaration
An entity with `aggregate: true` SHALL accept `children:` keyed by camelCase collection names, each an entity name or `{ entity, readonlyWhen }`. The child MUST be an entity of the same feature that is not an aggregate, belongs to no other collection and declares no field named like the owner field. Violations MUST be positioned errors.

#### Scenario: Customer with addresses
- **GIVEN** Customer with `aggregate: true` and `children: { addresses: CustomerAddress }`
- **WHEN** the model loads
- **THEN** the metamodel shows Customer with the collection `addresses` of `Customers.CustomerAddress`, and CustomerAddress with owner Customer

#### Scenario: Children without aggregate
- **GIVEN** an entity declaring `children` without `aggregate: true`
- **WHEN** the model loads
- **THEN** loading fails at `children` saying the entity needs `aggregate: true`

#### Scenario: Nested children
- **GIVEN** CustomerAddress, a child of Customer, declaring `aggregate: true` and its own `children`
- **WHEN** the model loads
- **THEN** loading fails saying a child entity cannot own children

#### Scenario: Child in two collections
- **GIVEN** two collections, of Customer and of Supplier, both naming CustomerAddress
- **WHEN** the model loads
- **THEN** loading fails naming both collections

### Requirement: Child entities are owned
A child entity MUST NOT be the target of a reference field, the `from` of a query, the `on` of a command or approval, a permission entry, the entity of a state machine, or named by a UI page or navigation item, and MUST NOT declare its own `readonlyWhen`; each is a positioned error. A child MAY declare `rules` and computed fields.

#### Scenario: Reference to a child
- **GIVEN** a field `homeAddress: { ref: CustomerAddress }` on another entity
- **WHEN** the model loads
- **THEN** loading fails at `CustomerAddress` saying child entities are reached through their root `Customer`

#### Scenario: Command on a child
- **GIVEN** a command with `on: CustomerAddress`
- **WHEN** the model loads
- **THEN** loading fails at `CustomerAddress` naming the root `Customer`

### Requirement: Owner storage
A child's table SHALL have an owner column `<root>_id` (the root's name in snake case), NOT NULL, referencing the root's table, with an index. The owner MUST NOT appear in record JSON, UI metadata or extension records.

#### Scenario: Address table
- **WHEN** the first migration is generated for Customer and CustomerAddress
- **THEN** `customers_customer_address` has `customer_id` NOT NULL referencing `customers_customer` (`id`), indexed, and is created after `customers_customer`

### Requirement: No endpoints for child entities
Every data, list, lookup and command route that names a child entity SHALL answer 404 with an error naming the entity and its root.

#### Scenario: Direct read of a child
- **WHEN** a client sends `GET /api/data/customers/CustomerAddress/1`
- **THEN** the response is 404 naming `customers/CustomerAddress` and saying it is read through `customers/Customer`

### Requirement: Children in the root's record
Reading one root SHALL return each collection as an array of its live children ordered by id, each in the record JSON shape without the owner. List rows, query rows and lookups MUST NOT carry collections. Read permission on the root SHALL cover its children.

#### Scenario: Customer with two addresses
- **GIVEN** customer 4 with live addresses `Home` and `Office` and one soft-deleted address
- **WHEN** a client reads `GET /api/data/customers/Customer/4`
- **THEN** `addresses` holds `Home` then `Office`, each with `id`, `label`, `address` and `preferred`, and no `customer` key

#### Scenario: List rows without collections
- **WHEN** a client lists customers
- **THEN** no row has an `addresses` key

### Requirement: Create a root with children
A POST of a root SHALL accept each collection as an array of child objects without `id`, validate root and children, and insert all in one transaction. A child item with an `id` MUST be 422 `readOnly` at `<collection>[<n>].id`. Any error MUST store nothing.

#### Scenario: Customer and two addresses
- **WHEN** a permitted caller posts a valid customer with two addresses
- **THEN** the response is 201 with the customer and both addresses with new ids, in posted order

#### Scenario: Invalid child
- **WHEN** a customer is posted whose second address has no `label`
- **THEN** the response is 422 with `{ "field": "addresses[1].label", "code": "required" }`, and neither the customer nor any address is stored

### Requirement: Update a root with children
A PUT that includes a collection SHALL replace it: an item with `id` updates that live child of this root, an item without `id` creates one, and every omitted child is soft-deleted. An `id` that is no live child of this root MUST be 422 `notFound` at `<collection>[<n>].id`. A PUT without the collection key MUST leave its children unchanged.

#### Scenario: Edit, add and remove in one save
- **GIVEN** customer 4 with addresses 10 `Home` and 11 `Office`
- **WHEN** a PUT carries `addresses: [ { "id": 10, "label": "Home (new)", ... }, { "label": "Depot", ... } ]`
- **THEN** address 10 is updated, a new address `Depot` exists, address 11 is soft-deleted, and the response shows `Home (new)` and `Depot`

#### Scenario: Collection left out
- **GIVEN** customer 4 with two addresses
- **WHEN** a PUT changes `name` and has no `addresses` key
- **THEN** both addresses are unchanged

#### Scenario: Another root's child
- **GIVEN** address 20 belonging to customer 5
- **WHEN** a PUT of customer 4 lists `{ "id": 20, ... }`
- **THEN** the response is 422 with `{ "field": "addresses[0].id", "code": "notFound" }` and nothing changes

### Requirement: One transaction for root and children
Field rules, references, stored calculations and rules of the root and of every child SHALL be checked before any write. Every error SHALL be returned in collection order. A failure in any part, including a child rule, subscriber or database error, MUST roll back the root and all children.

#### Scenario: Child rule refuses
- **GIVEN** a child rule that refuses an address in country `XX`
- **WHEN** a PUT changes the root's name and adds an address in `XX`
- **THEN** the response is 422 at `addresses[<n>]` and neither the name nor any address changes

#### Scenario: Same results on every provider
- **WHEN** the create, update and refusal scenarios run on SQLite and on PostgreSQL
- **THEN** the responses and stored rows are equal

### Requirement: Read-only child collections
A collection's `readonlyWhen` SHALL be an ADR-0002 condition on the root, checked at load and evaluated on the stored root before the write. While it is true, a write that adds, changes or removes a child MUST be 409 `notAvailable` at the collection, and records SHALL carry `_readOnly` listing it.

#### Scenario: Blocked customer
- **GIVEN** `addresses: { entity: CustomerAddress, readonlyWhen: { status: Blocked } }` and customer 4 in state Blocked
- **WHEN** a PUT adds an address
- **THEN** the response is 409 `notAvailable` with field `addresses` and nothing changes

#### Scenario: Unchanged collection still saves
- **GIVEN** customer 4 in state Blocked
- **WHEN** a PUT changes `name` and sends `addresses` exactly as read
- **THEN** the response is 200

#### Scenario: Flag on the record
- **WHEN** customer 4 in state Blocked is read
- **THEN** the record has `_readOnly: ["addresses"]`, and an Active customer's record has no `_readOnly`

### Requirement: Soft-delete cascade
Deleting a root SHALL soft-delete its live children in the same transaction with the same `deletedAt`, after the referenced check. A record referenced by a live record, including a live child of another root, MUST still be refused with 409 `referenced`.

#### Scenario: Delete a customer
- **GIVEN** customer 4 with two live addresses and a caller allowed to delete customers
- **WHEN** the caller deletes customer 4
- **THEN** the response is 204, customer 4 and both addresses have the same `deleted_at`, and a read of customer 4 is 404

#### Scenario: Cascade rolls back
- **GIVEN** an explicit delete command on Customer whose subscriber fails
- **WHEN** customer 4 is deleted
- **THEN** customer 4 and its addresses stay live

#### Scenario: Product referenced by a line
- **GIVEN** a live order line, a child of a live order, that references product 7
- **WHEN** a permitted caller deletes product 7
- **THEN** the response is 409 `referenced` naming Order lines and 1

### Requirement: Unique keys in a collection
When a collection declares a `key`, two live items of one root MUST NOT have the same key value. Every save that proposes the collection (data API create and update, a handler's collection change, a collection command) MUST refuse a duplicate with 422 `duplicateKey` at `<collection>[<n>].<key>` of the later item, and write nothing.

#### Scenario: Product listed twice in an update
- **GIVEN** a cart whose `lines` are keyed by `product`
- **WHEN** a PUT carries `lines: [ { "product": 5, "quantity": 1 }, { "product": 5, "quantity": 2 } ]`
- **THEN** the response is 422 with `{ "field": "lines[1].product", "code": "duplicateKey" }` and nothing changes

#### Scenario: Handler duplicates a key
- **GIVEN** the same cart
- **WHEN** a handler returns `SetChildren("lines", ...)` with two items for product 5
- **THEN** the command fails as an extension failure and nothing is written

### Requirement: A composite-keyed entity may be a child
A composite-keyed entity (`key: [...]`) MAY be named as the entity of a root's child collection, even though it is
not a target of ordinary references. It MUST NOT itself declare `children:`. When one of its key parts is a
reference to the collection's root, that part IS the owner: the child gets no separate hidden owner column, the
reference field is an ordinary visible key field, and it is still excluded from the collection's JSON the way a
plain owner field is on every other child.

#### Scenario: Order line as a composite child
- **GIVEN** `Order` (default id) with `children: { lines: OrderLine }`, and `OrderLine` with `key: [order, product]`
  and `order: { ref: Order }`
- **WHEN** the model is loaded
- **THEN** loading succeeds; `OrderLine` has no separate owner column, and `order` is both its owner and the first
  part of its key

#### Scenario: Composite child cannot own children
- **GIVEN** `OrderLine` with `key: [order, product]` named as a child, and `OrderLine` declaring `children: { notes: OrderLineNote }`
- **WHEN** the model is loaded
- **THEN** loading fails at `children` saying a composite-keyed entity cannot own children

### Requirement: Composite child rows are matched by every key column
Reading, updating, soft-deleting and cascading a composite-keyed child collection SHALL match a row by every key
column, not by a single id. An item in a submitted collection is the live child whose full key (owner part plus every
other key part) equals the item's, never by position.

#### Scenario: Update one line among several
- **GIVEN** order 10248 with lines for products 11 and 42
- **WHEN** a PUT changes the quantity of the line for product 11 and leaves the line for product 42 as read
- **THEN** only the row matching `order_id = 10248 AND product_id = 11` is updated

#### Scenario: Omitted line is soft-deleted by its full key
- **GIVEN** order 10248 with lines for products 11 and 42
- **WHEN** a PUT lists only the line for product 11
- **THEN** the line matching `order_id = 10248 AND product_id = 42` is soft-deleted, and no other order's rows are touched
