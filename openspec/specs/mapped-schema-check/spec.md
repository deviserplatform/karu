# mapped-schema-check Specification

## Purpose
Checks every mapped entity against the live database before Karu serves it, so a mapping that does not fit the
existing tables fails at startup, in scenario runs or in CI, never on a user's request.

## Requirements

### Requirement: Mapped entities checked against the database
The mapped schema check SHALL compare each mapped entity with the schema read from the selected data source and report
errors and warnings that name the entity, the table and the column. A model without mapped entities MUST NOT read the
schema and reports nothing.

#### Scenario: Fixture matches the sample
- **GIVEN** `samples/legacy-orders` and a database built by its fixture script, on SQLite or PostgreSQL, or on SQL Server with the SQL Server form of the sample's storage file
- **WHEN** the check runs
- **THEN** it reports no errors

#### Scenario: Pilot model has nothing to check
- **GIVEN** the pilot model, which has no mapped entities
- **WHEN** the runtime starts
- **THEN** the database schema is not read and startup behaves as before

### Requirement: Tables, columns and types
The check MUST report an error when a mapped table or view is missing, a mapped column (key, field, owner or soft
delete) is missing, a column's type family does not fit the field type, or a declared physical `type` of the active
dialect differs from the column's native type. A column narrower than the model (length, precision) is a warning.

#### Scenario: Missing column
- **GIVEN** the legacy-orders fixture with column `ShipCity` dropped from `Orders`
- **WHEN** the check runs
- **THEN** it reports an error naming `Sales.Order`, `Orders` and `ShipCity`

#### Scenario: Incompatible type
- **GIVEN** a mapped decimal field on a column of family text
- **WHEN** the check runs
- **THEN** it reports an error saying the column is text and the field is decimal

#### Scenario: Declared type differs
- **GIVEN** a storage file with `dialect: postgresql` and `orderDate: { column: OrderDate, type: timestamptz }`, and `OrderDate` of type `timestamp`
- **WHEN** the check runs on PostgreSQL
- **THEN** it reports an error saying the declared type is timestamptz and the column is timestamp without time zone

#### Scenario: Declared type ignored on another dialect
- **GIVEN** the same storage file
- **WHEN** the check runs on SQLite
- **THEN** the declared type is not compared

#### Scenario: Shorter text column
- **GIVEN** a field `companyName` with `max: 60` mapped to a `varchar(40)` column
- **WHEN** the check runs
- **THEN** it reports a warning saying values longer than 40 characters cannot be stored

#### Scenario: Declared type differs on SQL Server
- **GIVEN** a storage file with `dialect: sqlserver` and `customerCode: { column: CustomerCode, type: nchar(8) }`, and `CustomerCode` of type `char(8)`
- **WHEN** the check runs on SQL Server
- **THEN** it reports an error saying the declared type is nchar(8) and the column is char(8)

#### Scenario: SQL Server type families
- **GIVEN** a storage file with `dialect: sqlserver` mapping an int field on `tinyint`, a decimal field on `money`, a bool field on `bit` and a string field on `nvarchar(max)`
- **WHEN** the check runs on SQL Server
- **THEN** it reports no error for these columns

### Requirement: PostgreSQL timestamps without time zone
On PostgreSQL, a datetime field or timestamp soft-delete column on a `timestamp without time zone` column MUST declare
`type: timestamp` in a storage file with `dialect: postgresql` (error otherwise). Such a column SHALL hold UTC wall-clock
time: values are written as UTC without an offset and read back as UTC.

#### Scenario: Undeclared timestamp column
- **GIVEN** `orderDate: OrderDate` without a `type`, and `OrderDate` of type `timestamp` on PostgreSQL
- **WHEN** the check runs on PostgreSQL
- **THEN** it reports an error saying `OrderDate` has no time zone and the mapping must declare `type: timestamp`

#### Scenario: UTC round trip
- **GIVEN** `orderDate: { column: OrderDate, type: timestamp }`
- **WHEN** a client creates an order with `orderDate` `2026-10-28T09:05:00+01:00` on PostgreSQL
- **THEN** the column holds `2026-10-28 08:05:00` and the order reads back with `orderDate` `2026-10-28T08:05:00Z`

### Requirement: Nullability
For a writable entity the check MUST report an error when an optional field is on a `NOT NULL` column without a
default, because a create without the field would fail. A required field on a nullable column is a warning.

#### Scenario: Optional field on a not-null column
- **GIVEN** an optional field `contactName` mapped to a `NOT NULL` column without a default on a writable entity
- **WHEN** the check runs
- **THEN** it reports an error naming the field and the column

### Requirement: Keys and generation
The key column MUST be the table's primary key or be covered by a unique index (error otherwise); a unique index but no
primary key is a warning. For a writable entity `identity` MUST find an identity, serial or rowid column, `sequence` an
existing sequence, and `default` a column default or identity. A view's key is not checked.

#### Scenario: Key is not unique
- **GIVEN** a mapped entity whose id column is neither the primary key nor covered by a unique index
- **WHEN** the check runs
- **THEN** it reports an error saying the key column does not identify one row

#### Scenario: Identity expected
- **GIVEN** `generate: identity` on a writable entity whose key column has no identity and no default
- **WHEN** the check runs
- **THEN** it reports an error saying the database does not generate the key

#### Scenario: Missing sequence
- **GIVEN** `generate: { sequence: employee_seq }` and no such sequence on PostgreSQL or on SQL Server
- **WHEN** the check runs
- **THEN** it reports an error naming `employee_seq`

#### Scenario: SQL Server identity
- **GIVEN** `generate: identity` on a writable entity whose SQL Server key column is `int IDENTITY(1,1)`
- **WHEN** the check runs
- **THEN** it reports nothing about the key

### Requirement: Foreign keys of references
For a reference between mapped entities, a database foreign key on its column that points at another table MUST be an
error, and a missing foreign key is a warning.

#### Scenario: Foreign key to another table
- **GIVEN** `Sales.Order.customer` mapped to `CustomerID`, and a foreign key from `Orders.CustomerID` to table `employees`
- **WHEN** the check runs
- **THEN** it reports an error saying the reference targets `Customers` but the foreign key points at `employees`

### Requirement: Unmapped columns, views and soft-delete columns
An unmapped `NOT NULL` column without a default on a writable entity MUST be an error; other unmapped columns not in
`ignore` are notes. A writable entity on a view is a warning. A soft-delete column MUST be datetime for `timestamp`
and boolean (SQLite integer, SQL Server `bit`) for `flag`.

#### Scenario: Required unmapped column
- **GIVEN** a writable `Customer` and a `NOT NULL` column `Region` without a default that the mapping neither lists nor ignores
- **WHEN** the check runs
- **THEN** it reports an error saying creates would fail because `Region` is required

#### Scenario: Ignored column
- **GIVEN** `Customer` with `ignore: [RowVersion]` and column `RowVersion NOT NULL DEFAULT 1`
- **WHEN** the check runs
- **THEN** it reports nothing about `RowVersion`

#### Scenario: Writable entity on a view
- **GIVEN** an entity mapped to view `product_sales` without `readOnly: true`
- **WHEN** the check runs
- **THEN** it reports a warning saying the entity is writable but `product_sales` is a view

#### Scenario: Flag column of the wrong type
- **GIVEN** `softDelete: { column: is_deleted, kind: flag }` and `is_deleted` of family text
- **WHEN** the check runs
- **THEN** it reports an error saying a flag column must be boolean

### Requirement: Startup check of mapped entities
At startup the runtime SHALL run the check on the selected data source after the migration status check. Any error
MUST stop startup with exit code 3 and print every error; warnings and notes MUST be logged, and startup continues.

#### Scenario: Startup on a broken mapping
- **GIVEN** `samples/legacy-orders` on a SQLite database where table `order_items` is missing
- **WHEN** the runtime starts
- **THEN** it exits with code 3 and prints an error naming `Sales.OrderItem` and `order_items`

#### Scenario: Startup with warnings
- **GIVEN** a mapping whose only finding is a missing foreign key
- **WHEN** the runtime starts
- **THEN** it serves the API and its log holds a warning naming the reference

### Requirement: Verify command
`karu db verify <folder> [--datasource <name>]` SHALL validate the model, select the data source as `karu migrate`
does, run the check, print one line per finding with its severity, and exit 1 on any error, 0 otherwise with
`mapped tables match the model`. It MUST NOT write to the database.

#### Scenario: Verify the sample
- **GIVEN** `samples/legacy-orders` with its SQLite database built from `fixtures/sqlite.sql`
- **WHEN** `karu db verify samples/legacy-orders` runs
- **THEN** it exits 0 and prints `mapped tables match the model`

#### Scenario: Verify a PostgreSQL data source
- **GIVEN** the legacy-orders fixture loaded into the PostgreSQL database that `KARU_TEST_POSTGRES` names
- **WHEN** `karu db verify samples/legacy-orders --datasource postgres` runs with the data source's variable set
- **THEN** it exits 0

#### Scenario: Verify finds an error
- **GIVEN** the SQLite database with `Orders.ShipCity` dropped
- **WHEN** `karu db verify samples/legacy-orders` runs
- **THEN** it exits 1 with an `error` line naming `Orders` and `ShipCity`

#### Scenario: Usage error
- **WHEN** `karu db verify` runs without a folder, or `karu db` runs with an unknown subcommand
- **THEN** it exits 2 with the usage text

#### Scenario: Verify a SQL Server data source
- **GIVEN** `fixtures/sqlserver.sql` loaded into a test schema of the server `KARU_TEST_SQLSERVER` names, and a copy of `samples/legacy-orders` with a `sqlserver` data source and the SQL Server form of its storage file
- **WHEN** `karu db verify <copy> --datasource sql` runs with the data source's variable set
- **THEN** it exits 0 and prints `mapped tables match the model`

### Requirement: Connection secrets never printed
The check, the verify command and the startup messages MUST NOT print a connection string or any part of it, including
when the server cannot be reached.

#### Scenario: Unreachable server
- **GIVEN** data source `postgres` whose connection string contains a password and points at a port where no server listens
- **WHEN** `karu db verify <folder> --datasource postgres` runs
- **THEN** it exits 1 saying data source `postgres` cannot be reached, and the output contains no part of the connection string

### Requirement: Key column types
The check SHALL compare a mapped key column, and every reference column, with the key type: an int key needs an
integer column, a uuid key a `uuid` column on PostgreSQL, a `uniqueidentifier`
column on SQL Server or a text column on SQLite, and a string key a text column (`text`, `varchar(n)`, `nvarchar(n)`,
`char(n)` or `nchar(n)`) whose declared length, if any, is not shorter than `max`. A mismatch is an error;
a longer column is fine.

#### Scenario: Uuid key on a text column on PostgreSQL
- **GIVEN** `id: uuid` mapped on a PostgreSQL column of type `text`
- **WHEN** the check runs
- **THEN** it reports an error saying the uuid key needs a `uuid` column

#### Scenario: String key longer than the column
- **GIVEN** `id: { type: string, assigned: true, max: 20 }` mapped on a `varchar(10)` column
- **WHEN** the check runs
- **THEN** it reports an error saying the column holds at most 10 characters and the key allows 20

#### Scenario: Reference to a string key on an integer column
- **GIVEN** a reference to a string-keyed entity mapped on an `integer` column
- **WHEN** the check runs
- **THEN** it reports an error naming the reference and the key type string

#### Scenario: Fixture with uuid and string keys
- **GIVEN** `samples/legacy-orders` on a database built from any of its three fixtures, on SQL Server with the SQL Server form of its storage file
- **WHEN** `karu db verify` runs
- **THEN** it reports no error for `Shipper` and `Territory`

### Requirement: SQL Server date-time columns without a time zone
On SQL Server, a datetime field or timestamp soft-delete column on a `datetime`, `datetime2` or `smalldatetime` column
MUST declare that type (size optional) in a storage file with `dialect: sqlserver`; the check reports an error
otherwise. A `datetimeoffset` column needs no declaration. `timestamp` on SQL Server means `rowversion`, not a date-time.

#### Scenario: Undeclared datetime2 column
- **GIVEN** `orderDate: OrderDate` without a `type` in a storage file with `dialect: sqlserver`, and `OrderDate` of type `datetime2(3)`
- **WHEN** the check runs on SQL Server
- **THEN** it reports an error saying `OrderDate` has no time zone and the mapping must declare `type: datetime2` in a storage file with `dialect: sqlserver`

#### Scenario: Unchanged sample on SQL Server
- **GIVEN** `samples/legacy-orders` as committed (`dialect: postgresql`) with a `sqlserver` data source, over `fixtures/sqlserver.sql`
- **WHEN** the check runs on SQL Server
- **THEN** it reports this error for `Orders.OrderDate`, `Orders.CancelledAt` and `order_details.removed_at`, and no other error

#### Scenario: Declared timestamp on SQL Server
- **GIVEN** `orderDate: { column: OrderDate, type: timestamp }` in a storage file with `dialect: sqlserver`, and `OrderDate` of type `datetime2(3)`
- **WHEN** the check runs on SQL Server
- **THEN** it reports an error saying the declared type is timestamp and the column is datetime2(3)

### Requirement: Generated columns
A column the database generates (a SQL Server `rowversion` or computed column) MUST NOT be mapped to a field, owner,
key or soft-delete column of a writable entity; the check reports an error naming the column. A read-only entity may
map it. An unmapped generated column MUST NOT be reported as required, and Karu MUST never write one.

#### Scenario: Writable field on a computed column
- **GIVEN** a writable entity whose field `total` is mapped to a computed column `Total`
- **WHEN** the check runs on SQL Server
- **THEN** it reports an error saying `Total` is generated by the database and cannot be written

#### Scenario: Read-only entity on a computed column
- **GIVEN** the same mapping on an entity with `readOnly: true`
- **WHEN** the check runs and a client reads the record
- **THEN** the check reports nothing about `Total` and the record holds the computed value

#### Scenario: Unmapped rowversion column
- **GIVEN** a writable entity on a table with a `NOT NULL` `rowversion` column `Version` that the mapping neither lists nor ignores
- **WHEN** the check runs and a client creates a record
- **THEN** the check reports no error about `Version`, and the create succeeds
