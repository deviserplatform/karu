# Spec Delta

## MODIFIED Requirements

### Requirement: Mapped entities are complete
A mapped entity MUST list `table`, every stored field (plain, reference, stored computed and snapshot fields), every
part of a value-object field, and `owner` when it is a child entity. An entity with `id:` MUST list `id` (its single
key); an entity with `key:` MUST NOT list `id`, and each of its key fields is listed in `columns:` like any other
stored field. Nothing falls back to a derived name. Each omission MUST be KARU716 at the entity key naming the
entity, the missing item and the file.

#### Scenario: Field not listed
- **GIVEN** a mapped `Customer` with fields `companyName` and `city`, and `columns` holding only `companyName`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU716 at `Customer` in `infra/storage/sales.yaml` saying field `city` has no column

#### Scenario: Value-object part not listed
- **GIVEN** a mapped `Customer` with a value field `billing` of a value object with parts `line1` and `city`, and `columns` holding `billing: { line1: Address }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU716 saying part `billing.city` has no column

#### Scenario: Missing table and id
- **GIVEN** a storage entry `Order: { mode: mapped, columns: { ... } }` without `table` and `id`
- **WHEN** the model is loaded
- **THEN** loading fails with two KARU716 errors at `Order`, one naming `table` and one naming `id`

#### Scenario: Child without owner
- **GIVEN** a mapped aggregate root `Order` with a mapped child entity `OrderNote` whose entry has no `owner`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU716 at `OrderNote` saying the owner column is missing

#### Scenario: Composite-keyed entity has no id entry
- **GIVEN** a mapped `OrderLine` with `key: [order, product]` in the application model, and a storage entry with
  `id: { column: OrderID }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU716 at `id` saying a composite-keyed entity has no `id:` entry; its key columns go
  in `columns:`

#### Scenario: Composite-keyed entity's key columns listed as ordinary columns
- **GIVEN** a mapped `OrderLine` with `key: [order, product]`, and a storage entry with no `id:` and `columns: { order: OrderID, product: ProductID, quantity: Quantity }`
- **WHEN** the model is loaded
- **THEN** loading succeeds, and `OrderLine`'s table has no declared `id` column; `order` maps to `OrderID` and `product` to `ProductID`

## ADDED Requirements

### Requirement: Composite key columns of a mapped entity
`MappedSchemaCheck` SHALL compare a composite-keyed entity's key columns, in key order, with the live table's primary
key or a unique index covering exactly those columns in that order. A mismatch in membership or order MUST be an
error naming the entity, the expected order and the table's actual primary key or unique index.

#### Scenario: Composite key matches the primary key
- **GIVEN** `OrderLine` with `key: [order, product]` mapped to `OrderID, ProductID` and a table whose primary key is
  `(OrderID, ProductID)` in that order
- **WHEN** the mapped schema check runs
- **THEN** it reports no error for `OrderLine`

#### Scenario: Primary key in the wrong order
- **GIVEN** the same mapping, but the table's primary key is `(ProductID, OrderID)`
- **WHEN** the mapped schema check runs
- **THEN** it reports an error naming `OrderLine`, saying the key order does not match the table's primary key
