## ADDED Requirements

### Requirement: Generated columns on import
A column the database generates (a SQL Server `rowversion` or computed column) SHALL get no field and SHALL be listed in
`ignore:` with a note, not a warning, saying the database generates it. It MUST NOT make the entity read-only.

#### Scenario: Rowversion and computed column
- **GIVEN** a SQL Server table `stock` with `id int IDENTITY PRIMARY KEY`, `qty int NOT NULL`, `Version rowversion` and `Total AS (qty * 2)`
- **WHEN** the import runs
- **THEN** the entity has fields for `qty` only, its storage entry holds `ignore: [Version, Total]` (table order; decided during apply), it is not read-only, and the diagnostics hold one note for each of the two columns

## MODIFIED Requirements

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

### Requirement: Wide integers are flagged
A PostgreSQL or SQL Server `bigint` column that is neither a key nor a reference SHALL become an `int` field with a warning that values
outside the 32-bit range fail to read (amended during apply after review).

#### Scenario: Bigint column
- **GIVEN** the legacy-orders view `product_sales` on PostgreSQL, whose `units_sold` is `bigint`
- **WHEN** the import runs
- **THEN** `unitsSold` is `int?` and a warning names `units_sold` and `bigint`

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
