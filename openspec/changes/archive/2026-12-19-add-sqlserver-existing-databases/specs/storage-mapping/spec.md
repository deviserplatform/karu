## MODIFIED Requirements

### Requirement: Dialect-specific storage keys
`schema` and `generate: { sequence: <name> }` are PostgreSQL and SQL Server features and MUST be KARU720 errors when
`infra/datasources.yaml` declares a SQLite data source. A physical `type` MUST be KARU720 when the file has no
`dialect`, and `dialect` MUST be a dialect that `infra/datasources.yaml` declares.

#### Scenario: Schema with a SQLite data source
- **GIVEN** a mapped entity with `schema: sales` and a declared `default: { dialect: sqlite, file: data/app.db }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU720 at `sales` saying SQLite has no schemas

#### Scenario: Physical type without dialect
- **GIVEN** a storage file without `dialect` and a column `{ column: OrderDate, type: timestamp }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU720 at `timestamp` saying physical types need the file's `dialect`

#### Scenario: Schema on PostgreSQL only
- **GIVEN** a mapped entity with `schema: sales` and only `postgresql` and `sqlserver` data sources declared
- **WHEN** the model is loaded
- **THEN** loading succeeds and the entity's table is `"sales"."Orders"` in compiled PostgreSQL SQL and `[sales].[Orders]` in compiled SQL Server SQL

#### Scenario: Sequence with a SQLite data source
- **GIVEN** a mapped entity with `generate: { sequence: employee_seq }` and a declared SQLite data source
- **WHEN** the model is loaded
- **THEN** loading fails with KARU720 at `employee_seq` saying sequences need PostgreSQL or SQL Server and a SQLite data source is declared

### Requirement: Integer keys of mapped entities
A mapped entity SHALL have a single key in the column `id.column`. Its `generate` is `identity` (default),
`sequence: <name>`, `default` (the column's database default) or `none`. On a writable entity, `none` MUST go with an
assigned application id and an assigned id with `none` or no `generate`; any other pairing is KARU721. A read-only
entity's `generate` is not used.

#### Scenario: Identity key
- **GIVEN** `Sales.Order` mapped with `id: { column: OrderID, generate: identity }`
- **WHEN** a client creates an order
- **THEN** the insert does not name `OrderID`, the response is 201, and its `id` is the value the database generated

#### Scenario: Sequence key
- **GIVEN** a model without SQLite data sources and `id: { column: employee_id, generate: { sequence: employee_seq } }`
- **WHEN** a client creates an employee on PostgreSQL or on SQL Server
- **THEN** the insert takes the id from that sequence (`nextval` on PostgreSQL, `NEXT VALUE FOR` on SQL Server) and returns it

#### Scenario: Assigned id refused
- **GIVEN** a writable mapped entity with `id: { column: Code, generate: none }` and no `id:` in the application model
- **WHEN** the model is loaded
- **THEN** loading fails with KARU721 at `none` saying the application id is generated; declare `assigned: true` on the entity's `id`

#### Scenario: Assigned integer key
- **GIVEN** `Sales.Region` with `id: { type: int, assigned: true }` mapped with `id: { column: region_id, type: integer }`
- **WHEN** a client creates region 4
- **THEN** the insert names `region_id` with 4 and the response is 201 with `id` 4

#### Scenario: Assigned id with a generated column
- **GIVEN** `id: { type: int, assigned: true }` and a storage entry `id: { column: region_id, generate: identity }` on a writable entity
- **WHEN** the model is loaded
- **THEN** loading fails with KARU721 at `identity` saying an assigned id takes `generate: none` or no `generate`

### Requirement: Integer key widths
Mapped ids and references SHALL be 64-bit integers in the engine whatever the column width. Values read from
`tinyint`, `smallint` and `integer` (`int`) columns MUST be widened. When `id` or a reference declares a physical `type`
of `tinyint` (0 to 255), `smallint` or `integer`/`int`, a written value outside that range MUST be refused with 422
code `outOfRange` on the field, before SQL runs.

#### Scenario: Smallint key read on PostgreSQL
- **GIVEN** `Sales.Category` mapped to a `smallint` identity column holding category 3
- **WHEN** a client reads category 3 on PostgreSQL and on SQLite
- **THEN** both return `id` 3 as a JSON number

#### Scenario: Reference out of range
- **GIVEN** `Sales.Product` whose `category` column is declared `{ column: category_id, type: smallint }`
- **WHEN** a client posts a product with `category` 70000
- **THEN** the response is 422 with code `outOfRange` on `category` and nothing is written

#### Scenario: Tinyint reference out of range
- **GIVEN** a reference declared `{ column: region_id, type: tinyint }` in a storage file with `dialect: sqlserver`
- **WHEN** a client posts a record with that reference set to 256, and another with -1
- **THEN** both responses are 422 with code `outOfRange` on the reference and nothing is written

### Requirement: Mapped entities behave the same on every provider
List, sort, filter, get, create, update and every delete strategy on mapped entities SHALL give the same results on SQLite,
PostgreSQL and SQL Server for the same fixture data. Server runs use `KARU_TEST_POSTGRES` and `KARU_TEST_SQLSERVER`
and are reported skipped when the variable is unset.

#### Scenario: Legacy orders on both providers
- **GIVEN** the legacy-orders fixture loaded into SQLite, into a PostgreSQL test schema and into a SQL Server test schema
- **WHEN** the shared mapped behaviour tests run, on SQL Server with the SQL Server form of the sample's storage file
- **THEN** every list, sort, filter, get, create, update and delete returns the same records and statuses on all three

### Requirement: Fixed-length text read without padding
On PostgreSQL and SQL Server, a string field of a mapped entity whose physical `type` is `char(n)`, `character(n)` or
`nchar(n)` SHALL be read with trailing spaces removed, in every read path. Values are written unchanged; the database
pads them. There is no
setting. Managed entities, other physical types and SQLite MUST read values exactly as stored.

#### Scenario: Padded code read on PostgreSQL
- **GIVEN** `Sales.Customer.customerCode` mapped to `{ column: CustomerCode, type: char(8) }` and customer 1 storing `ALFKI` in a `char(8)` column
- **WHEN** a client reads customer 1 on PostgreSQL
- **THEN** `customerCode` is `"ALFKI"`, not `"ALFKI   "`

#### Scenario: Same value on both providers
- **GIVEN** the legacy-orders fixture loaded into SQLite, into PostgreSQL and into SQL Server
- **WHEN** a client creates a customer with `customerCode` `BLAUS`, reads it back, and lists customers filtered on `customerCode` equal to `BLAUS`
- **THEN** every provider returns `"BLAUS"` and the list holds that customer

#### Scenario: Varying text keeps its spaces
- **GIVEN** a mapped string field on a `varchar(30)` column storing `Berlin  ` with two trailing spaces
- **WHEN** the record is read on PostgreSQL
- **THEN** the value is `"Berlin  "`

#### Scenario: Managed entity unchanged
- **GIVEN** a managed entity of the pilot model on PostgreSQL
- **WHEN** a record whose string value ends in spaces is read
- **THEN** the value keeps its trailing spaces

### Requirement: Uuid and string keys of mapped entities
A mapped entity with `id: uuid` (generated) SHALL use `generate: default`, filled by the column's database default and
read back on insert; `identity` and `sequence` with a uuid id are KARU721. An assigned uuid or string id is written by
Karu. Uuid keys MUST be stored as `uuid` on PostgreSQL, `uniqueidentifier` on SQL Server and canonical lowercase text on
SQLite.

#### Scenario: Uuid key with a database default
- **GIVEN** `Sales.Shipper` with `id: uuid` mapped with `id: { column: shipper_id, generate: default }`
- **WHEN** a client creates a shipper on PostgreSQL, on SQL Server and on SQLite
- **THEN** the insert does not name `shipper_id`, and the response's `id` is the uuid the database generated, in lowercase

#### Scenario: Uuid key with identity
- **GIVEN** `id: uuid` and `id: { column: shipper_id, generate: identity }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU721 at `identity` saying a uuid key is generated by a database default

#### Scenario: String key with a slash and a comma
- **GIVEN** `Sales.Territory` with `id: { type: string, assigned: true, max: 20 }` mapped on `"TerritoryCode"`
- **WHEN** a client creates territory `EU/WEST,2`, reads it, updates it and deletes it
- **THEN** each request addresses the key `EU/WEST,2` on PostgreSQL, on SQL Server and on SQLite and the results are the same

### Requirement: Same key behaviour on every provider
Lists of uuid- and string-keyed entities SHALL be ordered by key in byte order of the canonical text on every provider,
and equality on keys MUST be exact (no case folding, no trimming beyond `char(n)` padding). On SQL Server both follow
the key column's collation (ADR-0048): they match the other providers with a binary collation, except that trailing
spaces never count, and a `uniqueidentifier` key sorts in SQL Server's byte order.

#### Scenario: Sort by string key
- **GIVEN** territories `b`, `B`, `a/1` and `Ä`
- **WHEN** they are listed on PostgreSQL, on SQLite and on SQL Server with a `Latin1_General_100_BIN2` key column, with the default sort
- **THEN** all three return `B`, `a/1`, `b`, `Ä`

#### Scenario: Key lookup on a case-insensitive SQL Server column
- **GIVEN** a string-keyed mapped entity on SQL Server whose key column has a case-insensitive collation and holds `NA-EAST`
- **WHEN** a client reads the key `na-east`
- **THEN** the response is 200 with `id` `NA-EAST`, as stored
