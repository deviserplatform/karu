# sqlserver-dialect Specification

## Purpose
Defines how the SQL Server dialect provider stores and reads every field type, which tables and constraints it creates,
how it queries, matches text, writes, locks and reads snapshots, how it creates platform tables and runs scripts, which
features it refuses until later changes, and how it is tested against a real server.

## Requirements

### Requirement: SQL Server data source
A `sqlserver` data source SHALL connect with the connection string held by its `connectionEnv` variable. Karu MUST
support SQL Server 2019 and later. The connection string MUST NOT appear in logs or error messages. Each unit of work
SHALL open its own connection, and closed connections MAY return to the driver's pool.

#### Scenario: Variable unset
- **GIVEN** `sql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER }` selected and `KARU_SQLSERVER` unset
- **WHEN** the runtime starts
- **THEN** it exits 2 saying environment variable `KARU_SQLSERVER` for data source `sql` is not set

#### Scenario: Refused login keeps the password secret
- **GIVEN** a connection string holding `Password=secret` and a server that refuses the login
- **WHEN** the runtime starts
- **THEN** it exits non-zero saying the data source `sql` cannot be reached, and neither the log nor the message contains `secret`

### Requirement: SQL Server storage form per field type
The SQL Server provider SHALL store the default id and integer references as `bigint`, int as `int`, decimal as
`decimal(<precision>,<scale>)`, bool as `bit`, date as `date`, datetime as `datetimeoffset(3)` written in UTC, uuid
keys as `uniqueidentifier`, and string and enum values as `nvarchar(<max>)`, or `nvarchar(max)` when no `max` is
declared, with collation `Latin1_General_100_BIN2`. Values read back MUST equal those read on SQLite.

#### Scenario: Decimal keeps its scale
- **GIVEN** a decimal field with precision 12 and scale 2 and the value 150
- **WHEN** it is stored and read back on SQL Server
- **THEN** the value read is exactly 150.00

#### Scenario: Datetime stored in UTC
- **GIVEN** a datetime value 2026-10-28T09:05:00+01:00
- **WHEN** it is stored and read back on SQL Server
- **THEN** the value read is 2026-10-28T08:05:00Z

#### Scenario: Uuid and text round trip
- **GIVEN** a uuid-keyed record whose string field holds `Ärger 😀 ﬁ`
- **WHEN** it is stored and read back on SQL Server
- **THEN** the key reads back as the same lower-case uuid text and the string reads back unchanged

### Requirement: SQL Server column types and constraints
Required fields MUST be `NOT NULL`. The default `id` MUST be `bigint IDENTITY(1,1)` with a primary key named
`pk_<table>`. A generated uuid id MUST default to `NEWID()` through `df_<table>_id`. A reference MUST have a foreign key
`fk_<table>_<column>` and an index `ix_<table>_<column>`. A check MUST be named `ck_<table>_<column>`. A unique field
MUST get a filtered unique index `ux_<table>_<column>` with `WHERE "deleted_at" IS NULL`.

#### Scenario: Create-table DDL for Product
- **GIVEN** the pilot metamodel
- **WHEN** the SQL Server DDL generator renders the operations for Product
- **THEN** it produces `CREATE TABLE "catalogue_product"` with `"id" bigint IDENTITY(1,1) CONSTRAINT "pk_catalogue_product" PRIMARY KEY`, `"deleted_at" datetimeoffset(3)`, `"sku" nvarchar(` with `COLLATE Latin1_General_100_BIN2 NOT NULL`, `"brand_id" bigint NOT NULL CONSTRAINT "fk_catalogue_product_brand_id" REFERENCES "catalogue_brand" ("id")`, `"price" decimal(12,2) NOT NULL`, `CREATE UNIQUE INDEX "ux_catalogue_product_sku" ... WHERE "deleted_at" IS NULL` and `CREATE INDEX "ix_catalogue_product_brand_id"`, matching a stored golden file byte for byte without a server

#### Scenario: Soft-deleted SKU reused
- **GIVEN** a SQL Server database with a product with SKU `TV-55-OLED` whose `deleted_at` is set
- **WHEN** another product with SKU `TV-55-OLED` is inserted
- **THEN** the insert succeeds

### Requirement: SQL Server identifiers quoted, values parameterised
All identifiers in SQL generated for SQL Server MUST come from the metamodel and be quoted. Every value MUST be bound
as a parameter, including paging limits and text-match patterns. The platform schema name is the only identifier
written into platform scripts, and it MUST be validated and quoted first.

#### Scenario: Injection attempt in a value
- **GIVEN** a SQL Server database and a create request whose `name` is `x'); DROP TABLE catalogue_product; --`
- **WHEN** the row is inserted
- **THEN** the product is stored with that exact name and the table still exists

### Requirement: SQL Server insert returns the key
An insert SHALL return the record's key from the same statement through `OUTPUT INSERTED.<key> INTO` a table variable
and a `SELECT` of it. Plain `OUTPUT` without `INTO` MUST NOT be used, because SQL Server refuses it on a table with an
enabled trigger.

#### Scenario: Two inserts
- **GIVEN** a SQL Server database
- **WHEN** two products are created one after the other
- **THEN** each receives a distinct id and the second id is greater than the first

#### Scenario: Table with a trigger
- **GIVEN** a Karu-created table to which a test added an enabled AFTER INSERT trigger that writes another table
- **WHEN** a record is created through the record service
- **THEN** the create succeeds and returns the new key

### Requirement: SQL Server unique and foreign key violations mapped
A unique index or primary key violation on SQL Server MUST be reported as a unique violation on the field that owns
the index, and a foreign key violation as the reference field's error, the same way as on the other databases, never
as a raw database error.

#### Scenario: Duplicate SKU
- **GIVEN** a SQL Server database with a live product with SKU `TV-55-OLED`
- **WHEN** another product with SKU `TV-55-OLED` is inserted
- **THEN** the provider reports a unique violation on field `sku`

#### Scenario: Duplicate assigned string id
- **GIVEN** an entity with an assigned string id and a record with id `A-1`
- **WHEN** another record with id `A-1` is inserted
- **THEN** the provider reports a unique violation on field `id`

### Requirement: Trailing spaces in SQL Server comparisons
SQL Server ignores trailing spaces when it compares text with `=` and in unique indexes. Karu SHALL accept this
difference and document it. `contains` and `startsWith` still treat trailing spaces as significant. Stored values MUST
keep their trailing spaces.

#### Scenario: Unique value differing by a trailing space
- **GIVEN** a SQL Server database with a live product with SKU `A`
- **WHEN** another product with SKU `A ` is inserted
- **THEN** the provider reports a unique violation on field `sku`, and the first product's SKU still reads back as `A`

### Requirement: SQL Server query compilation
The SQL Server query compiler SHALL compile every resolved query shape the SQLite compiler supports, with the same
results. That covers columns, reference joins, conditions, sort with the key tie-break, limit, offset and count. The
compiled SQL MUST match stored `.sqlserver.sql` golden files without a server. NULLs sort first when ascending.

#### Scenario: Golden SQL for SQL Server
- **GIVEN** the golden-SQL test queries
- **WHEN** they are compiled with the SQL Server provider's compiler
- **THEN** the SQL matches the stored `.sqlserver.sql` golden files byte for byte

#### Scenario: Paging past the end
- **GIVEN** a SQL Server database with three brands
- **WHEN** a list with page size 2 asks for page 3
- **THEN** it returns no rows and a total of 3

### Requirement: ASCII-only case folding in SQL Server text matching
On SQL Server, `contains` and `startsWith` MUST match ASCII letters regardless of case and every other character
exactly, as ADR-0002 defines. `%`, `_`, `\` and `[` in the value MUST match literally. Text columns keep their binary
collation while matching.

#### Scenario: ASCII letters ignore case
- **GIVEN** a SQL Server database with brands `Lumen` and `LUMINA`
- **WHEN** a lookup with `q=lum` runs
- **THEN** both brands are returned

#### Scenario: Non-ASCII letters keep case
- **GIVEN** a SQL Server database with brands `Ärger` and `ärger`
- **WHEN** a lookup with `q=är` runs
- **THEN** only `ärger` is returned

#### Scenario: Brackets are literal
- **GIVEN** a SQL Server database with brands `a[1]`, `a1` and `b1`
- **WHEN** a lookup with `q=a%5B1` runs
- **THEN** only `a[1]` is returned

#### Scenario: Wildcards are literal
- **GIVEN** a SQL Server database with brands `50% off` and `500 off`
- **WHEN** a lookup with `q=50%25` runs
- **THEN** only `50% off` is returned

### Requirement: SQL Server parameter limit
A statement that would bind more values than SQL Server accepts in one statement MUST be refused before it is sent. The
API SHALL answer 422 with error code `tooManyValues` and a message naming the number needed and the limit. The values
MUST NOT be split across statements. SQLite and PostgreSQL behave as before.

#### Scenario: Too many ids in one request
- **GIVEN** a running SQL Server application and a request whose processing binds more values than the limit in one query
- **WHEN** the request is sent
- **THEN** the response is 422 with code `tooManyValues`, the message names the limit, and the database received no statement for that query

#### Scenario: At the limit
- **GIVEN** a query binding exactly the limit's number of values on SQL Server
- **WHEN** it runs
- **THEN** it succeeds

### Requirement: SQL Server write gate
A root write that needs the approval writer gate SHALL take an exclusive application lock owned by its transaction.
When the lock is not granted within the gate timeout, the write MUST fail with the existing busy error (503
`approvalBusy`), and its transaction MUST be rolled back. The lock MUST be released when the transaction ends.

#### Scenario: Gate held by another writer
- **GIVEN** two connections to one SQL Server database, the first holding the writer gate in an open transaction
- **WHEN** the second asks for the gate with a 200 ms timeout
- **THEN** it fails with the busy error after about 200 ms, and its transaction is rolled back

#### Scenario: Gate released on rollback
- **GIVEN** a transaction holding the writer gate
- **WHEN** it is rolled back
- **THEN** another connection gets the gate at once

### Requirement: SQL Server read snapshot
A consistent read SHALL run in a `SNAPSHOT` transaction that does not wait for open writers. When it ends, the provider
MUST set the connection back to `READ COMMITTED` before the connection returns to the pool. That way, later statements
on a pooled connection never run at `SNAPSHOT`.

#### Scenario: Reader does not block
- **GIVEN** a writer with an uncommitted change to a product
- **WHEN** another connection reads the product in a read snapshot
- **THEN** the read returns the committed value without waiting

#### Scenario: Isolation does not leak
- **GIVEN** a read snapshot that has ended and its connection returned to the pool
- **WHEN** the next unit of work opens a pooled connection and runs a statement outside a transaction
- **THEN** the session's isolation level is `READ COMMITTED`

### Requirement: SQL Server database checked before use
Before writing anything, startup MUST exit 3 and `karu migrate` MUST exit 1 in two cases. One is a database that does
not allow `SNAPSHOT` isolation: the message names the data source and prints the `ALTER DATABASE ... SET
ALLOW_SNAPSHOT_ISOLATION ON` statement. The other is a server older than SQL Server 2019: the message names the
version found.

#### Scenario: Snapshot isolation off
- **GIVEN** an empty SQL Server database whose `ALLOW_SNAPSHOT_ISOLATION` is off
- **WHEN** `karu migrate` runs
- **THEN** it exits 1 printing `ALTER DATABASE [<database>] SET ALLOW_SNAPSHOT_ISOLATION ON;`, and the database still holds no table

#### Scenario: Snapshot isolation on
- **GIVEN** the same database after the printed statement has run
- **WHEN** `karu migrate` runs and the runtime starts
- **THEN** both succeed

### Requirement: Scripts split into batches on SQL Server
On SQL Server, a migration or platform script SHALL be split into batches at each line holding only `GO`, in any case,
outside strings and comments. All batches of one script run in one transaction, and a failing batch rolls back the
whole script. The checksum MUST cover the script text as written. A `GO` with a count MUST be refused. Other databases
run each script as one command.

#### Scenario: Add and fill across a batch
- **GIVEN** a SQL Server application script that creates a table, then `GO`, then a `CREATE VIEW` over it
- **WHEN** `karu migrate` runs
- **THEN** the table and the view exist and the journal records the script once with the checksum of its full text

#### Scenario: Failing second batch
- **GIVEN** a script whose first batch creates a table and whose second batch fails
- **WHEN** `karu migrate` runs
- **THEN** it reports the script as failed, the table does not exist, and the journal does not record the script

#### Scenario: GO inside a string
- **GIVEN** a script with an insert whose text value spans lines and holds a line `GO`
- **WHEN** `karu migrate` runs
- **THEN** the script runs as one batch and the stored value holds the line `GO`

### Requirement: Platform tables on SQL Server
On SQL Server, all platform tables SHALL be created at once, in their current shape, by one platform script with
version 7. The platform schema MUST be set by the provider, replacing a placeholder in the script after the checksum is
taken. Unset, the tables go into the connection's default schema. Text columns MUST use the binary collation, and every
index key MUST fit SQL Server's size limit.

#### Scenario: Fresh database
- **GIVEN** an empty SQL Server database with snapshot isolation allowed and no platform schema
- **WHEN** the runtime starts
- **THEN** the default schema holds the 16 platform tables and `karu_platform_migrations`, whose only row is version 7

#### Scenario: Platform schema declared
- **GIVEN** an empty SQL Server database and a data source with `platformSchema: karu`
- **WHEN** `karu migrate` runs and then the runtime starts
- **THEN** schema `karu` holds the platform tables, `karu_platform_migrations` and `karu_migrations`, and the default schema holds only the application's tables

#### Scenario: Features work end to end
- **GIVEN** a model with approvals, audit, notifications, a scheduled job and an idempotent command, on SQL Server
- **WHEN** a record is created, approved, audited, notified, a job runs and the command is repeated with the same key
- **THEN** every step succeeds as on PostgreSQL

### Requirement: Guard against two platform histories on SQL Server
Startup MUST exit 3 and `karu migrate` MUST exit 1 before writing anything when the connection's default schema already
holds platform tables and `platformSchema` names another schema. The message SHALL list one `ALTER SCHEMA ... TRANSFER`
per table. When both schemas hold `karu_platform_migrations`, it names both and gives no steps. A `platformSchema`
equal to the default schema MUST be refused the same way.

#### Scenario: Existing install opts in
- **GIVEN** a SQL Server database whose platform tables are in the default schema `dbo`, and the data source now sets `platformSchema: karu`
- **WHEN** the runtime starts
- **THEN** it exits 3 listing `ALTER SCHEMA "karu" TRANSFER "dbo"."karu_user";` among the steps, and nothing is created in `karu`

#### Scenario: Platform schema is the default schema
- **GIVEN** a login whose default schema is `karu`, and `platformSchema: karu`
- **WHEN** `karu migrate` runs
- **THEN** it exits 1 saying platformSchema `karu` would also hold the application's tables

### Requirement: Concurrent first sign-in on SQL Server
Signing a user in on SQL Server SHALL update the user row by subject and insert it only when no row matched, in a way
that two first sign-ins of the same subject at once create exactly one user. Both get the same user id.

#### Scenario: Two first sign-ins at once
- **GIVEN** a SQL Server database without a user for subject `alice`
- **WHEN** two connections sign `alice` in at the same time
- **THEN** both succeed with the same user id, and `karu_user` holds one row for `alice`

### Requirement: SQL Server tests
The provider behaviour tests SHALL run on SQL Server against the server named by `KARU_TEST_SQLSERVER`, each test as its
own login, database user and schema, all dropped afterwards. They MUST be reported as skipped, not passed or failed,
when the variable is unset, unless `KARU_TEST_SQLSERVER_REQUIRED` is `true`: then they MUST fail naming the variable. Golden DDL and SQL tests MUST run without a server.

#### Scenario: No test server
- **GIVEN** `KARU_TEST_SQLSERVER` is unset
- **WHEN** the backend tests run
- **THEN** the SQL Server database tests are reported as skipped and the SQL Server golden DDL and SQL tests run and pass

#### Scenario: Test server available
- **GIVEN** `KARU_TEST_SQLSERVER` holds the connection string of the local SQL Server container
- **WHEN** the backend tests run
- **THEN** the SQL Server database tests run, each connected as its own login with its own default schema, and no test login, user or schema remains afterwards

#### Scenario: Server required but not named
- **GIVEN** `KARU_TEST_SQLSERVER_REQUIRED` is `true` and `KARU_TEST_SQLSERVER` is unset
- **WHEN** the backend tests run
- **THEN** every SQL Server database test fails with a message naming `KARU_TEST_SQLSERVER`, no SQL Server test is reported as skipped, and the golden DDL and SQL tests still pass

### Requirement: Changed tables on SQL Server
On SQL Server, `karu migrations add` SHALL render every change to an existing table that PostgreSQL renders. It MUST
drop the `ux_`/`ix_` indexes and `fk_` constraints of a column before it alters or drops that column, and recreate the
ones the model keeps afterwards. Renames MUST rename the column's indexes and `fk_` constraint to match. Each statement
MUST be followed by a `GO` line. Text columns keep the binary collation.

#### Scenario: Alter DDL for Product on SQL Server
- **GIVEN** a code-built Product changed by adding optional `ean`, renaming `warrantyMonths` to `warrantyPeriod`, widening `price` to decimal 15,2, changing `status` from enum to string and making `name` unique
- **WHEN** the SQL Server DDL generator renders the operations
- **THEN** the script matches a stored golden file byte for byte, without a database server, and each of its statements is followed by a line `GO`

#### Scenario: Reference column renamed on SQL Server
- **GIVEN** Product's reference field `brand` renamed to `maker`, and a test server
- **WHEN** the generated script is applied
- **THEN** the column `maker_id` keeps every value, the index is `ix_catalogue_product_maker_id`, the constraint `fk_catalogue_product_maker_id` still refuses a missing brand, and no index or constraint keeps the old name

#### Scenario: Indexed reference made required
- **GIVEN** Product's optional reference `brand`, set on every product, made required, and a test server
- **WHEN** the generated script is applied
- **THEN** `brand_id` is NOT NULL, and `ix_catalogue_product_brand_id` and `fk_catalogue_product_brand_id` exist again

#### Scenario: Required field added to rows
- **GIVEN** two products and a new field `grade: { type: enum, values: [A, B], default: A, required: true }`, and a test server
- **WHEN** the generated script is applied
- **THEN** both products read `grade` `A`, and the column is NOT NULL

### Requirement: SQL Server conversions keep SQLite's stored values
On SQL Server, automatic conversions SHALL store the same values as SQLite and PostgreSQL: bool as `true`/`false`,
decimal as text with the field's scale, date as `yyyy-MM-dd`, datetime as UTC `yyyy-MM-dd HH:mm:ss.fff`, NULL kept. A
value the new column cannot hold MUST fail the script, which is then rolled back. A review conversion MUST be rendered
as on PostgreSQL: add a column, fill it from the placeholder, drop the old one, rename.

#### Scenario: Converted to string on SQL Server
- **GIVEN** a bool field holding true, false and NULL, a decimal field with scale 2 holding 19.9, and a datetime field holding 2026-10-28T09:05:00+01:00, all three changed to `string`, and a test server
- **WHEN** the generated script is applied
- **THEN** the stored strings are `true`, `false`, NULL, `19.90` and `2026-10-28 08:05:00.000`

#### Scenario: Int to decimal on SQL Server
- **GIVEN** products with `warrantyMonths` 12 and 24 changed to `{ type: decimal, required: true }`, and a test server
- **WHEN** the generated script is applied
- **THEN** the products read back 12.00 and 24.00 and the column is NOT NULL

#### Scenario: Value too long for the new column
- **GIVEN** a decimal field holding 12345.67 changed to `{ type: string, max: 5 }`, and a test server
- **WHEN** `karu migrate` applies the script
- **THEN** it exits 1 naming the script, the table and its rows are unchanged, and nothing is journalled

#### Scenario: Review conversion shape on SQL Server
- **GIVEN** Product's enum field `category` changed to `{ ref: Category }`
- **WHEN** the SQL Server DDL generator renders it
- **THEN** it adds `category_id bigint`, updates it from a `karu_review(...)` call, sets it NOT NULL when required, drops `category`, then adds `fk_catalogue_product_category_id` and creates `ix_catalogue_product_category_id`

### Requirement: Read-only login for sql queries on SQL Server
On SQL Server, sql queries SHALL run as the login of `readOnlyConnectionEnv`, in a transaction that is rolled back.
When the model has sql queries, startup MUST exit 2 when that variable is unset, and exit 3 when its login can write or
its default schema differs from the application connection's. Messages name the data source and the variable, never
its value.

#### Scenario: Reader login accepted
- **GIVEN** a model with sql query `BrandSummary`, a sqlserver data source `sql`, and `readOnlyConnectionEnv` naming a login whose user is only in `db_datareader`, with the application's default schema
- **WHEN** the runtime starts and a Manager runs `BrandSummary`
- **THEN** startup succeeds and the query returns the same rows as on PostgreSQL

#### Scenario: Login that can write refused
- **GIVEN** the same model, and `readOnlyConnectionEnv` naming a variable that holds the application's own connection string
- **WHEN** the runtime starts
- **THEN** it exits 3 saying the login of `readOnlyConnectionEnv` for data source `sql` can write, naming the permission found, and serves nothing

#### Scenario: Object grant refused
- **GIVEN** a reader login that was also granted INSERT on `catalogue_brand`
- **WHEN** the runtime starts
- **THEN** it exits 3 naming INSERT on `catalogue_brand`

#### Scenario: Different default schema refused
- **GIVEN** a reader login whose default schema is not the schema that holds the application's tables
- **WHEN** the runtime starts
- **THEN** it exits 3 naming both schemas

#### Scenario: Read-only variable unset
- **GIVEN** the same model and `readOnlyConnectionEnv: KARU_SQLSERVER_READ`, with `KARU_SQLSERVER_READ` unset
- **WHEN** the runtime starts
- **THEN** it exits 2 saying environment variable `KARU_SQLSERVER_READ` for data source `sql` is not set

#### Scenario: Read-only secret kept
- **GIVEN** a read-only variable holding `Password=secret` for a login the server refuses
- **WHEN** the runtime starts
- **THEN** it exits non-zero, and neither the log nor the message contains `secret`

#### Scenario: Migrate does not need the reader
- **GIVEN** the same model, with the read-only variable unset
- **WHEN** `karu migrate` runs
- **THEN** it succeeds

#### Scenario: Failure logged with the error number
- **GIVEN** a sql query with an int parameter `n` whose SQL Server file divides by zero on every row
- **WHEN** a Manager runs it with `p.n=1`
- **THEN** the response is 500 `sqlQueryFailed`, and the log names the query and `error code 8134`, SQL Server's error number, not the driver's constant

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

### Requirement: Backoffice sample on SQL Server
The backoffice sample SHALL declare a `sqlserver` data source after `default` and `postgres`, with `connectionEnv` and
`readOnlyConnectionEnv`. `default` (SQLite) MUST stay the default. Its `migrations/sqlserver/` MUST hold the same script
numbers and names as the other dialect folders, each byte-identical to what `karu migrations add` writes for SQL Server
at that step. Its sql query MUST have a `.sqlserver.sql` file. The other dialects' files MUST NOT change.

#### Scenario: Sample declares three data sources
- **GIVEN** `samples/backoffice`
- **WHEN** it is loaded
- **THEN** its data sources are `default` (sqlite, file `data/backoffice.db`), `postgres` (postgresql, `KARU_POSTGRES_CONNECTION`) and `sqlserver` (sqlserver, `KARU_SQLSERVER_CONNECTION`, read-only `KARU_SQLSERVER_READ`), in that order, and the active one is `default`

#### Scenario: Sample still validates and checks
- **GIVEN** `samples/backoffice` with its extensions built
- **WHEN** `karu validate samples/backoffice` and `karu migrations check samples/backoffice` run
- **THEN** both exit 0, without reading any connection variable

#### Scenario: Same script names in every folder
- **GIVEN** `samples/backoffice/migrations`
- **WHEN** the three dialect folders are listed
- **THEN** each holds exactly `0001_create_catalogue.sql`, `0002_add_premium.sql`, `0003_add_price_change.sql`, `0004_add_customers.sql` and `0005_add_tax_number.sql`

#### Scenario: Scripts replay the sample's history
- **GIVEN** a copy of the sample declaring all three dialects, rewound to its first migration, without a `migrations/` folder
- **WHEN** `karu migrations add` runs once per step of the sample's history (`create_catalogue`, `add_premium`, `add_price_change`, `add_customers`, `add_tax_number`), the model restored step by step
- **THEN** every written script of every dialect and the final snapshot are byte-identical to the committed files

#### Scenario: Other dialects untouched
- **GIVEN** the branch of this change
- **WHEN** `git diff origin/main -- samples/backoffice/migrations/sqlite samples/backoffice/migrations/postgresql samples/backoffice/migrations/model-snapshot.json samples/backoffice/features/catalogue/BrandSummary.sqlite.sql samples/backoffice/features/catalogue/BrandSummary.postgresql.sql` runs
- **THEN** it prints nothing

### Requirement: Backoffice sample migrated on SQL Server matches its model
A test SHALL apply the sample's `migrations/sqlserver/` scripts to an empty SQL Server schema and compare the result
with the schema the current model creates in one fresh script: every table, column type, length, precision, scale,
nullability, collation and identity, every key, index, foreign key, check and default constraint. The sample's
`BrandSummary.sqlserver.sql` MUST run on the migrated schema.

#### Scenario: Migrated schema equals a fresh one
- **GIVEN** `KARU_TEST_SQLSERVER` names a server, and two empty schemas
- **WHEN** the five sample scripts are migrated into the first, and the model's fresh first script is applied to the second
- **THEN** all five scripts are applied and journalled with their checksums, the two schemas describe the same tables, columns and constraints, and migrating again applies nothing

#### Scenario: Brand summary runs on the migrated schema
- **GIVEN** the migrated schema with two brands and three live products priced 100.00, 200.00 and 300.00, two of them of the first brand, and one soft-deleted product
- **WHEN** `BrandSummary.sqlserver.sql` runs with `minPrice` 0
- **THEN** it returns one row per brand ordered by name, with columns `brand`, `products` and `averagePrice`, counting only live products, and averages 150.00 and 300.00

### Requirement: Legacy orders sample on SQL Server documented
The legacy-orders README SHALL have a section "Run it on SQL Server". It loads `fixtures/sqlserver.sql` into an empty
database and applies the SQL Server storage form to a copy of the sample. It then declares a `sqlserver` data source in
that copy, runs `karu db verify` and starts the runtime. Every command in it MUST work as written against the
development SQL Server container. The sample's own files MUST NOT change.

#### Scenario: README steps work as written
- **GIVEN** the development SQL Server container and an empty database
- **WHEN** the commands of the section run in order from the repository root
- **THEN** `karu db verify` prints `mapped tables match the model`, and the runtime starts on the `sqlserver` data source and lists the three live orders

#### Scenario: Sample files unchanged
- **GIVEN** the branch of this change
- **WHEN** `git diff origin/main -- samples/legacy-orders` runs
- **THEN** only `samples/legacy-orders/README.md` differs

### Requirement: SQL Server documented as supported
The guide's Databases page SHALL have a SQL Server section covering setup and the minimum version 2019, SNAPSHOT
isolation, the application login and its permissions, the read-only login, adding SQL Server to an application that
already has migrations, and the differences from SQLite and PostgreSQL that the plan lists. README.md MUST list SQL
Server as supported. No public text may call SQL Server "being considered"; MySQL stays so.

#### Scenario: No longer considered
- **GIVEN** the branch of this change
- **WHEN** `README.md` and `docs/guide/` are searched for `being considered`
- **THEN** the only match is the README sentence naming MySQL, and it does not name SQL Server

#### Scenario: README lists SQL Server
- **GIVEN** `README.md`
- **WHEN** its project status and its diagram are read
- **THEN** the databases are SQLite, PostgreSQL and SQL Server 2019 or later

#### Scenario: Guide section complete
- **GIVEN** `docs/guide/host/databases.md`
- **WHEN** its SQL Server section is read
- **THEN** it shows the `sqlserver` data source with `connectionEnv` and `readOnlyConnectionEnv`, `ALLOW_SNAPSHOT_ISOLATION ON`, a login that owns its default schema with `CREATE TABLE` (and `CREATE SCHEMA` for `platformSchema`), a reader user in `db_datareader` only, and the differences: trailing spaces, characters above U+FFFF, uuid order, the 2,098-parameter limit, `GO` batches in scripts but not in `.sqlserver.sql` files, and the index-key size limits
