# schema-introspection Specification

## Purpose
Reads the schema of a live SQLite or PostgreSQL database into dialect-neutral records, so the platform can check mapped
entities against it today and generate models from it later.

## Requirements

### Requirement: Schema reader per provider
Each dialect provider SHALL offer a schema reader that, on an open connection, returns the tables and views of the
requested schemas (the connection's current schema when none is named), optionally narrowed to named tables. It MUST
use fixed catalog statements with every name bound as a parameter, never concatenated into SQL.

#### Scenario: Tables and views of the fixture
- **GIVEN** the legacy-orders fixture loaded into SQLite
- **WHEN** the schema is read
- **THEN** it holds tables `categories`, `Customers`, `employees`, `products`, `Orders` and `order_items`, and view `product_sales`, each marked table or view

#### Scenario: Name with a quote
- **GIVEN** a request to read a table named `x'); DROP TABLE products; --`
- **WHEN** the schema is read on every provider
- **THEN** no table is returned, no error is raised, and `products` still exists

#### Scenario: Tables and views on SQL Server
- **GIVEN** the legacy-orders fixture loaded into a SQL Server test schema
- **WHEN** the schema is read without naming a schema
- **THEN** it holds the same tables and view as on SQLite, each in the connection's default schema and marked table or view

### Requirement: Columns as read from the database
Each column SHALL carry its name with its letter case, its native type as the database reports it, a type family,
length, precision and scale when they apply, nullability, the default expression, whether it is an identity (a
PostgreSQL identity or serial column, a SQL Server `IDENTITY` column, or a SQLite `INTEGER PRIMARY KEY`), whether the
database generates it (a SQL Server `rowversion` or computed column), and its collation when it has one.

#### Scenario: PostgreSQL identity and numeric
- **GIVEN** the legacy-orders fixture loaded into PostgreSQL
- **WHEN** the schema is read
- **THEN** `Orders.OrderID` is family integer, native type `integer`, identity, not nullable; and `products.unit_price` is family decimal with precision 10 and scale 2

#### Scenario: SQLite rowid key
- **GIVEN** the legacy-orders fixture loaded into SQLite
- **WHEN** the schema is read
- **THEN** `Orders.OrderID` is family integer and identity, and `Customers.RowVersion` is not nullable with default `1`

#### Scenario: SQL Server identity, rowversion and computed columns
- **GIVEN** a SQL Server table with `id int IDENTITY(1,1) PRIMARY KEY`, `Version rowversion`, `Total AS (qty * price)` and `name nvarchar(40) COLLATE Latin1_General_100_BIN2`
- **WHEN** the schema is read
- **THEN** `id` is identity and not generated, `Version` and `Total` are generated, `name` has length 40 and collation `Latin1_General_100_BIN2`, and SQLite and PostgreSQL columns are never generated

### Requirement: Keys, foreign keys and indexes
The schema SHALL hold each table's primary key columns in key order, each foreign key with its ordered columns and its
target table and columns, each index with its ordered columns, uniqueness and partial predicate, each check
constraint's expression, and whether the table has triggers.

#### Scenario: Foreign key of orders
- **GIVEN** the legacy-orders fixture loaded on either provider
- **WHEN** the schema is read
- **THEN** `Orders` has a foreign key from `CustomerID` to `Customers.CustomerID`

#### Scenario: Unique index on category names
- **GIVEN** the legacy-orders fixture loaded on either provider
- **WHEN** the schema is read
- **THEN** `categories` has a unique index or constraint covering `name`

### Requirement: Type families are neutral
Every native type SHALL map to one family: integer, decimal, real, text, boolean, date, datetime, uuid, binary, json or
other. PostgreSQL and SQL Server types map by name (on SQL Server `money` is decimal, `bit` boolean, `uniqueidentifier`
uuid, `datetime2` and the other date-time types datetime, `rowversion` binary); SQLite declared types map by the
SQLite affinity rules, with `BOOLEAN`, `DATE`,
`DATETIME` and `TIMESTAMP` declared types mapped to their own families.

#### Scenario: Same families on both providers
- **GIVEN** the legacy-orders fixture loaded into SQLite, into PostgreSQL and into SQL Server
- **WHEN** the three schemas are read
- **THEN** every column of `Orders` has the same family on all three, and `OrderDate` is family datetime

### Requirement: Schema reading writes nothing
Reading the schema MUST NOT create, alter or write anything in the database, and MUST work on a read-only connection.

#### Scenario: Read-only session
- **GIVEN** a SQLite database opened read-only
- **WHEN** the schema is read
- **THEN** the full schema is returned and the database file is unchanged
