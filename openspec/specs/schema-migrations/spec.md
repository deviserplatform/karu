# schema-migrations Specification

## Purpose
Turns entity changes in the model into reviewable SQL scripts per dialect, applies them in order with a
journal, and stops the runtime from serving when the model, the scripts and the database disagree.

## Requirements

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

### Requirement: Snapshot format version
A snapshot of another format version than 2 MUST make the generator and the runtime stop with an error telling the
author to regenerate the migrations and recreate the development database.

#### Scenario: Snapshot of the walking skeleton
- **GIVEN** a model folder whose `migrations/model-snapshot.json` has `formatVersion` 1
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1 with a message saying snapshot format 1 is not supported and telling the author to regenerate the migrations and recreate the development database, and writes no file

### Requirement: Generate a script from the model diff
`karu migrations add <folder> [name]` SHALL compare the metamodel with the last snapshot (an empty schema when
none exists) and write the next numbered script `migrations/<dialect>/<NNNN>_<name>.sql` for every dialect
declared in `infra/datasources.yaml`, with the same number and name in each folder, then update the snapshot.
The default name describes the change: `create_product` for new entities, `alter_product` for changed ones, and
`create_brand_and_alter_product` when one script does both.

#### Scenario: First migration for the pilot
- **GIVEN** the pilot model, declaring a `sqlite` and a `postgresql` data source, with no `migrations/` folder
- **WHEN** `karu migrations add samples/backoffice create_catalogue` runs
- **THEN** it writes `migrations/sqlite/0001_create_catalogue.sql` and `migrations/postgresql/0001_create_catalogue.sql`, each containing the create-table and index DDL for Brand, Category and Product in its dialect, writes `migrations/model-snapshot.json`, prints the three paths and exits 0

#### Scenario: Only SQLite declared
- **GIVEN** a model declaring only a `sqlite` data source and no `migrations/` folder
- **WHEN** `karu migrations add` runs
- **THEN** it writes only `migrations/sqlite/0001_<name>.sql` and the snapshot

#### Scenario: Nothing changed
- **GIVEN** a model whose snapshot matches the metamodel
- **WHEN** `karu migrations add` runs
- **THEN** it writes no file, prints `no schema changes` and exits 0

#### Scenario: Default name of an alter script
- **GIVEN** the pilot model migrated with `0001_create_catalogue.sql`, and an optional field `ean` added to Product
- **WHEN** `karu migrations add samples/backoffice` runs without a name
- **THEN** it writes `migrations/sqlite/0002_alter_product.sql` and `migrations/postgresql/0002_alter_product.sql`

#### Scenario: Default name of a mixed script
- **GIVEN** a migrated model to which a new entity Supplier and an optional field `ean` on Product are added
- **WHEN** `karu migrations add` runs without a name
- **THEN** both dialect folders get `<NNNN>_create_supplier_and_alter_product.sql`

### Requirement: Scripts are plain reviewable SQL
A generated script SHALL be plain SQL for one dialect, start with a comment naming the generator and the
change, and be safe to edit by hand before it is applied.

#### Scenario: Hand-edited script
- **GIVEN** a generated script to which a reviewer appended an `INSERT` of seed data
- **WHEN** `karu migrate` runs
- **THEN** both the table and the seed row exist afterwards

### Requirement: Apply pending scripts with a journal
`karu migrate <folder> [--datasource <name>] [--database <file>]` SHALL apply unapplied scripts of the selected
data source's dialect in numeric order, each in its own transaction, and record name, SHA-256 checksum and UTC
time in the table `karu_migrations`. A failing script MUST be rolled back, stop the run and exit 1. The data
source is `--datasource`, else `KARU_DATASOURCE`, else `default`. `--database` applies to SQLite data sources
only.

#### Scenario: Migrate a new database
- **GIVEN** the pilot model and no database file
- **WHEN** `karu migrate samples/backoffice` runs
- **THEN** it creates the database file, applies `0001_create_catalogue.sql` from `migrations/sqlite/`, records it in `karu_migrations`, and exits 0

#### Scenario: Migrate a PostgreSQL database
- **GIVEN** the pilot model, an empty PostgreSQL database, and `KARU_POSTGRES_CONNECTION` holding its connection string
- **WHEN** `karu migrate samples/backoffice --datasource postgres` runs
- **THEN** it applies `0001_create_catalogue.sql` from `migrations/postgresql/`, records it in `karu_migrations` in that database, and exits 0

#### Scenario: Migrate twice
- **GIVEN** a database where all scripts are applied
- **WHEN** `karu migrate` runs again
- **THEN** it applies nothing, prints `database is up to date`, and exits 0

#### Scenario: Failing script
- **GIVEN** a script with a SQL syntax error
- **WHEN** `karu migrate` runs
- **THEN** no part of that script is applied, it is not recorded in the journal, and the command exits 1 naming the script

#### Scenario: Unknown data source name
- **GIVEN** the pilot model
- **WHEN** `karu migrate samples/backoffice --datasource staging` runs
- **THEN** it exits 1 saying data source `staging` is not declared and listing `default, postgres`

#### Scenario: Connection variable not set
- **GIVEN** the pilot model and `KARU_POSTGRES_CONNECTION` unset
- **WHEN** `karu migrate samples/backoffice --datasource postgres` runs
- **THEN** it exits 1 saying the environment variable `KARU_POSTGRES_CONNECTION` for data source `postgres` is not set

#### Scenario: Database option on PostgreSQL
- **WHEN** `karu migrate samples/backoffice --datasource postgres --database x.db` runs
- **THEN** it exits 2 saying `--database` applies only to sqlite data sources

### Requirement: Startup refuses to serve on drift
At startup the runtime MUST refuse to serve, log the reason and exit non-zero when a script in the selected
dialect's folder is not in the journal, a journalled script's checksum differs from its file, the metamodel's
snapshot differs from `migrations/model-snapshot.json`, or the data source cannot be reached. The runtime selects
the data source with `--datasource`, else `KARU_DATASOURCE`, else `default`.

#### Scenario: Unapplied script
- **GIVEN** `0001_create_catalogue.sql` exists and the database journal is empty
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

#### Scenario: Server unreachable
- **GIVEN** data source `postgres` whose connection string points at a port where no server listens
- **WHEN** the runtime starts with `--datasource postgres`
- **THEN** it exits non-zero with a message saying data source `postgres` cannot be reached, not that a script is unapplied

#### Scenario: Serving from PostgreSQL
- **GIVEN** a PostgreSQL database migrated with `karu migrate --datasource postgres`
- **WHEN** the runtime starts with `KARU_DATASOURCE=postgres`
- **THEN** it serves the API, and its startup log line names dialect `postgresql`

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
development, the database is to be recreated and rebuilt with `karu migrate`: for SQLite by deleting the
database file, for PostgreSQL by dropping and recreating the database.

#### Scenario: Walking-skeleton database
- **GIVEN** a database whose journal lists `0001_create_product.sql`, and a migrations folder holding only `0001_create_catalogue.sql`
- **WHEN** the runtime starts or `karu migrate` runs
- **THEN** it exits non-zero naming `0001_create_product.sql` and telling the operator to delete the database file and run `karu migrate`

### Requirement: Dialect script sets stay aligned
Before writing, `karu migrations add` MUST check that the folder of every declared dialect holds the same script
names. When they differ, it MUST fail without writing files, name the missing scripts per dialect, and say what to
do: regenerate the migrations for all declared dialects and recreate each database, or remove the new data source, or
restore a deleted script.

#### Scenario: PostgreSQL declared after SQLite scripts exist
- **GIVEN** `migrations/sqlite/0001_create_catalogue.sql`, no `migrations/postgresql/` folder, and a `postgresql` data source newly declared
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1 naming `0001_create_catalogue.sql` as missing for `postgresql`, says to delete the migrations folder, run `karu migrations add` and recreate each database, or else to remove the new data source, and writes no file

### Requirement: Changes to existing entities
For an entity present in both the snapshot and the metamodel, the generator SHALL write the schema changes for
every field that is added, removed, renamed through `renamedFrom`, or changed in type, `required`, `unique`, decimal
precision or scale, or reference target. New tables come first in the script, in reference order, followed by the
changed entities in declaration order. Each changed entity is preceded by a comment listing its changes.

#### Scenario: Field added to an existing entity
- **GIVEN** a committed snapshot for Product and a new optional field `ean: { type: string }` added to Product
- **WHEN** `karu migrations add` runs
- **THEN** it exits 0, writes one script per declared dialect that adds the nullable column `ean` to `catalogue_product`, and updates the snapshot

#### Scenario: Field becomes unique
- **GIVEN** a committed snapshot where Product's `name` is not unique, and the model now declares `name` with `unique: true`
- **WHEN** `karu migrations add` runs
- **THEN** each script creates `ux_catalogue_product_name` on `catalogue_product` (`name`) `WHERE "deleted_at" IS NULL`

#### Scenario: Field no longer unique
- **GIVEN** a committed snapshot where Product's `sku` is unique, and the model now declares `sku` without `unique`
- **WHEN** `karu migrations add` runs
- **THEN** each script drops `ux_catalogue_product_sku` and keeps the column `sku` with its data

#### Scenario: Field dropped
- **GIVEN** a committed snapshot with Product field `ean`, removed from the model
- **WHEN** `karu migrations add` runs
- **THEN** each script drops the column `ean` and its indexes, and the output warns `Catalogue.Product.ean: dropped; its data is lost`

#### Scenario: Reference field added
- **GIVEN** a committed snapshot for Brand and Product, and a new optional field `supplier: { ref: Brand }` on Product
- **WHEN** `karu migrations add` runs
- **THEN** each script adds the column `supplier_id` referencing `catalogue_brand` (`id`) and creates the index `ix_catalogue_product_supplier_id`

#### Scenario: New table referenced by a changed entity
- **GIVEN** a committed snapshot for Product, a new entity Supplier and a new optional field `supplier: { ref: Supplier }` on Product
- **WHEN** `karu migrations add` runs
- **THEN** each script creates `catalogue_supplier` before it changes `catalogue_product`

### Requirement: Existing rows survive
Applying a generated alter script SHALL keep every existing row of the changed table, including soft-deleted
rows, with its id and the values of every field that was not dropped. A renamed field keeps its values,
references to and from the table still resolve, and new records still get new ids. The results MUST be the same
on every provider.

#### Scenario: Rows kept on SQLite and PostgreSQL
- **GIVEN** a database migrated with the catalogue scripts, holding three products (one soft-deleted) that reference two brands, and a model adding `ean`, renaming `warrantyMonths` to `warrantyPeriod`, and making `name` unique
- **WHEN** the generated script is applied with `karu migrate` on SQLite, and on PostgreSQL when a test server is available
- **THEN** all three products keep their ids, `deleted_at`, brand references and other values, `warranty_period` holds the former `warranty_months` values, `ean` is NULL, and the next insert gets a higher id than before

#### Scenario: Referenced table altered
- **GIVEN** a migrated database whose products reference brands, and a model adding an optional field `country` to Brand
- **WHEN** the generated script is applied
- **THEN** every brand row is kept and every product still references its brand

### Requirement: Renames from the renamedFrom hint
When a field of a changed entity declares `renamedFrom: <old>`, the snapshot holds `<old>` and not the new name,
the generator SHALL rename the column instead of dropping and adding it, and rename its indexes and foreign key to
follow the new column name. A hint whose old name is not in the snapshot MUST be ignored. A field removed and a
field added with the same storage type in one entity, without a hint, MUST be written as drop and add and flagged.

#### Scenario: Field renamed
- **GIVEN** a committed snapshot with Product field `warrantyMonths`, and the model declares `warrantyPeriod: { type: int, required: true, renamedFrom: warrantyMonths }` instead
- **WHEN** `karu migrations add` runs
- **THEN** each script renames the column `warranty_months` to `warranty_period` without dropping it, and the comment says `rename warrantyMonths to warrantyPeriod`

#### Scenario: Reference field renamed
- **GIVEN** a committed snapshot with Product field `brand: { ref: Brand }`, and the model declares `maker: { ref: Brand, required: true, renamedFrom: brand }` instead
- **WHEN** the script is generated and applied
- **THEN** the column `brand_id` becomes `maker_id` with its values, its index is `ix_catalogue_product_maker_id`, and it still references `catalogue_brand`

#### Scenario: Hint already applied
- **GIVEN** a snapshot that already holds `warrantyPeriod` and no `warrantyMonths`, and the model still declares `renamedFrom: warrantyMonths` on it
- **WHEN** `karu migrations add` runs
- **THEN** it prints `no schema changes` and exits 0

#### Scenario: Hint removed after the rename
- **GIVEN** a database migrated with the rename script of "Field renamed", and the author then deletes `renamedFrom: warrantyMonths` from `warrantyPeriod`
- **WHEN** `karu migrations add` runs and the runtime starts
- **THEN** `karu migrations add` prints `no schema changes`, writes no file, and the runtime serves without a drift error

#### Scenario: Possible rename without a hint
- **GIVEN** a committed snapshot with Product field `warrantyMonths: int`, and the model declares `warrantyPeriod: int` instead, without `renamedFrom`
- **WHEN** `karu migrations add` runs
- **THEN** it exits 0, the scripts drop `warranty_months` and add `warranty_period`, and the output says the change looks like a rename and to add `renamedFrom: warrantyMonths` to `warrantyPeriod` if it is one

### Requirement: Automatic conversions
A type or constraint change SHALL be generated without review when no stored value can change silently: int to
decimal, any non-reference type to string, string to enum and back, a decimal whose scale and integer digits do
not shrink, required to optional, and optional to required. Optional to required on an enum with a `default`
MUST fill NULLs with it. A value the new column cannot hold MUST fail the script, which is then rolled back.

#### Scenario: Int to decimal
- **GIVEN** products with `warrantyMonths` 12 and 24, and the model changes `warrantyMonths` to `{ type: decimal, required: true }`
- **WHEN** the generated script is applied
- **THEN** the products read back 12.00 and 24.00

#### Scenario: Converted to string
- **GIVEN** a bool field holding true, false and NULL, a decimal field with scale 2 holding 19.9, and a datetime field holding 2026-10-28T08:05:00Z, and the model changes all three to `string`
- **WHEN** the generated script is applied on SQLite, and on PostgreSQL when a test server is available
- **THEN** the stored strings are `true`, `false`, NULL, `19.90` and `2026-10-28 08:05:00.000` on every provider

#### Scenario: Optional to required with missing values
- **GIVEN** an optional string field `ean` that is NULL on one product, and the model makes `ean` required
- **WHEN** the generated script is applied
- **THEN** `karu migrate` exits 1 naming the script, the table and its rows are unchanged, and nothing is journalled

#### Scenario: Optional enum with a default made required
- **GIVEN** an optional enum field `grade` with values `A`, `B` and `default: A`, NULL on one product, and the model makes it required
- **WHEN** the generated script is applied
- **THEN** that product reads `grade` `A` and the column is NOT NULL

#### Scenario: Required enum with a default added
- **GIVEN** two existing products and a new field `grade: { type: enum, values: [A, B], default: A, required: true }`
- **WHEN** the generated script is applied
- **THEN** both products read `grade` `A`

### Requirement: Review placeholders
Where the generator cannot know a value, it SHALL write a call `karu_review('<Entity.field>: <reason>', ...)` in
each dialect's script and list every such field in the output with the script paths. This covers any conversion
outside the automatic list (including a reference target change and any change to or from a reference) and a new
required field without an enum default. The command MUST still exit 0.

#### Scenario: Enum changed to a reference
- **GIVEN** a committed snapshot where Product's `category` is an enum, and the model now declares `category: { ref: Category }`
- **WHEN** `karu migrations add` runs
- **THEN** it exits 0, writes scripts that fill `category_id` from a `karu_review('Catalogue.Product.category: enum to ref', ...)` call and drop the column `category`, and lists `Catalogue.Product.category` as needing review

#### Scenario: Required field added
- **GIVEN** a committed snapshot for Product, and a new field `ean: { type: string, required: true }`
- **WHEN** `karu migrations add` runs
- **THEN** the scripts take the value of existing rows from `karu_review('Catalogue.Product.ean: value for existing rows')`, and the output lists `Catalogue.Product.ean`

#### Scenario: Narrower decimal
- **GIVEN** a decimal field `price` with precision 12 and scale 2, and the model changes it to scale 1
- **WHEN** `karu migrations add` runs
- **THEN** the scripts convert `price` through a `karu_review` call and the output lists `Catalogue.Product.price`

### Requirement: Unreviewed scripts are not applied
Before applying anything, `karu migrate` MUST check every pending script of the selected dialect for a
`karu_review(` call outside SQL comments. When it finds one, it MUST apply no script, exit 1, and name each such
script with the line numbers of its calls and tell the reviewer to replace each call with SQL.

#### Scenario: Placeholder left in a script
- **GIVEN** a pending `0002_alter_product.sql` that still contains a `karu_review(` call on line 9
- **WHEN** `karu migrate` runs
- **THEN** it exits 1 naming `0002_alter_product.sql` and line 9, applies nothing, and journals nothing

#### Scenario: Placeholder replaced
- **GIVEN** the script of "Enum changed to a reference" in which the reviewer replaced the call with a lookup of the category id by name
- **WHEN** `karu migrate` runs
- **THEN** it applies the script, and every product references the category whose name equals its former enum value

#### Scenario: Placeholder only in a comment
- **GIVEN** a pending script whose only mention of `karu_review(` is in a `--` comment
- **WHEN** `karu migrate` runs
- **THEN** the script is applied

### Requirement: SQLite references checked per script
On SQLite, `karu migrate` SHALL run each script with foreign-key enforcement turned off for the migration
connection, check all foreign keys before committing, and turn enforcement back on afterwards. A script that
leaves a reference without a target MUST be rolled back, not journalled, and stop the run, naming the script and
the table of the broken reference.

#### Scenario: Rebuild of a referenced table
- **GIVEN** a SQLite database where products reference brands, and a script that rebuilds `catalogue_brand`
- **WHEN** `karu migrate` runs
- **THEN** the script is applied, and inserting a product that references a missing brand afterwards still fails

#### Scenario: Script breaks a reference
- **GIVEN** a pending SQLite script that inserts a product with `brand_id` 999 and no such brand
- **WHEN** `karu migrate` runs
- **THEN** it exits 1 naming the script and `catalogue_product`, no part of the script is applied, and it is not journalled

### Requirement: Changes still refused
The generator MUST refuse, without writing any file, a removed entity, an entity whose table name changed, a
reference cycle between new entities, a change that must address a PostgreSQL foreign key whose name
`<table>_<column>_fkey` exceeds 63 bytes, an existing entity that becomes a child of a collection without already
holding a required reference to its root under the owner field's name, and a child entity that leaves its collection
or moves to another root. It MUST name each refused change.

#### Scenario: Entity removed
- **GIVEN** a committed snapshot for Brand, Category and Product, and Brand removed from the model
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1, names `Catalogue.Brand: entity removed`, and writes no file

#### Scenario: Existing entity becomes a child
- **GIVEN** a committed snapshot with entities Customer and CustomerAddress, CustomerAddress without a `customer` reference, and the model now lists CustomerAddress in Customer's `children`
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1, names `Customers.CustomerAddress: an existing entity cannot become a child unless it has a required reference 'customer' to its root`, and writes no file

### Requirement: A refused change blocks the whole script
A refused change MUST block the whole script, including the supported changes beside it.

#### Scenario: Supported change beside a refused one
- **GIVEN** a committed snapshot for Product and Brand, a new field `ean` on Product, and Brand removed from the model
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1 naming `Catalogue.Brand`, writes no script for `ean`, and leaves the snapshot unchanged

### Requirement: Startup check after alter migrations
The runtime MUST keep refusing to serve when an alter script is unapplied, including one that still holds review
placeholders, and when a field is renamed, added or changed in YAML without a migration. After the alter scripts
are applied it SHALL serve the existing rows.

#### Scenario: Alter script not applied
- **GIVEN** a database migrated with `0001_create_catalogue.sql` and a generated `0002_alter_product.sql` not yet applied
- **WHEN** the runtime starts
- **THEN** it exits non-zero naming `0002_alter_product.sql` and telling the operator to run `karu migrate`

#### Scenario: Field renamed without a migration
- **GIVEN** a migrated database and the Product field `warrantyMonths` renamed in YAML to `warrantyPeriod` with `renamedFrom: warrantyMonths`, without running `karu migrations add`
- **WHEN** the runtime starts
- **THEN** it exits non-zero telling the author to run `karu migrations add`

#### Scenario: Serving after an alter migration
- **GIVEN** the database of "Rows kept on SQLite and PostgreSQL" after `karu migrate`
- **WHEN** the runtime starts and an Admin lists products
- **THEN** it serves the two live products with their former values and `warrantyPeriod`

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

### Requirement: Check migrations against the model
`karu migrations check <folder>` SHALL validate the model as `karu migrations add` does and compare its snapshot with `migrations/model-snapshot.json` (missing counts as empty). It MUST exit 1 with one line per difference: entity added or removed, table renamed, field added, removed, renamed through `renamedFrom`, or changed in type, required, unique, precision, scale or target. With no difference it MUST exit 0 printing `migrations match the model`.

#### Scenario: Sample is consistent
- **GIVEN** the backoffice sample with its committed migrations
- **WHEN** `karu migrations check samples/backoffice` runs
- **THEN** it exits 0 and prints `migrations match the model`

#### Scenario: Field added without a migration
- **GIVEN** a copy of the sample whose Product declares a new field `ean: { type: string }` and whose migrations are unchanged
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1 with a line naming `Catalogue.Product.ean` as added and telling the author to run `karu migrations add`

#### Scenario: Field dropped without a migration
- **GIVEN** a fixture model whose committed snapshot lists Item fields `code`, `name` and `note`, and whose model no longer declares `note`
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 with a line naming `Shop.Item.note` as removed

#### Scenario: Field renamed without a migration
- **GIVEN** the same fixture whose Item field `name` becomes `title: { type: string, required: true, renamedFrom: name }`
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 with one line naming `Shop.Item.title` as renamed from `name`, and no separate added or removed line for those two fields

#### Scenario: Field changed without a migration
- **GIVEN** the same fixture whose required Item field `code` becomes optional
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 with a line naming `Shop.Item.code` and the change of required from true to false

#### Scenario: Several differences at once
- **GIVEN** a fixture model whose snapshot lists entities Item and Tag, and whose model drops Tag and adds a field `colour` to Item
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 and names both `Shop.Tag` as removed and `Shop.Item.colour` as added, although `karu migrations add` would refuse the entity removal

#### Scenario: Model has errors
- **GIVEN** a model folder with a validation error
- **WHEN** `karu migrations check` runs
- **THEN** it prints the diagnostics, exits 1 and compares nothing

### Requirement: Check snapshot format
`karu migrations check` MUST exit 1 with the existing message telling the author to regenerate the migrations and recreate the development database when `migrations/model-snapshot.json` has another `formatVersion`. It MUST exit 1 naming the file when the snapshot is not valid JSON. It MUST also exit 1 when the snapshot is semantically equal to the model but not byte-identical to the text `karu migrations add` would write.

#### Scenario: Old snapshot format
- **GIVEN** a model folder whose snapshot has `formatVersion` 1
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 with the regenerate message and writes no file

#### Scenario: Hand-formatted snapshot
- **GIVEN** a copy of the sample whose snapshot was re-indented by hand but lists the same tables and columns
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1 saying the snapshot is not in the generated form and should be regenerated with `karu migrations add`

### Requirement: Check dialect scripts by number
For every script number found in any declared dialect's folder, `karu migrations check` MUST exit 1 when a declared dialect has no script with that number, has a script with that number under another name, or has two scripts with that number. Each line names the dialect, the number and the scripts involved. A snapshot that holds tables while a declared dialect folder holds no script MUST also fail. Folders of undeclared dialects are ignored.

#### Scenario: PostgreSQL script missing
- **GIVEN** a copy of the sample from which `migrations/postgresql/0004_add_customers.sql` was deleted
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1 with a line naming `postgresql`, number `0004` and `0004_add_customers.sql` from `sqlite`

#### Scenario: Same number, different names
- **GIVEN** a copy of the sample where the PostgreSQL script 0005 is renamed to `0005_add_vat_number.sql`
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1 with a line naming number `0005`, `0005_add_vat_number.sql` in `postgresql` and `0005_add_tax_number.sql` in `sqlite`

#### Scenario: Only one dialect declared
- **GIVEN** a model that declares only a `sqlite` data source, with scripts only under `migrations/sqlite/` and a matching snapshot
- **WHEN** `karu migrations check` runs
- **THEN** it exits 0

#### Scenario: Snapshot without scripts
- **GIVEN** a model folder whose snapshot matches the model, holds tables, and whose declared dialect folders are empty
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 saying the declared dialects have no scripts for a non-empty snapshot

### Requirement: Check refuses unreplaced placeholders
`karu migrations check` MUST exit 1 when any script of any declared dialect still contains a `karu_review(` call outside SQL comments, as `karu migrate` detects it. It names each script and the line numbers of its calls.

#### Scenario: Placeholder left in the PostgreSQL script
- **GIVEN** a copy of the sample after Product gained `ean: { type: string, required: true }` and `karu migrations add` wrote `0006_add_ean.sql` for both dialects, and a reviewer replaced the `karu_review(` call in the SQLite script only
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1 naming `postgresql/0006_add_ean.sql` with the line of its call, and does not name the SQLite script

#### Scenario: Placeholder only in a comment
- **GIVEN** the same copy after the PostgreSQL call is also replaced, leaving `karu_review(` only inside a `--` comment
- **WHEN** `karu migrations check` runs
- **THEN** it exits 0

### Requirement: Check writes nothing
`karu migrations check` MUST NOT create, change or delete any file or folder, MUST NOT open or create a database, and MUST NOT read `KARU_DATASOURCE`, `--datasource` or `--database`. It takes exactly one folder argument; any other argument MUST exit 2 with the usage text, which lists `migrations check <folder>`.

#### Scenario: Failing check leaves the folder untouched
- **GIVEN** a copy of the sample with a model change, a missing PostgreSQL script and no `data/` folder
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1, and every file's content and timestamp is unchanged, and no `data/` folder or database file exists

#### Scenario: Unexpected argument
- **WHEN** `karu migrations check samples/backoffice --database x.db` runs
- **THEN** it exits 2 and prints the usage text, which contains `migrations check <folder>`

### Requirement: Existing reference becomes the owner column
The generator SHALL accept an existing entity that becomes a child when its table already holds a required reference to the root under the owner field's name. That column, its NOT NULL constraint, foreign key and index MUST become the owner column unchanged, and the entity's other fields MUST be diffed as usual.

#### Scenario: Order lines fold into the order
- **GIVEN** a committed snapshot where `Sales.OrderLine` has a required reference `order` to `Sales.Order`
- **WHEN** the model lists OrderLine in Order's `children` and `karu migrations add` runs
- **THEN** the script keeps `order_id` and its index and applies only the entity's other field changes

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
