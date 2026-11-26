# Spec Delta: schema-migrations

## MODIFIED Requirements

### Requirement: Changes still refused
The generator MUST refuse, without writing any file, a removed entity, an entity whose table name changed, a
reference cycle between new entities, a change that must address a PostgreSQL foreign key whose name
`<table>_<column>_fkey` exceeds 63 bytes, an existing entity that becomes a child of a collection without already
holding a required reference to its root under the owner field's name, and a child entity that leaves its collection
or moves to another root. It MUST name each refused change. A refused change blocks the whole script, including the
supported changes beside it.

#### Scenario: Entity removed
- **GIVEN** a committed snapshot for Brand, Category and Product, and Brand removed from the model
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1, names `Catalogue.Brand: entity removed`, and writes no file

#### Scenario: Supported change beside a refused one
- **GIVEN** a committed snapshot for Product and Brand, a new field `ean` on Product, and Brand removed from the model
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1 naming `Catalogue.Brand`, writes no script for `ean`, and leaves the snapshot unchanged

#### Scenario: Existing entity becomes a child
- **GIVEN** a committed snapshot with entities Customer and CustomerAddress, CustomerAddress without a `customer` reference, and the model now lists CustomerAddress in Customer's `children`
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1, names `Customers.CustomerAddress: an existing entity cannot become a child unless it has a required reference 'customer' to its root`, and writes no file

## ADDED Requirements

### Requirement: Existing reference becomes the owner column
The generator SHALL accept an existing entity that becomes a child when its table already holds a required reference to the root under the owner field's name. That column, its NOT NULL constraint, foreign key and index MUST become the owner column unchanged, and the entity's other fields MUST be diffed as usual.

#### Scenario: Order lines fold into the order
- **GIVEN** a committed snapshot where `Sales.OrderLine` has a required reference `order` to `Sales.Order`
- **WHEN** the model lists OrderLine in Order's `children` and `karu migrations add` runs
- **THEN** the script keeps `order_id` and its index and applies only the entity's other field changes
