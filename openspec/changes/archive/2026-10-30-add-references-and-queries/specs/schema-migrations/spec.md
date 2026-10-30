# Spec Delta

## MODIFIED Requirements

### Requirement: Model snapshot
The migration generator SHALL record the storage-relevant part of the metamodel (tables, columns including
`deleted_at`, storage types, nullability, reference targets, unique indexes) as a dialect-neutral snapshot file
`migrations/model-snapshot.json` with `formatVersion` 2, written in a stable order so unchanged models give
byte-identical snapshots. A snapshot of another format version MUST make the generator and the runtime stop with
an error telling the author to regenerate the migrations and recreate the development database.

#### Scenario: Stable snapshot
- **GIVEN** the pilot model and its committed snapshot
- **WHEN** the snapshot is computed again without model changes
- **THEN** it is byte-identical to the committed file

#### Scenario: Snapshot of the walking skeleton
- **GIVEN** a model folder whose `migrations/model-snapshot.json` has `formatVersion` 1
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1 with a message saying snapshot format 1 is not supported and telling the author to regenerate the migrations and recreate the development database, and writes no file

### Requirement: Generate a script from the model diff
`karu migrations add <folder> [name]` SHALL compare the metamodel with the last snapshot (an empty schema when
none exists) and write the next numbered script `migrations/sqlite/<NNNN>_<name>.sql`, then update the
snapshot. The default name describes the change, such as `create_product`.

#### Scenario: First migration for the pilot
- **GIVEN** the pilot model with no `migrations/` folder
- **WHEN** `karu migrations add samples/backoffice create_catalogue` runs
- **THEN** it writes `migrations/sqlite/0001_create_catalogue.sql` containing the create-table and index DDL for Brand, Category and Product, writes `migrations/model-snapshot.json`, prints both paths and exits 0

#### Scenario: Nothing changed
- **GIVEN** a model whose snapshot matches the metamodel
- **WHEN** `karu migrations add` runs
- **THEN** it writes no file, prints `no schema changes` and exits 0

### Requirement: Unsupported changes refused
In this release the generator SHALL support only adding new entities. Any other difference (a removed entity,
or an added, removed or changed field) MUST make it fail without writing files and name each unsupported
change.

#### Scenario: Field added to an existing entity
- **GIVEN** a committed snapshot for Product and a new field `ean` added to Product
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1, names `Catalogue.Product.ean` as an unsupported change, and writes no file

#### Scenario: Enum changed to a reference
- **GIVEN** a committed snapshot where Product's `category` is an enum, and the model now declares `category: { ref: Category }`
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1, names `Catalogue.Product.category` as an unsupported change, and writes no file

## ADDED Requirements

### Requirement: Tables created in reference order
A script that creates several tables SHALL create each referenced table before the tables that reference it,
keeping declaration order otherwise. A reference from an entity to itself MUST be allowed. A reference cycle
between different new entities MUST be refused as an unsupported change naming the entities.

#### Scenario: Catalogue order
- **GIVEN** the pilot model, which declares Product before Brand and Category
- **WHEN** the first migration is generated
- **THEN** the script creates `catalogue_brand`, then `catalogue_category`, then `catalogue_product`

#### Scenario: Reference cycle
- **GIVEN** new entities `A` with `b: { ref: B }` and `B` with `a: { ref: A }`
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1 naming the cycle between `A` and `B`, and writes no file

### Requirement: Database built from other scripts
When the journal of the database lists a script that is not in the dialect's folder, the runtime MUST refuse to
serve and `karu migrate` MUST apply nothing and exit 1. Both MUST name the script and tell the operator that, in
development, the database is to be deleted and rebuilt with `karu migrate`.

#### Scenario: Walking-skeleton database
- **GIVEN** a database whose journal lists `0001_create_product.sql`, and a migrations folder holding only `0001_create_catalogue.sql`
- **WHEN** the runtime starts or `karu migrate` runs
- **THEN** it exits non-zero naming `0001_create_product.sql` and telling the operator to delete the database file and run `karu migrate`
