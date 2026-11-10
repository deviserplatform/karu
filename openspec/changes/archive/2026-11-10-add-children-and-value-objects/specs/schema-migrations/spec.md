# Spec Delta: schema-migrations

## MODIFIED Requirements

### Requirement: Changes still refused
The generator MUST refuse, without writing any file, a removed entity, an entity whose table name changed, a
reference cycle between new entities, a change that must address a PostgreSQL foreign key whose name
`<table>_<column>_fkey` exceeds 63 bytes, an existing entity that becomes a child of a collection, and a child entity
that leaves its collection or moves to another root. It MUST name each refused change. A refused change blocks the
whole script, including the supported changes beside it.

#### Scenario: Entity removed
- **GIVEN** a committed snapshot for Brand, Category and Product, and Brand removed from the model
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1, names `Catalogue.Brand: entity removed`, and writes no file

#### Scenario: Supported change beside a refused one
- **GIVEN** a committed snapshot for Product and Brand, a new field `ean` on Product, and Brand removed from the model
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1 naming `Catalogue.Brand`, writes no script for `ean`, and leaves the snapshot unchanged

#### Scenario: Existing entity becomes a child
- **GIVEN** a committed snapshot with entities Customer and CustomerAddress, and the model now lists CustomerAddress in Customer's `children`
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1, names `Customers.CustomerAddress: an existing entity cannot become a child`, and writes no file

## ADDED Requirements

### Requirement: Child tables in migrations
A new child collection SHALL create its child table with the owner column, foreign key and index, after the root's table, in reference order. A new root with children SHALL create the root table first. Adding or changing fields of an existing child SHALL use the alter rules for columns and keep the owner column and its values.

#### Scenario: Collection added to an existing root
- **GIVEN** a committed snapshot for Customer only, and the model adds `aggregate: true`, `children: { addresses: CustomerAddress }` and the entity CustomerAddress
- **WHEN** the generated script is applied on SQLite, and on PostgreSQL when a test server is available
- **THEN** every customer row is kept and `customers_customer_address` exists with `customer_id` referencing `customers_customer`

#### Scenario: Field added to a child
- **GIVEN** a migrated database with addresses, and CustomerAddress gains an optional field `note`
- **WHEN** the generated script is applied
- **THEN** every address keeps its id, owner and values, and `note` is NULL
