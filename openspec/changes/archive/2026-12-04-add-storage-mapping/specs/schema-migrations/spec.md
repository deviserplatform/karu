# Spec Delta

## MODIFIED Requirements

### Requirement: Model snapshot
The migration generator SHALL record the storage-relevant part of the metamodel's managed entities (tables, columns
including `deleted_at`, storage types, nullability, reference targets, unique indexes) as a dialect-neutral snapshot file
`migrations/model-snapshot.json` with `formatVersion` 2, written in a stable order so unchanged models give
byte-identical snapshots.

#### Scenario: Stable snapshot
- **GIVEN** the pilot model and its committed snapshot
- **WHEN** the snapshot is computed again without model changes
- **THEN** it is byte-identical to the committed file

#### Scenario: Mapped entities left out
- **GIVEN** a model with a managed `Catalogue.Brand` and a mapped `Sales.Order`
- **WHEN** `karu migrations add` runs
- **THEN** the snapshot and the scripts hold `catalogue_brand` and nothing for `Sales.Order` or its table

## ADDED Requirements

### Requirement: Snapshot entity cannot become mapped
When an entity that is in `migrations/model-snapshot.json` is mapped in the model, `karu migrations add` and
`karu migrations check` MUST refuse with exit 1, name the entity, and say that a table Karu created cannot become
mapped. No script or snapshot MUST be written.

#### Scenario: Managed brand turned mapped
- **GIVEN** the pilot model with its committed snapshot, and a storage entry mapping `Brand` to table `catalogue_brand`
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1 naming `Catalogue.Brand`, and no file under `migrations/` changes

#### Scenario: Check refuses too
- **GIVEN** the same model
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 naming `Catalogue.Brand`

### Requirement: Managed tables may reference mapped tables
A reference from a managed entity to a mapped entity SHALL create a foreign key to the target's schema, table and key
column, quoted separately. Table creation order MUST ignore mapped targets, which exist before migrations run.

#### Scenario: Managed note references a mapped order
- **GIVEN** a managed `Support.Ticket` with a reference `order` to `Sales.Order`, mapped to `Orders` with key column `OrderID`
- **WHEN** `karu migrations add` runs for PostgreSQL
- **THEN** the script's `support_ticket` table has column `order_id` with `REFERENCES "Orders" ("OrderID")`

### Requirement: Models with only mapped entities
A model without managed entities SHALL need no `migrations/` folder: `karu migrate` applies nothing and records nothing
for the model, and startup treats the missing folder as no scripts and an empty snapshot.

#### Scenario: Legacy sample starts without migrations
- **GIVEN** `samples/legacy-orders`, which has no `migrations/` folder, and a database built from its fixture
- **WHEN** `karu migrate samples/legacy-orders` runs and the runtime starts on it
- **THEN** both succeed and no `migrations/` folder is created

#### Scenario: Managed entity without migrations
- **GIVEN** a model with one managed entity and no `migrations/` folder
- **WHEN** the runtime starts
- **THEN** it exits non-zero telling the author to run `karu migrations add`
