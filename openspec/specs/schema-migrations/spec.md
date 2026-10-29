# schema-migrations Specification

## Purpose
Turns entity changes in the model into reviewable SQL scripts per dialect, applies them in order with a
journal, and stops the runtime from serving when the model, the scripts and the database disagree.

## Requirements

### Requirement: Model snapshot
The migration generator SHALL record the storage-relevant part of the metamodel (tables, columns, storage
types, nullability, unique indexes) as a dialect-neutral snapshot file `migrations/model-snapshot.json` in the
model folder, written in a stable order so unchanged models give byte-identical snapshots.

#### Scenario: Stable snapshot
- **GIVEN** the pilot model and its committed snapshot
- **WHEN** the snapshot is computed again without model changes
- **THEN** it is byte-identical to the committed file

### Requirement: Generate a script from the model diff
`karu migrations add <folder> [name]` SHALL compare the metamodel with the last snapshot (an empty schema when
none exists) and write the next numbered script `migrations/sqlite/<NNNN>_<name>.sql`, then update the
snapshot. The default name describes the change, such as `create_product`.

#### Scenario: First migration for the pilot
- **GIVEN** the pilot model with no `migrations/` folder
- **WHEN** `karu migrations add samples/backoffice` runs
- **THEN** it writes `migrations/sqlite/0001_create_product.sql` containing the create-table and unique-index DDL for Product, writes `migrations/model-snapshot.json`, prints both paths and exits 0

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

### Requirement: Scripts are plain reviewable SQL
A generated script SHALL be plain SQL for one dialect, start with a comment naming the generator and the
change, and be safe to edit by hand before it is applied.

#### Scenario: Hand-edited script
- **GIVEN** a generated script to which a reviewer appended an `INSERT` of seed data
- **WHEN** `karu migrate` runs
- **THEN** both the table and the seed row exist afterwards

### Requirement: Apply pending scripts with a journal
`karu migrate <folder> [--database <file>]` SHALL apply unapplied scripts of the active dialect in numeric
order, each in its own transaction, and record name, SHA-256 checksum and UTC time in the table
`karu_migrations`. A failing script MUST be rolled back, stop the run and exit 1.

#### Scenario: Migrate a new database
- **GIVEN** the pilot model and no database file
- **WHEN** `karu migrate samples/backoffice` runs
- **THEN** it creates the database file, applies `0001_create_product.sql`, records it in `karu_migrations`, and exits 0

#### Scenario: Migrate twice
- **GIVEN** a database where all scripts are applied
- **WHEN** `karu migrate` runs again
- **THEN** it applies nothing, prints `database is up to date`, and exits 0

#### Scenario: Failing script
- **GIVEN** a script with a SQL syntax error
- **WHEN** `karu migrate` runs
- **THEN** no part of that script is applied, it is not recorded in the journal, and the command exits 1 naming the script

### Requirement: Startup refuses to serve on drift
At startup the runtime MUST refuse to serve, log the reason and exit non-zero when a script in the dialect's
folder is not in the journal, a journalled script's checksum differs from its file, or the metamodel's
snapshot differs from `migrations/model-snapshot.json`.

#### Scenario: Unapplied script
- **GIVEN** `0001_create_product.sql` exists and the database journal is empty
- **WHEN** the runtime starts
- **THEN** it exits non-zero with a message naming the script and telling the operator to run `karu migrate`

#### Scenario: Model changed without a migration
- **GIVEN** a migrated database and a field added to Product in YAML
- **WHEN** the runtime starts
- **THEN** it exits non-zero with a message telling the author to run `karu migrations add`

#### Scenario: Applied script edited
- **GIVEN** an applied script whose file content was changed afterwards
- **WHEN** the runtime starts
- **THEN** it exits non-zero naming the script whose checksum differs
