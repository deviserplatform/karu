## ADDED Requirements

### Requirement: Mapped entities on SQL Server
When `infra/datasources.yaml` declares a `sqlserver` data source, the loader SHALL accept mapped entities with the same
storage keys and rules as on PostgreSQL, and MUST NOT raise KARU727. Karu MUST NOT create, alter or drop a mapped table
on SQL Server. List, sort, filter, get, create, update and every delete strategy SHALL work on mapped SQL Server tables.

#### Scenario: Legacy orders with a SQL Server data source
- **GIVEN** `samples/legacy-orders` with a data source `sql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER }` added
- **WHEN** `karu validate` runs
- **THEN** it exits 0, reports no KARU727, and reports warning KARU726 at `sql`

#### Scenario: Legacy orders on SQL Server
- **GIVEN** `samples/legacy-orders/fixtures/sqlserver.sql` loaded into a SQL Server test schema, and the sample model with the SQL Server form of its storage file (`dialect: sqlserver`, `type: datetime2` in place of `type: timestamp`)
- **WHEN** the shared mapped behaviour tests run
- **THEN** every list, sort, filter, get, create, update and delete returns the same records and statuses as on SQLite and PostgreSQL

#### Scenario: Migrations leave mapped tables alone
- **GIVEN** the same model with a managed entity added and a `sqlserver` data source
- **WHEN** `karu migrations add` runs
- **THEN** the `sqlserver` script creates only the managed entity's table and names no mapped table

### Requirement: Statement's own row count on SQL Server
An update or delete on SQL Server SHALL count only the rows its own statement changed, whatever the table's triggers
write. A write that matches no row MUST answer 404 and write nothing to the record's table; a write that matches the
row MUST succeed. SQLite and PostgreSQL MUST send the same SQL as before this change.

#### Scenario: Update on a table with a trigger
- **GIVEN** the legacy-orders fixture on SQL Server with `AFTER UPDATE, DELETE` triggers on `Orders` and `order_items`, without `SET NOCOUNT ON`, that each insert three rows into an audit table
- **WHEN** a client updates order 1
- **THEN** the response is 200 and order 1 holds the new values

#### Scenario: Missing row with a trigger
- **GIVEN** the same triggers
- **WHEN** a client updates order 999, which does not exist
- **THEN** the response is 404 and `Orders` has no row 999

#### Scenario: Delete with a trigger
- **GIVEN** the same triggers
- **WHEN** a client deletes order item 1 (`delete: hard`), and then deletes order item 1 again
- **THEN** the first response is 204 and the second is 404

#### Scenario: Other dialects unchanged
- **GIVEN** the golden SQL of mapped and managed updates and deletes on SQLite and PostgreSQL
- **WHEN** the golden tests run
- **THEN** every golden file is unchanged

### Requirement: SQL Server date-time columns hold UTC
A datetime field or timestamp soft-delete column of a mapped entity on a SQL Server `datetime`, `datetime2` or
`smalldatetime` column SHALL hold UTC wall-clock time. Karu MUST write the UTC time without an offset, bound as the
column's own type so no precision is lost before the column's own rounding, and MUST read it back as UTC.

#### Scenario: UTC round trip on datetime2
- **GIVEN** `orderDate: { column: OrderDate, type: datetime2 }` on a `datetime2(3)` column
- **WHEN** a client creates an order with `orderDate` `2026-10-28T09:05:00.123+01:00`
- **THEN** the column holds `2026-10-28 08:05:00.123` and the order reads back with `orderDate` `2026-10-28T08:05:00.123Z`

#### Scenario: Filter on a datetime2 column
- **GIVEN** the same mapping and orders on `2024-03-01 09:30` and `2024-03-12 11:15`
- **WHEN** a client lists orders with `orderDate` after `2024-03-05T00:00:00Z`
- **THEN** only the order of 12 March is returned

#### Scenario: Timestamp soft delete
- **GIVEN** `softDelete: { column: CancelledAt, kind: timestamp, type: datetime2 }`
- **WHEN** a client deletes order 2 at 2026-01-01T00:00:00Z on the test clock
- **THEN** `CancelledAt` holds `2026-01-01 00:00:00.000` and order 2 is no longer listed

#### Scenario: datetime keeps its own precision
- **GIVEN** `{ column: Stamp, type: datetime }` on a `datetime` column
- **WHEN** a value at `2026-01-02T03:04:05.124Z` is written and read
- **THEN** it reads back as `2026-01-02T03:04:05.123Z`, the column's own 1/300-second rounding, with no time-zone shift

### Requirement: Database's own text comparison on mapped SQL Server columns
Karu SHALL add no `COLLATE` to a mapped column, neither in compiled queries nor in DDL it writes for mapped test tables.
Equality, ordering, unique pre-checks and key lookups on a mapped SQL Server column follow that column's collation,
while conditions Karu evaluates in memory compare exactly. With a binary collation the results MUST equal PostgreSQL's.

#### Scenario: Case-insensitive column in a list filter
- **GIVEN** a mapped `shipCity` on a column with collation `SQL_Latin1_General_CP1_CI_AS` holding `Berlin`
- **WHEN** a client lists with `shipCity` equal to `berlin`
- **THEN** the row with `Berlin` is returned

#### Scenario: Unique check on a case-insensitive column
- **GIVEN** a mapped unique `name` on a case-insensitive column holding `Chai`
- **WHEN** a client creates a record with `name` `chai`
- **THEN** the response is 422 with code `unique` on `name`

#### Scenario: No collation in compiled SQL
- **GIVEN** the mapped list, filter and unique-check golden SQL files for SQL Server
- **WHEN** the golden tests run
- **THEN** no compiled statement on a mapped table contains `COLLATE`

#### Scenario: Mapped test table without collation
- **GIVEN** a mapped entity with a string field
- **WHEN** the SQL Server DDL for its test table is rendered
- **THEN** the string column has no `COLLATE` clause

### Requirement: Sequence keys on SQL Server
A mapped entity with `generate: { sequence: <name> }` on SQL Server SHALL take its key from `NEXT VALUE FOR` that
sequence, with the name quoted per part (`[sales].[order_seq]`), never bound or concatenated unquoted, and the insert
MUST return the key.

#### Scenario: Insert with a sequence key
- **GIVEN** `Sales.Employee` mapped with `id: { column: employee_id, generate: { sequence: employee_seq } }` and sequence `employee_seq` starting at 100
- **WHEN** a client creates an employee
- **THEN** the response is 201 with `id` 100 and the row's `employee_id` is 100

#### Scenario: Sequence golden SQL
- **GIVEN** the same mapping
- **WHEN** the insert is compiled for SQL Server
- **THEN** it matches the golden file `mapped_write_insert_sequence.sqlserver.sql`, which takes the key from `NEXT VALUE FOR` with the sequence name in brackets, one pair per name part

## REMOVED Requirements

### Requirement: Mapped entities refused on SQL Server
**Reason**: Mapped entities now work on SQL Server (requirement "Mapped entities on SQL Server"), and KARU727 is
retired.
**Migration**: None needed. Models that were refused now load. Altered and new tables on SQL Server stay covered by
"Changed tables on SQL Server" and the schema-migrations requirements.
