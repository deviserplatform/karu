# model-import Specification

## Purpose
Generates the first version of a Karu model from an existing database: application and storage files that map its
tables completely, are checked before they are written, and fail nothing that the model cannot express yet.

## Requirements

### Requirement: Import command
`karu db import <folder> --datasource <name> --feature <name> [--schema <s>] [--tables <glob>]... [--dry-run] [--force]`
SHALL read the schema of the named data source of the model in `<folder>` and write the generated files. A missing
folder, `--datasource` or `--feature`, an unknown option, a repeated single-value option, or `--schema` on a SQLite data source MUST
exit 2 with the usage text. `karu db` with an unknown subcommand MUST name `verify` and `import`.

#### Scenario: Missing data source option
- **WHEN** `karu db import samples/x --feature sales` runs without `--datasource`
- **THEN** it exits 2 with the usage text and writes nothing

#### Scenario: Missing feature option
- **WHEN** `karu db import samples/x --datasource default` runs without `--feature`
- **THEN** it exits 2 with the usage text, writes nothing and does not connect to the database

#### Scenario: Schema on SQLite
- **GIVEN** a model whose data source `default` is SQLite
- **WHEN** `karu db import <folder> --datasource default --feature sales --schema sales` runs
- **THEN** it exits 2 saying SQLite has no schemas

#### Scenario: Unknown subcommand
- **WHEN** `karu db scaffold <folder>` runs
- **THEN** it exits 2 saying `db` needs a subcommand `verify` or `import`

### Requirement: Import target folder
The folder MUST hold a model that loads and builds without errors (it may list no features), and the data source MUST
be declared in its `infra/datasources.yaml`; otherwise the command prints the diagnostics or the data source problem
and exits 1. A `--feature` that is not a valid feature folder name MUST exit 2.

#### Scenario: Empty starter model
- **GIVEN** a folder with `app.yaml` holding `features: []` and `infra/datasources.yaml` declaring `default` on a SQLite file built from the legacy-orders fixture
- **WHEN** `karu db import <folder> --datasource default --feature sales` runs
- **THEN** it exits 0, writes `features/sales/sales.app.yaml` and `infra/storage/sales.yaml`, and `app.yaml` lists `sales`

#### Scenario: Undeclared data source
- **WHEN** `karu db import <folder> --datasource legacy --feature sales` runs and `infra/datasources.yaml` has no `legacy`
- **THEN** it exits 1 saying data source `legacy` is not declared, lists the declared data sources, and writes nothing

#### Scenario: Invalid feature name
- **WHEN** `karu db import <folder> --datasource default --feature Sales_Data` runs
- **THEN** it exits 2 saying the feature name must be a lowercase folder name

### Requirement: Tables of one schema
One run SHALL read one schema: `--schema` on PostgreSQL and SQL Server, else the connection's current schema; SQLite has only `main`.
Each `--tables` glob (`*` any characters, `?` one, case-sensitive) narrows the tables and views; without it, all are
imported. A glob matching nothing is a warning; no table at all MUST exit 1 and write nothing.

#### Scenario: Table globs
- **GIVEN** the legacy-orders fixture
- **WHEN** the import runs with `--tables 'order*' --tables Orders`
- **THEN** only entities for `Orders` and `order_items` are written

#### Scenario: Nothing matched
- **WHEN** the import runs with `--tables 'invoice*'` on the legacy-orders fixture
- **THEN** it prints a warning for the glob, exits 1 saying no table was selected, and writes nothing

#### Scenario: Schema named
- **GIVEN** a PostgreSQL or SQL Server database with tables in schema `sales`
- **WHEN** the import runs with `--schema sales`
- **THEN** every storage entry holds `schema: sales` and only tables of `sales` are imported

### Requirement: Imported names
Each entity SHALL be the PascalCase of its table name and each field the camelCase of its column name, splitting words
at `_`, `-`, spaces and case changes. Nothing is made singular or plural and no prefix is removed. A name that collides
with an earlier one or a reserved field name gets the next free numeric suffix and a warning.

#### Scenario: Mixed naming styles
- **GIVEN** tables `order_items` with column `unit_price` and `Customers` with column `CompanyName`
- **WHEN** the import runs
- **THEN** the entities are `OrderItems` and `Customers`, with fields `unitPrice` and `companyName`

#### Scenario: Collision
- **GIVEN** tables `order_items` and `OrderItems`
- **WHEN** the import runs
- **THEN** `OrderItems` maps the table that sorts first and `OrderItems2` the other, with a warning naming both tables

#### Scenario: Reserved field name
- **GIVEN** a table whose key is `order_id` and which also has a column named `id`
- **WHEN** the import runs
- **THEN** the column `id` becomes field `id2` with a warning

### Requirement: Field types per dialect
Each column SHALL get a field type from its dialect's compatibility table (design D4): integers `int`, text `string`
with `max` from its length, fixed-precision numbers `decimal` with their precision and scale, booleans `bool`, dates
`date`, timestamps `datetime`. A column of any other type MUST be listed in `ignore:` with a warning naming its type.

#### Scenario: Supported types
- **GIVEN** the legacy-orders fixture on PostgreSQL
- **WHEN** the import runs
- **THEN** `products.unit_price` (`NOT NULL DEFAULT 0`) is `{ type: decimal, precision: 10, scale: 2 }`, `products.discontinued` is `bool?`, and `Orders.OrderDate` is `datetime`

#### Scenario: Unsupported type
- **GIVEN** a PostgreSQL table with a `jsonb` column `payload`
- **WHEN** the import runs
- **THEN** the entity has no field for it, its storage entry holds `ignore: [payload]`, and a warning names `payload` and `jsonb`

#### Scenario: SQL Server types
- **GIVEN** a SQL Server table with columns `a tinyint`, `b money`, `c bit`, `d nvarchar(max)`, `e nchar(4)`, `f datetimeoffset(3)`, `g float` and `h rowversion`
- **WHEN** the import runs
- **THEN** `a` is `int`, `b` is `{ type: decimal, precision: 19, scale: 4 }`, `c` is `bool`, `d` is `string` without `max`, `e` is `{ type: string, max: 4 }`, `f` is `datetime`, `g` is listed in `ignore:` with a warning naming `float`, and `h` is listed in `ignore:` with a note that the database generates it

### Requirement: SQLite types that hold text are not numbers
On SQLite, a column SHALL be mapped as `int` only when its declared type is an integer type name and as `decimal` only
when it is `NUMERIC`, `DECIMAL`, `NUMBER` or `MONEY`. Any other declared type MUST be ignored with a warning, even when
SQLite gives it integer or numeric affinity, because such a column keeps text values (amended during apply after review).

#### Scenario: Declared type with numeric affinity
- **GIVEN** a SQLite table with columns `at DATETIME2` and `place POINT`
- **WHEN** the import runs
- **THEN** both are in `ignore:` with a warning naming the column and its declared type

### Requirement: Wide integers are flagged
A PostgreSQL or SQL Server `bigint` column that is neither a key nor a reference SHALL become an `int` field with a warning that values
outside the 32-bit range fail to read (amended during apply after review).

#### Scenario: Bigint column
- **GIVEN** the legacy-orders view `product_sales` on PostgreSQL, whose `units_sold` is `bigint`
- **WHEN** the import runs
- **THEN** `unitsSold` is `int?` and a warning names `units_sold` and `bigint`

### Requirement: Required and unique fields
A field SHALL be required when its column is `NOT NULL` without a default and is not generated, and optional otherwise.
A single-column unique index or constraint without a predicate on a non-key column SHALL make the field `unique`. An
ignored `NOT NULL` column without a default makes the entity read-only with a warning, since creates would fail.

#### Scenario: Default makes a field optional
- **GIVEN** `Customers.RowVersion integer NOT NULL DEFAULT 1`
- **WHEN** the import runs
- **THEN** the field `rowVersion` is `int?`

#### Scenario: Unique name
- **GIVEN** `categories.name varchar(60) NOT NULL UNIQUE`
- **WHEN** the import runs
- **THEN** the field `name` is `{ type: string, required: true, unique: true, max: 60 }`

### Requirement: Keys of imported tables
A table with a single primary key column SHALL get an id with `id.column`. An integer key generated by the database
gets the default id and `generate: identity` or `default`. A key with a function default gets `generate: default`
(`id: uuid` for a uuid key). Any other integer, uuid or string key gets `assigned: true` and no `generate`. A table with
only a single-column integer unique index is read-only on it.

#### Scenario: Identity key
- **GIVEN** `"Orders"."OrderID" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY` on PostgreSQL
- **WHEN** the import runs
- **THEN** the storage entry holds `id: { column: OrderID, generate: identity, type: integer }`

#### Scenario: Assigned integer key
- **GIVEN** a table `regions` with `region_id integer PRIMARY KEY` and no default on PostgreSQL
- **WHEN** the import runs
- **THEN** `Regions` is writable with `id: { type: int, assigned: true }`, and its storage entry holds `id: { column: region_id, type: integer }`

#### Scenario: Constant default on the key
- **GIVEN** a table `codes` with `code_id integer PRIMARY KEY DEFAULT 0` on PostgreSQL
- **WHEN** the import runs
- **THEN** `Codes` is writable with `id: { type: int, assigned: true }` and its storage entry has no `generate`

#### Scenario: Uuid key with a default
- **GIVEN** a table `shippers` with `shipper_id uuid PRIMARY KEY DEFAULT gen_random_uuid()` on PostgreSQL
- **WHEN** the import runs
- **THEN** `Shippers` has `id: uuid` and its storage entry holds `id: { column: shipper_id, generate: default }`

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

### Requirement: Views and triggers
A view SHALL become a read-only entity keyed by its first integer column, with a warning asking to confirm that the
column identifies one row; a view without an integer column is left out with a warning. A table or view with triggers
SHALL get a note saying Karu does not see what the triggers change.

#### Scenario: Product sales view
- **GIVEN** the legacy-orders view `product_sales` on PostgreSQL
- **WHEN** the import runs
- **THEN** `ProductSales` is `readOnly: true` with `id: { column: product_id, type: bigint }`, and fields `productName` and `unitsSold`

#### Scenario: Trigger note
- **GIVEN** a table `stock` with an update trigger
- **WHEN** the import runs
- **THEN** a note names `stock` and its triggers

### Requirement: References from foreign keys
A single-column foreign key to the key column of an imported entity SHALL become a reference field named after the
column without a trailing `_id`, `_ID`, `ID` or `Id`. A foreign key to a table outside the import, to a non-key column,
or of more than one column SHALL leave its columns as plain fields with a warning.

#### Scenario: Reference names
- **GIVEN** the legacy-orders fixture
- **WHEN** the import runs
- **THEN** `Orders.CustomerID` becomes `customer: Customers`, `Orders.EmployeeID` becomes `employee: Employees?`, and `products.category_id` becomes `category: Categories?`

#### Scenario: Reference column type on PostgreSQL
- **GIVEN** the legacy-orders fixture on PostgreSQL
- **WHEN** the import runs
- **THEN** the `Products` storage entry holds `category: { column: category_id, type: smallint }`

#### Scenario: Target outside the import
- **WHEN** the legacy-orders fixture is imported with `--tables Orders`
- **THEN** `CustomerID` becomes the plain field `customerId: int` with a warning that `Customers` is not imported

### Requirement: Complete storage entries
Every entity SHALL be written `mode: mapped` with `table`, `id` and every mapped column under `columns`, even where the
column equals the field name, and the file's `dialect` SHALL be the data source's. A `char(n)` or `nchar(n)` column, on
PostgreSQL a `timestamp` column, on SQL Server a `datetime`, `datetime2` or `smalldatetime` column, and on both every
key and reference column, SHALL carry its physical `type`.

#### Scenario: Fixed-length code
- **GIVEN** `"Customers"."CustomerCode" char(8)` on PostgreSQL
- **WHEN** the import runs
- **THEN** the storage entry holds `customerCode: { column: CustomerCode, type: character(8) }`

#### Scenario: Timestamp without time zone
- **GIVEN** `"Orders"."OrderDate" timestamp NOT NULL` on PostgreSQL
- **WHEN** the import runs
- **THEN** the storage entry holds `orderDate: { column: OrderDate, type: timestamp }`

#### Scenario: Datetime2 without time zone
- **GIVEN** `Orders.OrderDate datetime2(3) NOT NULL` on SQL Server
- **WHEN** the import runs
- **THEN** the storage entry holds `orderDate: { column: OrderDate, type: datetime2(3) }`

### Requirement: Manifest and data source updated
The import SHALL add the feature to `app.yaml` when it is not listed, and add `platformSchema: karu_platform` to the selected
PostgreSQL or SQL Server data source when it has none, keeping every other line and comment of both files. SQLite data sources and a
data source that already has a platform schema are left as they are.

#### Scenario: PostgreSQL data source without platform schema
- **GIVEN** `postgres: { dialect: postgresql, connectionEnv: LEGACY_DB }` with a comment above it
- **WHEN** the import runs with `--datasource postgres`
- **THEN** the entry becomes `postgres: { dialect: postgresql, connectionEnv: LEGACY_DB, platformSchema: karu_platform }` and the comment is kept

### Requirement: Checked before writing
The generated model SHALL be loaded and built on a temporary copy of the folder before any file is written; any error
MUST exit 1 with the diagnostics and write nothing. When the feature's application or storage file exists, the import
MUST exit 1 naming the file and write nothing, unless `--force` is given, which overwrites both.

#### Scenario: Existing files refused
- **GIVEN** a folder that already holds `infra/storage/sales.yaml`
- **WHEN** the import runs with `--feature sales` and without `--force`
- **THEN** it exits 1 naming `infra/storage/sales.yaml`, and no file in the folder changes

#### Scenario: Force overwrites
- **GIVEN** the same folder
- **WHEN** the import runs again with `--force`
- **THEN** it exits 0 and both feature files hold the new import

#### Scenario: Generated model fails to build
- **GIVEN** an `app.yaml` declaring an application-wide type `Customers`, so the generated entity name clashes
- **WHEN** the import runs
- **THEN** it exits 1 printing the build error, and no file in the folder changes

### Requirement: Dry run
With `--dry-run` the import SHALL run every step except writing, print each file it would write or change under a
`--- <relative path>` line, print its diagnostics, and exit as a real run would, leaving the folder unchanged.

#### Scenario: Dry run of the fixture
- **GIVEN** a starter folder and the legacy-orders SQLite fixture
- **WHEN** the import runs with `--dry-run`
- **THEN** stdout holds `--- features/sales/sales.app.yaml`, `--- infra/storage/sales.yaml` and `--- app.yaml` with their contents, it exits 0, and the folder is unchanged

### Requirement: Stable, formatted output
The generated files SHALL be in the model style, so `karu fmt --check` passes on them, and SHALL be identical for the
same schema on every run: entities in ordinal order of table name, fields in column order, diagnostics in the same
order. Each diagnostic line is `warning` or `note`, the table, the column when there is one, and the message.

#### Scenario: Run twice
- **WHEN** the legacy-orders fixture is imported twice into two empty starter folders
- **THEN** the written files are byte-identical, and `karu fmt --check` on either folder exits 0

### Requirement: Connection secrets never printed in import
The import MUST NOT print a connection string or any part of it, in its output, its diagnostics or its errors,
including when the server cannot be reached.

#### Scenario: Unreachable server during import
- **GIVEN** data source `postgres` whose connection string contains a password and points at a port where no server listens
- **WHEN** `karu db import <folder> --datasource postgres --feature sales` runs
- **THEN** it exits 1 saying data source `postgres` cannot be reached, and the output contains no part of the connection string

### Requirement: Imported fixture is a working mapping
Importing the legacy-orders fixture on SQLite, PostgreSQL and SQL Server SHALL produce a model that `karu validate` and
`karu db verify` accept with no errors on that database, and that maps every table, key column and column the
committed sample maps, as listed or ignored columns. Server runs use `KARU_TEST_POSTGRES` or `KARU_TEST_SQLSERVER` and are skipped without it.

#### Scenario: SQLite fixture round trip
- **GIVEN** a starter folder whose `default` data source is a SQLite file built from `fixtures/sqlite.sql`
- **WHEN** the import runs and then `karu validate` and `karu db verify` run on the folder
- **THEN** both exit 0, and the generated files equal the committed golden files

#### Scenario: PostgreSQL fixture round trip
- **GIVEN** `fixtures/postgresql.sql` loaded into a test schema of the server `KARU_TEST_POSTGRES` names
- **WHEN** the import runs with `--schema` of that test schema and then `karu db verify` runs
- **THEN** verify reports no errors, and the generated files equal the committed golden files once the test schema name is replaced

#### Scenario: SQL Server fixture round trip
- **GIVEN** `fixtures/sqlserver.sql` loaded into a test schema of the server `KARU_TEST_SQLSERVER` names
- **WHEN** the import runs with `--schema` of that test schema and then `karu db verify` runs
- **THEN** verify reports no errors, and the generated files equal the committed golden files once the test schema name is replaced

### Requirement: References to uuid and string keys
A foreign key to an imported table with a uuid or string key SHALL become a reference like one to an integer key.

#### Scenario: Territory references a shipper
- **GIVEN** `territories.shipper_id uuid REFERENCES shippers (shipper_id)` and both tables imported
- **WHEN** the import runs
- **THEN** `Territories` has `shipper: Shippers?` with column `shipper_id`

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

### Requirement: Generated columns on import
A column the database generates (a SQL Server `rowversion` or computed column) SHALL get no field and SHALL be listed in
`ignore:` with a note, not a warning, saying the database generates it. It MUST NOT make the entity read-only.

#### Scenario: Rowversion and computed column
- **GIVEN** a SQL Server table `stock` with `id int IDENTITY PRIMARY KEY`, `qty int NOT NULL`, `Version rowversion` and `Total AS (qty * 2)`
- **WHEN** the import runs
- **THEN** the entity has fields for `qty` only, its storage entry holds `ignore: [Version, Total]` (table order; decided during apply), it is not read-only, and the diagnostics hold one note for each of the two columns
