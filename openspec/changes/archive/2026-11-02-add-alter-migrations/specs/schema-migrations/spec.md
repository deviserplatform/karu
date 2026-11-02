# Spec Delta: schema-migrations

## MODIFIED Requirements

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

## REMOVED Requirements

### Requirement: Unsupported changes refused
**Reason**: Field additions, removals, renames, type changes and unique-flag changes on existing entities are now
generated (see "Changes to existing entities"). The changes that stay refused are listed in "Changes still
refused".
**Migration**: None for users. A model that was refused before now gets an alter script; review it before
`karu migrate`.

## ADDED Requirements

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
reference cycle between new entities, and a change that must address a PostgreSQL foreign key whose name
`<table>_<column>_fkey` exceeds 63 bytes. It MUST name each refused change. A refused change blocks the whole
script, including the supported changes beside it.

#### Scenario: Entity removed
- **GIVEN** a committed snapshot for Brand, Category and Product, and Brand removed from the model
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1, names `Catalogue.Brand: entity removed`, and writes no file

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
