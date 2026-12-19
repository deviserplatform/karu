# storage-mapping Specification

## Purpose
Lets a Karu model use tables and views of an existing database: a per-feature infrastructure file maps entities to
existing names, keys and delete strategies, and Karu reads and writes those rows without ever changing their DDL.

## Requirements

### Requirement: Storage files per feature
The loader SHALL read every `infra/storage/<name>.yaml` file and check it against the storage schema with positions.
`<name>` MUST be a feature listed in `app.yaml` (KARU714 otherwise). A file in `infra/storage/` that is not a `.yaml`
file MUST be a KARU604 warning. A model without `infra/storage/` loads as before.

#### Scenario: Storage file of a feature
- **GIVEN** `app.yaml` listing `sales` and a valid `infra/storage/sales.yaml`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: Storage file of an unknown feature
- **GIVEN** `app.yaml` listing `sales` and a file `infra/storage/billing.yaml`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU714 at `infra/storage/billing.yaml` saying `billing` is not a feature listed in app.yaml

#### Scenario: Unknown storage key
- **GIVEN** `infra/storage/sales.yaml` with an entity entry holding `tableName: Orders`
- **WHEN** the model is loaded
- **THEN** loading fails with an unknown-key error at `tableName` listing the allowed keys

#### Scenario: No storage folder
- **GIVEN** the pilot model, which has no `infra/storage/` folder
- **WHEN** the model is loaded and its metamodel, UI metadata and snapshot are computed
- **THEN** each is identical to the output before this change

### Requirement: Managed and mapped entities
Each entity SHALL be `managed` or `mapped`. An entity without a storage entry, or with `mode: managed`, is managed and
keeps today's derived names, platform `id` and `deletedAt`. A managed entry MUST hold no other key (KARU722). An entry
with `mode: mapped` makes the entity mapped: Karu reads and writes its rows but never generates DDL for its table.

#### Scenario: Managed entry with an override
- **GIVEN** a storage entry `Product: { mode: managed, table: Products }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU722 at `table` saying a managed entity keeps its derived names

#### Scenario: Mapped entity in the metamodel
- **GIVEN** `Sales.Order` mapped to table `Orders` with id column `OrderID`
- **WHEN** the metamodel is built
- **THEN** `Sales.Order` is mapped, its table is `Orders`, its `id` field has column `OrderID`, and it has no `deletedAt` field

### Requirement: Storage entries bind by name
Each entity key of a storage file MUST be an entity declared in that feature, written unqualified, and each `columns`
key MUST be a field of that entity that has a column. A computed field that is not stored has no column and MUST NOT
be listed. Each violation MUST be KARU715 at the key.

#### Scenario: Entity of another feature
- **GIVEN** `infra/storage/sales.yaml` with an entry `Invoice` and no entity `Invoice` in `features/sales/sales.app.yaml`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU715 at `Invoice` saying the sales feature declares no entity Invoice

#### Scenario: Unknown field
- **GIVEN** a mapped `Order` whose `columns` hold `shipDate: ShippedDate` and an Order without a field `shipDate`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU715 at `shipDate` saying Order has no field shipDate

#### Scenario: Computed field that is not stored
- **GIVEN** a mapped `OrderItem` with a computed field `total` that is not stored, and `columns` holding `total: Total`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU715 at `total` saying the field is computed and has no column

### Requirement: Mapped entities are complete
A mapped entity MUST list `table`, every stored field (plain, reference, stored computed and snapshot fields), every
part of a value-object field, and `owner` when it is a child entity. An entity with `id:` MUST list `id` (its single
key); an entity with `key:` MUST NOT list `id`, and each of its key fields is listed in `columns:` like any other
stored field. Nothing falls back to a derived name. Each omission MUST be KARU716 at the entity key naming the
entity, the missing item and the file.

#### Scenario: Field not listed
- **GIVEN** a mapped `Customer` with fields `companyName` and `city`, and `columns` holding only `companyName`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU716 at `Customer` in `infra/storage/sales.yaml` saying field `city` has no column

#### Scenario: Value-object part not listed
- **GIVEN** a mapped `Customer` with a value field `billing` of a value object with parts `line1` and `city`, and `columns` holding `billing: { line1: Address }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU716 saying part `billing.city` has no column

#### Scenario: Missing table and id
- **GIVEN** a storage entry `Order: { mode: mapped, columns: { ... } }` without `table` and `id`
- **WHEN** the model is loaded
- **THEN** loading fails with two KARU716 errors at `Order`, one naming `table` and one naming `id`

#### Scenario: Child without owner
- **GIVEN** a mapped aggregate root `Order` with a mapped child entity `OrderNote` whose entry has no `owner`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU716 at `OrderNote` saying the owner column is missing

#### Scenario: Composite-keyed entity has no id entry
- **GIVEN** a mapped `OrderLine` with `key: [order, product]` in the application model, and a storage entry with
  `id: { column: OrderID }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU716 at `id` saying a composite-keyed entity has no `id:` entry; its key columns go
  in `columns:`

#### Scenario: Composite-keyed entity's key columns listed as ordinary columns
- **GIVEN** a mapped `OrderLine` with `key: [order, product]`, and a storage entry with no `id:` and `columns: { order: OrderID, product: ProductID, quantity: Quantity }`
- **WHEN** the model is loaded
- **THEN** loading succeeds, and `OrderLine`'s table has no declared `id` column; `order` maps to `OrderID` and `product` to `ProductID`

### Requirement: Mapped names
Mapped schema, table and column names MUST match `^[A-Za-z_][A-Za-z0-9_$]*$`, have at most 63 bytes, and MUST NOT start
with `karu_` in any letter case (KARU717 at the name). Mapped names keep their letter case in every statement.

#### Scenario: Reserved prefix in another case
- **GIVEN** a mapped entity with `table: KARU_Orders`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU717 at `KARU_Orders` saying the `karu_` prefix is reserved for the platform

#### Scenario: Name with a dot
- **GIVEN** a mapped entity with `table: sales.Orders`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU717 at `sales.Orders` saying the schema goes in `schema`

#### Scenario: Mixed case kept
- **GIVEN** `Sales.Order` mapped to table `Orders` with column `OrderDate`
- **WHEN** a client lists orders sorted by `orderDate` on PostgreSQL
- **THEN** the compiled SQL names `"Orders"` and `"OrderDate"` with that letter case and the list succeeds

### Requirement: Each column and table once
Within a mapped entity a column MUST appear at most once across `id`, `columns`, `owner`, `softDelete` and `ignore`
(KARU718). Two entities MUST NOT map to the same schema and table, and a mapped table MUST NOT equal a managed
entity's derived table name (KARU719).

#### Scenario: Two fields on one column
- **GIVEN** a mapped `Order` with `columns: { customer: CustomerID, customerCode: CustomerID }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU718 at the second `CustomerID` saying the column is already mapped to `customer`

#### Scenario: Ignored column also mapped
- **GIVEN** a mapped `Customer` with `columns: { companyName: CompanyName }` and `ignore: [CompanyName]`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU718 at the ignored `CompanyName`

#### Scenario: Two entities on one table
- **GIVEN** mapped entities `Order` and `OpenOrder` both with `table: Orders` and no `schema`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU719 at the second `Orders` naming `Order`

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

### Requirement: Mapped entity reads and writes
Every list, count, get, lookup, query, join, sort, filter, create, update, delete, reference check and aggregate write on
a mapped entity SHALL use its schema, table, id column and field columns, and MUST NOT name `id` or `deleted_at`
unless they are mapped. The HTTP API, record JSON and UI metadata of a mapped entity look like those of a managed one.

#### Scenario: Join to a mapped target
- **GIVEN** `Sales.Order` whose `customer` column is `CustomerID`, referencing `Sales.Customer` mapped with id column `CustomerID` on table `Customers`
- **WHEN** a client lists orders with column `customer.companyName`
- **THEN** the query joins `Customers` on `Orders.CustomerID = Customers.CustomerID` and each item shows the company name

#### Scenario: Update a mapped record
- **GIVEN** customer 4 in table `Customers`
- **WHEN** a client sends `PUT /api/data/sales/Customer/4` with a new `companyName`
- **THEN** the statement updates column `CompanyName` where `CustomerID` is 4, and a following GET returns the new name

### Requirement: Soft-delete strategies
A mapped entity's `softDelete` SHALL be none (default), `{ column, kind: timestamp }` or `{ column, kind: flag }`. A row
is live when the timestamp column is null, or when the flag column is not true (null counts as live). With none,
every row is live. The live condition MUST replace `deletedAt IS NULL` everywhere it applies to managed entities.

#### Scenario: Flag hides a row
- **GIVEN** `Sales.Product` with `softDelete: { column: is_deleted, kind: flag }` and three products, one with `is_deleted` true and one with `is_deleted` null
- **WHEN** a client lists products
- **THEN** two products are returned and `total` is 2

#### Scenario: Timestamp hides a row
- **GIVEN** `Sales.Order` with `softDelete: { column: CancelledAt, kind: timestamp }` and an order whose `CancelledAt` is set
- **WHEN** a client reads that order
- **THEN** the response is 404

#### Scenario: No soft delete
- **GIVEN** `Sales.Customer` without `softDelete`
- **WHEN** a client lists customers
- **THEN** every row of `Customers` is returned

### Requirement: Delete follows the strategy
Deleting a live record of a mapped entity SHALL set the timestamp column to the current UTC time (`timestamp`), set the
flag column to true (`flag`), or remove the row (`delete: hard`). With soft delete none and `delete` absent or
`disabled`, the delete MUST be refused. `delete: hard` together with `softDelete` MUST be KARU724.

#### Scenario: Flag delete
- **GIVEN** product 7 with `is_deleted` false
- **WHEN** a permitted caller deletes product 7
- **THEN** the row still exists with `is_deleted` true and every other column unchanged, and listing products does not return it

#### Scenario: Hard delete
- **GIVEN** `Sales.OrderItem` with `delete: hard` and order item 12
- **WHEN** a permitted caller deletes order item 12
- **THEN** the response is 204 and the row no longer exists in `order_items`

#### Scenario: Hard delete with soft delete
- **GIVEN** a mapped entity with `softDelete: { column: is_deleted, kind: flag }` and `delete: hard`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU724 at `hard` saying hard delete needs soft delete none

### Requirement: Hard delete of a row the database still references
When a hard delete fails because a database foreign key still references the row, the delete MUST be refused with 409
`referenced`, nothing MUST be removed, and the message MUST say that other rows in the database reference the record.

#### Scenario: Row referenced outside the model
- **GIVEN** a hard-delete entity whose row 5 is referenced by a table that no entity maps
- **WHEN** a permitted caller deletes row 5
- **THEN** the response is 409 with code `referenced` and the row still exists

### Requirement: Delete strategies in aggregates
An aggregate's root and children MUST all be managed or all mapped, and mapped members MUST share one delete behaviour:
all soft (any kind or column), all hard, or all disabled. `readOnly` MUST be set on a root only; its children follow
it. Each violation MUST be KARU724. Deleting a root applies each child's own strategy in the same transaction.

#### Scenario: Hard root with soft child
- **GIVEN** a mapped root `Order` with `delete: hard` and a mapped child `OrderNote` with a flag soft delete
- **WHEN** the model is loaded
- **THEN** loading fails with KARU724 at `OrderNote` saying the members of the Order aggregate must share one delete behaviour

#### Scenario: Hard delete of a root with children
- **GIVEN** a mapped root `Order` and child `OrderNote`, both `delete: hard`, and order 3 with two notes
- **WHEN** a permitted caller deletes order 3
- **THEN** the two note rows and the order row are removed in one transaction

### Requirement: Uniqueness among live rows of mapped entities
A unique field of a mapped entity SHALL be checked by the platform before an insert or update: a live row with the same
value, other than the record itself, MUST refuse the write with 422 `unique` on the field. Karu creates no index for a
mapped table.

#### Scenario: Duplicate category name
- **GIVEN** `Sales.Category` with a unique `name` and a live category `Beverages`
- **WHEN** a client posts a category named `Beverages`
- **THEN** the response is 422 with code `unique` on `name`

#### Scenario: Deleted product name reused
- **GIVEN** `Sales.Product` with a unique `name`, a flag soft delete and a product `Chai` whose `is_deleted` is true
- **WHEN** a client posts a product named `Chai`
- **THEN** the response is 201

### Requirement: Read-only entities
An entity with `readOnly: true` SHALL have no create, update or delete. A command on it, a handler `creates` entry
naming it, a `create`, `update` or `delete` permission entry for it, or a UI form page on it MUST be KARU723. A
`kind: delete` command or `delete` permission on an entity whose delete is disabled MUST also be KARU723.

#### Scenario: Command on a read-only entity
- **GIVEN** `Sales.Employee` with `readOnly: true` and a command `PromoteEmployee` on `Employee`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU723 at `PromoteEmployee` saying Employee is read-only in `infra/storage/sales.yaml`

#### Scenario: Write permission on a read-only entity
- **GIVEN** `Sales.Employee` with `readOnly: true` and permissions `Employee: { read: [Sales], update: [Manager] }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU723 at `update`

#### Scenario: Delete permission with delete disabled
- **GIVEN** `Sales.Customer` with no soft delete and no `delete`, and permissions `Customer: { delete: [Admin] }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU723 at `delete` saying deletes of Customer are disabled

### Requirement: Views as read-only entities
A mapped entity MAY name a database view as its table. It SHALL read like any mapped entity. The mapped schema check
warns when a writable entity is mapped to a view.

#### Scenario: Product sales view
- **GIVEN** `Sales.ProductSales` mapped to view `product_sales` with `readOnly: true`
- **WHEN** a client lists product sales sorted by `unitsSold` descending
- **THEN** the rows of the view are returned in that order

### Requirement: Storage files are formatted
`karu fmt` SHALL format `infra/storage/*.yaml` files in the model style, keep their comments, and report them in
`--check` like the other model files.

#### Scenario: Unformatted storage file
- **GIVEN** `infra/storage/sales.yaml` with a `columns` map written over several flow lines
- **WHEN** `karu fmt --check` runs on the model
- **THEN** it exits 1 naming `infra/storage/sales.yaml`, and `karu fmt` rewrites it so that a second check passes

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

### Requirement: Composite key columns of a mapped entity
`MappedSchemaCheck` SHALL compare a composite-keyed entity's key columns, in key order, with the live table's primary
key or a unique index covering exactly those columns in that order. A mismatch in membership or order MUST be an
error naming the entity, the expected order and the table's actual primary key or unique index.

#### Scenario: Composite key matches the primary key
- **GIVEN** `OrderLine` with `key: [order, product]` mapped to `OrderID, ProductID` and a table whose primary key is
  `(OrderID, ProductID)` in that order
- **WHEN** the mapped schema check runs
- **THEN** it reports no error for `OrderLine`

#### Scenario: Primary key in the wrong order
- **GIVEN** the same mapping, but the table's primary key is `(ProductID, OrderID)`
- **WHEN** the mapped schema check runs
- **THEN** it reports an error naming `OrderLine`, saying the key order does not match the table's primary key
