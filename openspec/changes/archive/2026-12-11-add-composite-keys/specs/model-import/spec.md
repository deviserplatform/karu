# Spec Delta

## MODIFIED Requirements

### Requirement: Tables that cannot be mapped yet
A table whose primary key is not a single integer, uuid or string column and not a composite key handled by the
composite-key requirements below, or that has no primary key and no single-column integer unique index, SHALL be
left out of the generated files with a warning naming the table and why.

#### Scenario: String key
- **GIVEN** a table `countries` with `code char(2) PRIMARY KEY`
- **WHEN** the import runs
- **THEN** `Countries` has `id: { type: string, assigned: true, max: 2 }`, and its storage entry holds `id: { column: code, type: char(2) }` on PostgreSQL

#### Scenario: Composite key
- **GIVEN** a table `order_details` with `PRIMARY KEY (order_id, product_id)` that another imported table references
- **WHEN** the import runs
- **THEN** `OrderDetail` is written `readOnly: true` with a warning saying its composite key cannot be referenced
  (the unreferenced case is in "Composite primary keys on import" below)

#### Scenario: No key at all
- **GIVEN** a table `audit_log` without a primary key and without a unique index
- **WHEN** the import runs
- **THEN** no entity is written for `audit_log`, and a warning says it has no column that identifies one row

#### Scenario: Key of an unsupported type
- **GIVEN** a table `snapshots` whose primary key column is `taken_at timestamp`
- **WHEN** the import runs
- **THEN** no entity is written for `snapshots`, and a warning says a timestamp key cannot be mapped

## ADDED Requirements

### Requirement: Composite primary keys on import
A table whose primary key has two or more columns, each importable as `int`, `string`, `uuid` or a foreign key to an
already-imported single-key table, SHALL be written with `key: [...]` in key column order when no other imported
table's foreign key references it. When another imported table does reference it, the table instead stays `readOnly`
with a warning naming the referencing table and saying a composite key cannot be referenced yet.

#### Scenario: Composite key with no referencing table
- **GIVEN** a table `order_details` with `PRIMARY KEY (order_id, product_id)`, both foreign keys to already-imported
  single-key tables, and no other table referencing `order_details`
- **WHEN** the import runs
- **THEN** `OrderDetail` is written with `key: [order, product]`, and both are references

#### Scenario: Composite key that is itself referenced
- **GIVEN** the same table, and another imported table with a foreign key to `order_details`
- **WHEN** the import runs
- **THEN** `OrderDetail` is written `readOnly: true` with a warning saying its composite key cannot be referenced

### Requirement: Foreign keys to a composite key on import
A foreign key whose target table has a composite primary key SHALL become plain fields (one per target key column,
not a reference), with a warning naming the table and the target.

#### Scenario: Reference to a composite-keyed table
- **GIVEN** a table `order_detail_notes` with a foreign key `(order_id, product_id)` to `order_details`
- **WHEN** the import runs
- **THEN** `OrderDetailNote` gets plain fields `orderId` and `productId`, not a reference, with a warning
