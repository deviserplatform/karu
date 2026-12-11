# Spec Delta

## ADDED Requirements

### Requirement: Declared ids in managed tables
A managed entity with `id:` SHALL get a key column of its type: `bigint` / `INTEGER` for int, `uuid` / `TEXT` for
uuid, `text COLLATE "C"` / `TEXT` with a length check for string. A generated uuid id gets a database default that
makes a random lowercase uuid; an assigned id has no default or identity. Reference columns take the target's key type.

#### Scenario: Uuid entity on both dialects
- **GIVEN** a new managed entity `Shipper` with `id: uuid`
- **WHEN** `karu migrations add` runs
- **THEN** the PostgreSQL script declares `"id" uuid PRIMARY KEY DEFAULT gen_random_uuid()` and the SQLite script a `TEXT` primary key with a default expression, and inserting a row without `id` stores a lowercase uuid on both

#### Scenario: Assigned string entity
- **GIVEN** a new managed entity `Region` with `id: { type: string, assigned: true, max: 10 }`
- **WHEN** `karu migrations add` runs
- **THEN** the `id` column is a text primary key without a default and with a check that its length is 1 to 10

### Requirement: Snapshot records declared ids only
The model snapshot SHALL record an entity's key type, assignment and `max` only when the entity declares `id:` with
something other than the default, and a reference column's target key type only when it is not int. A model without
`id:` MUST produce a byte-identical snapshot and scripts.

#### Scenario: Backoffice unchanged
- **WHEN** `karu migrations check samples/backoffice` runs
- **THEN** it reports no difference, and the committed snapshot and scripts are byte-identical to before this change

#### Scenario: Uuid entity in the snapshot
- **GIVEN** a managed entity with `id: uuid`
- **WHEN** the snapshot is written
- **THEN** its `id` column carries the key type `uuid`, and reading the snapshot back gives the same entity key

### Requirement: Id type changes refused
Changing the key type, the assignment or the `max` of an existing managed entity's id SHALL be refused by `migrations
add` and `migrations check` with a message saying an id change needs a reviewed data migration, and no script is
written.

#### Scenario: Int to uuid
- **GIVEN** a snapshot with managed entity `Brand` and its default id
- **WHEN** the model changes `Brand` to `id: uuid` and `karu migrations add` runs
- **THEN** it fails naming `Brand` and `id`, and writes no script
