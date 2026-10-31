# sqlite-dialect Specification

## Purpose
Defines how the SQLite dialect provider stores and reads every field type, which column types and DDL it
produces, how it inserts and queries rows, and the boundary that keeps the platform's engines free of any
database-specific code.

## Requirements

### Requirement: Storage form per field type
The SQLite provider SHALL store id, int and reference as INTEGER, bool as INTEGER 0 or 1, string and enum as
TEXT, decimal as REAL bound as a double, date as TEXT `yyyy-MM-dd`, and datetime (including `deletedAt`) as UTC
TEXT `yyyy-MM-dd HH:mm:ss.fff`.

#### Scenario: Decimal compares numerically
- **GIVEN** products priced 9.99, 50.00 and 129.00
- **WHEN** a list query sorts by price ascending
- **THEN** the order is 9.99, 50.00, 129.00

#### Scenario: Datetime written in fixed width
- **GIVEN** a datetime value 2026-10-28T09:05:00+01:00
- **WHEN** it is converted for storage
- **THEN** the stored text is `2026-10-28 08:05:00.000`

### Requirement: Decimals read back exactly
Reading a decimal MUST accept a stored INTEGER or REAL, convert it through its shortest round-trip text, and
round it to the field's scale, so any value of up to 15 significant digits reads back exactly.

#### Scenario: Large price round-trips
- **GIVEN** a decimal field with precision 15 and scale 2 and the value 1234567890123.45
- **WHEN** it is stored and read back
- **THEN** the value read is exactly 1234567890123.45

#### Scenario: Whole number stored as INTEGER
- **GIVEN** a REAL column holding a value SQLite returns as the integer 150
- **WHEN** it is read as a decimal with scale 2
- **THEN** the value read is 150.00

### Requirement: Column types and constraints
The type mapper SHALL map field types to the storage types above. Required fields MUST be `NOT NULL`, `id` MUST
be `INTEGER PRIMARY KEY`, a reference column MUST carry `REFERENCES "<target table>" ("id")` and get an index
`ix_<table>_<column>`, and each unique field MUST get a partial unique index `ux_<table>_<column>` with
`WHERE "deleted_at" IS NULL`.

#### Scenario: Create-table DDL for Product
- **GIVEN** the pilot metamodel
- **WHEN** the DDL generator renders the operations for Product
- **THEN** it produces `CREATE TABLE "catalogue_product"` with `"id" INTEGER PRIMARY KEY`, `"deleted_at" TEXT`, `"sku" TEXT NOT NULL`, `"brand_id" INTEGER NOT NULL REFERENCES "catalogue_brand" ("id")`, `"price" REAL NOT NULL`, a `CREATE UNIQUE INDEX "ux_catalogue_product_sku" ... WHERE "deleted_at" IS NULL` and a `CREATE INDEX "ix_catalogue_product_brand_id"`, matching a stored golden file byte for byte

### Requirement: Identifiers quoted, values parameterised
All identifiers in generated SQL MUST come from the metamodel and be double-quoted. Every value MUST be bound
as a parameter, including paging limits; no value text SHALL appear in SQL.

#### Scenario: Injection attempt in a value
- **GIVEN** a create request whose `name` is `x'); DROP TABLE catalogue_product; --`
- **WHEN** the row is inserted
- **THEN** the product is stored with that exact name and the table still exists

### Requirement: Insert returns the generated id
The write builder SHALL produce a single INSERT statement that returns the generated id, and the insert MUST
run in its own transaction on a connection opened for that unit of work.

#### Scenario: Two inserts
- **WHEN** two products are created one after the other
- **THEN** each receives a distinct id and the second id is greater than the first

### Requirement: Unique violations mapped to fields
When an insert violates a unique index, the provider MUST report which field caused it instead of raising a
database error.

#### Scenario: Duplicate SKU
- **GIVEN** an existing product with SKU `TV-55-OLED`
- **WHEN** another product with SKU `TV-55-OLED` is inserted
- **THEN** the provider reports a unique violation on field `sku`

### Requirement: Connections per unit of work
The connection factory SHALL open a new connection for each unit of work, enable foreign keys on it, and MUST
NOT hold a connection between requests.

#### Scenario: No connection held
- **GIVEN** a runtime that has served a list request
- **WHEN** the request has finished
- **THEN** the database file can be opened for writing by another process without waiting for a lock

### Requirement: Query compilation
The query compiler SHALL compile a resolved query (columns, reference joins, condition, sort, limit, offset) into
a data statement and a count statement. Each reference path MUST become one LEFT JOIN per distinct path prefix.
Both statements MUST filter the root table on `deleted_at IS NULL`. Sort MUST end with `id` as a tie-break, and
the count statement MUST omit ordering and paging.

#### Scenario: Paged list sorted by name
- **WHEN** a list query for Product sorted by name descending, page 2 of size 20, is compiled
- **THEN** the data SQL filters `deleted_at IS NULL`, orders by `"name" DESC` then `"id"` with LIMIT and OFFSET parameters 20 and 20, and the count SQL has the same filter and no ORDER BY, LIMIT or OFFSET

#### Scenario: Reference path join
- **WHEN** a query from Product selecting `brand.name` and `category.parent.name` is compiled
- **THEN** the SQL has three LEFT JOINs (brand, category, and category's parent), each on the referencing column and the target's `id`, and selects the paths under their path names

### Requirement: Golden SQL across dialect compilers
A test SHALL compile each test query with the SQLite and PostgreSQL providers' query compilers and with the SQL
Server compiler of the query library, and compare the SQL with stored golden files, without a database server.

#### Scenario: Compiler output changes
- **GIVEN** a change that alters the compiled SQL for any of the three compilers
- **WHEN** the backend tests run
- **THEN** the golden-SQL test fails and shows the differing SQL

### Requirement: Engines stay database-neutral
Among production projects, only the SQLite provider MAY directly reference the SQLite driver, only the
PostgreSQL provider MAY directly reference the PostgreSQL driver, and only the shared query-compilation part
used by both providers MAY directly reference the query compilation library. Their types MUST NOT be usable at
compile time by projects that reference them. The provider selection part, runtime host and CLI MAY reference
the provider projects to select one at startup.

#### Scenario: Engine references a driver
- **GIVEN** a change that adds a direct reference to the SQLite driver, the PostgreSQL driver or the query library in an engine, metamodel, model, UI, runtime or CLI project
- **WHEN** the backend tests run
- **THEN** a test fails naming the project and the reference

#### Scenario: Provider references the other driver
- **GIVEN** a change that adds a direct reference to the PostgreSQL driver in the SQLite provider
- **WHEN** the backend tests run
- **THEN** a test fails naming the project and the reference
