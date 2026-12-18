# sql-queries Specification

## Purpose
Lets a developer write a read-only query in plain SQL, one file per database dialect, with declared parameters,
result columns and the entities it reads, checked at load and at startup and run in a read-only database session.

## Requirements

### Requirement: SQL query declaration
A query MAY declare `sql: <File>` (PascalCase) with `columns` (camelCase name to `string`, `int`, `decimal`, `bool`,
`date`, `datetime`, or `{ type: decimal, scale }`), `reads` (a non-empty list of entities, `<Feature>.<Entity>` across
features), and optionally `params`, `unfiltered: true` and `maxRows` (1 to 10000, default 1000). A sql query MUST NOT
declare `from`, `select`, `where` or `orderBy`, and those keys' absence without `sql` MUST be an error (KARU326).

#### Scenario: Sample report loads
- **GIVEN** `BrandSummary: { sql: BrandSummary, params: { minPrice: { type: decimal, required: true } }, columns: { brand: string, products: int, averagePrice: { type: decimal, scale: 2 } }, reads: [Product, Brand], unfiltered: true }` and `permissions: { BrandSummary: [Manager] }`
- **WHEN** the model is loaded with both dialect files present
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: YAML keyword on a sql query
- **GIVEN** a query with `sql: BrandSummary` and `orderBy: [brand]`
- **WHEN** the model is loaded
- **THEN** KARU326 at `orderBy` says a sql query orders its rows in the SQL and takes no from, select, where or orderBy

#### Scenario: sql keyword on a YAML query
- **GIVEN** a query with `from: Product`, `select: [name]` and `maxRows: 50`
- **WHEN** the model is loaded
- **THEN** KARU326 at `maxRows` says columns, reads, unfiltered and maxRows apply to sql queries only

#### Scenario: Row cap out of range
- **GIVEN** a sql query with `maxRows: 50000`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `50000` saying the value is at most 10000

### Requirement: One file per declared dialect
For every dialect that `infra/datasources.yaml` declares, the feature folder MUST hold `<File>.<dialect>.sql`; a
missing file MUST be KARU327 at the `sql` value naming the file and the data source. A `.sql` file in a feature folder
that no sql query names MUST be a warning (KARU604).

#### Scenario: PostgreSQL file missing
- **GIVEN** data sources `default` (sqlite) and `postgres` (postgresql) and only `BrandSummary.sqlite.sql`
- **WHEN** the model is loaded
- **THEN** KARU327 at `BrandSummary` says `features/catalogue/BrandSummary.postgresql.sql` is missing for data source `postgres`

#### Scenario: Only the declared dialects
- **GIVEN** a model whose only data source is sqlite, and only `BrandSummary.sqlite.sql`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Orphan file
- **GIVEN** a file `features/catalogue/OldReport.sqlite.sql` and no sql query naming `OldReport`
- **WHEN** the model is loaded
- **THEN** loading succeeds with a KARU604 warning at that file saying no sql query names it

### Requirement: One read statement per file
Each file MUST hold exactly one statement, ignoring comments, string literals, quoted identifiers and a trailing `;`,
and it MUST start with `select` or `with` (any case). A violation MUST be KARU327 at that file's line: the line of the
second statement, or of the first word.

#### Scenario: Second statement
- **GIVEN** `BrandSummary.sqlite.sql` whose line 6 starts `DELETE FROM catalogue_product` after a `;` ending line 5
- **WHEN** the model is loaded
- **THEN** KARU327 at `features/catalogue/BrandSummary.sqlite.sql:6` says the file holds more than one statement

#### Scenario: Write statement
- **GIVEN** a file whose statement is `UPDATE catalogue_product SET price = 0`
- **WHEN** the model is loaded
- **THEN** KARU327 at line 1 of that file says a sql query starts with select or with

#### Scenario: Semicolon inside text
- **GIVEN** a single SELECT whose string literal holds `'a;b'` and a `-- note; here` comment
- **WHEN** the model is loaded
- **THEN** the file counts as one statement

### Requirement: Parameters in SQL files
Every `@name` in a file (outside comments, strings and quoted identifiers) MUST be a declared parameter, and every
declared parameter MUST appear in each file; a violation MUST be KARU327 at the file and line, or at the parameter
for an unused one. Parameter values MUST be bound as parameters, never written into the SQL text.

#### Scenario: Undeclared parameter
- **GIVEN** `BrandSummary.postgresql.sql` using `@minPrize` on line 4 and `params: { minPrice: ... }`
- **WHEN** the model is loaded
- **THEN** KARU327 at line 4 of that file says `minPrize` is not a parameter of `BrandSummary` and asks "did you mean 'minPrice'?"

#### Scenario: Unused parameter
- **GIVEN** `params: { brand: { type: string } }` and a SQLite file that never uses `@brand`
- **WHEN** the model is loaded
- **THEN** KARU327 at `brand` says `BrandSummary.sqlite.sql` does not use the parameter

#### Scenario: Value bound, not inlined
- **GIVEN** the sample report
- **WHEN** a Manager requests it with `p.minPrice=0%27%20OR%20%271%27%3D%271`
- **THEN** the response is 422 `paramInvalid`, and with `p.minPrice=100` the database receives the statement text unchanged and the value as a parameter

### Requirement: Tables named in reads
Each table of an application entity that a file names MUST belong to an entity in `reads`, and a file MUST NOT name a
platform table (`karu_` prefix); either is KARU327 at the file and line. An entity in `reads` that is not an entity
MUST be KARU905, and one that no file names MUST be a warning.

#### Scenario: Table not declared
- **GIVEN** `reads: [Product]` and a file joining `catalogue_brand` on line 3
- **WHEN** the model is loaded
- **THEN** KARU327 at line 3 says the file reads `catalogue_brand` (entity `Catalogue.Brand`), which `reads` does not list

#### Scenario: Platform table
- **GIVEN** a file selecting from `karu_user`
- **WHEN** the model is loaded
- **THEN** KARU327 at that line says a sql query does not read platform tables

### Requirement: Explicit permission
When the model declares roles, a sql query MUST have a permissions entry with a role list of declared roles;
without one, loading MUST fail (KARU823). `System` MUST NOT be listed. A model without roles MUST NOT declare sql
queries (KARU823). With access checks on, only callers holding a listed role MAY run the query.

#### Scenario: Missing entry
- **GIVEN** roles are declared and `BrandSummary` has no permissions entry
- **WHEN** the model is loaded
- **THEN** KARU823 at `BrandSummary` says a sql query needs an explicit entry such as `BrandSummary: [Manager]`

#### Scenario: Model without roles
- **GIVEN** a model that declares no roles and one sql query
- **WHEN** the model is loaded
- **THEN** KARU823 at the query says sql queries need declared roles and a permission entry

#### Scenario: Sales refused
- **GIVEN** the sample with `BrandSummary: [Manager]`
- **WHEN** sales.dev requests `GET /api/query/catalogue/BrandSummary?p.minPrice=0`
- **THEN** the response is 403 with code `forbidden`, and manager.dev gets 200

### Requirement: Unfiltered declared
A sql query that reads an entity with a `rowFilter` or an `ownership` MUST declare `unfiltered: true`; without it
loading MUST fail at the `reads` item (KARU822). `unfiltered: true` on a query that reads no such entity MUST be KARU822
too. Developer SQL is never row-filtered or ownership-filtered.

#### Scenario: Filtered entity without unfiltered
- **GIVEN** `reads: [Product, Brand]`, Product's `rowFilter: ProductsForRole` and no `unfiltered`
- **WHEN** the model is loaded
- **THEN** KARU822 at `Product` says the SQL is not filtered by `ProductsForRole` and the query must say `unfiltered: true`

#### Scenario: Owned entity without unfiltered
- **GIVEN** `reads: [Customer]`, Customer's `ownership: { field: owner }` and no `unfiltered`
- **WHEN** the model is loaded
- **THEN** KARU822 at `Customer` says the SQL is not filtered by the ownership of `Customers.Customer` and the query must say `unfiltered: true`

#### Scenario: Unneeded unfiltered
- **GIVEN** `reads: [Brand]`, Brand has no row filter and no ownership, and `unfiltered: true`
- **WHEN** the model is loaded
- **THEN** KARU822 at `unfiltered` says no entity in reads has a row filter or an ownership

#### Scenario: Rows the filter would hide
- **GIVEN** a code-built model whose row filter hides Draft products from every role, one Draft product, and a sql query with `reads: [Product]`, `unfiltered: true` and permission `[Analyst]`
- **WHEN** the query is run for a caller with role Analyst
- **THEN** the Draft product is in the result, while the entity list read for the same caller omits it

### Requirement: Soft delete written by the developer
The platform MUST NOT rewrite a sql query: soft-deleted rows are excluded only by the `deleted_at IS NULL`
conditions the developer writes, as the runtime README and ADR-0022 document.

#### Scenario: Sample excludes deleted rows
- **GIVEN** the sample report, whose files filter `p.deleted_at IS NULL` and `b.deleted_at IS NULL`, and a deleted product
- **WHEN** a Manager runs it
- **THEN** the deleted product is not counted, on SQLite and PostgreSQL

### Requirement: Read-only session
A sql query SHALL run in a read-only database session on every provider: the database MUST refuse any write the
statement tries, and nothing it does MUST persist. A refusal or any other database error MUST answer 500 with code
`sqlQueryFailed` and the message `Query <Feature>.<Query> failed.`; the database error is logged, never returned.

#### Scenario: Data-modifying CTE refused on PostgreSQL
- **GIVEN** a code-built sql query whose PostgreSQL file is `WITH d AS (DELETE FROM catalogue_brand RETURNING name) SELECT name AS brand FROM d`
- **WHEN** it is run
- **THEN** the run fails with `sqlQueryFailed`, and every brand is still there

#### Scenario: Write refused on SQLite
- **GIVEN** a code-built sql query run through the SQLite session with a statement that inserts a row
- **WHEN** it is run
- **THEN** the database refuses it, the result is `sqlQueryFailed`, and the table is unchanged

#### Scenario: Delete through a CTE refused on SQL Server
- **GIVEN** a code-built sql query whose SQL Server file is `WITH d AS (SELECT TOP (1) * FROM catalogue_brand) DELETE FROM d`, run as a login in `db_datareader` only
- **WHEN** it is run
- **THEN** the run fails with `sqlQueryFailed`, and every brand is still there

### Requirement: Value-free failure diagnostics
Failure logs MUST retain the query and, when known, result column, but MUST NOT expose parameter values. With any
`p.` key supplied, database failures SHALL use value-free text and a SQLSTATE or numeric provider error code, not the
original message. Without supplied parameters the database message MAY be retained. Conversion failures MUST use
value-free text. Exception objects MUST NOT be passed to the logger (safe-log policy decided during apply).

#### Scenario: Database echoes a normalized parameter
- **GIVEN** a PostgreSQL sql query whose decimal parameter is cast to text and then to integer
- **WHEN** a Manager supplies `0987.651` and the database raises an invalid-integer error containing `987.651`
- **THEN** the response remains the safe 500 `sqlQueryFailed` and its log contains the query and SQLSTATE `22P02`, but neither form of the value nor the original database message

#### Scenario: Failure without supplied parameters
- **GIVEN** a query with no supplied parameters whose database execution fails
- **WHEN** the error is logged
- **THEN** its database message is retained in the log, never in the response

### Requirement: Parameter binding per dialect
Parameter values SHALL be converted to each provider's storage form before binding, so comparisons in SQL behave as
for stored values: decimals, dates, date-times (UTC), booleans and reference ids. A parameter left out MUST be bound
as a typed NULL on every provider.
#### Scenario: Date and decimal parameters
- **GIVEN** a code-built sql query with `from: date` and `min: decimal`, comparing stored date and decimal columns
- **WHEN** it runs with `from` 2026-03-01 and `min` 10.50 on SQLite and PostgreSQL
- **THEN** both providers return the same rows, including the row dated 2026-03-01 priced 10.50

#### Scenario: Optional parameter left out
- **GIVEN** a file with `(@brand IS NULL OR b.name = @brand)` and an optional string `brand`
- **WHEN** the query runs without `p.brand` on PostgreSQL
- **THEN** it returns every brand's row and no "could not determine data type" error

### Requirement: SQL parameter numeric and temporal boundaries
Integer SQL parameters MUST retain the signed Int64 range without stored Int32 validation narrowing them. Datetime
parameters MUST follow named-queries' millisecond precision and UTC year-range rules, answering 422 `paramInvalid`
for nonzero submillisecond precision before execution on both providers (decided during apply). Stored-write
validation is unchanged.

#### Scenario: Int64 SQL threshold retained
- **GIVEN** a sql query with an integer parameter `n`
- **WHEN** it is requested with `p.n=3000000000` on SQLite and PostgreSQL
- **THEN** both providers bind the Int64 value and execute without a storage-conversion failure

#### Scenario: Submillisecond SQL parameter refused
- **GIVEN** a sql query with a datetime parameter `since`
- **WHEN** it is requested with `p.since=2026-03-01T00:00:00.0005Z` on either provider
- **THEN** the response is 422 `paramInvalid` on `p.since`, not a truncated comparison or a 500

### Requirement: Decimal SQL parameter precision
Decimal parameters MUST retain the precision accepted by parsing, without a synthetic field's default storage
precision or scale rejecting or rounding the threshold (decided during apply). This MUST NOT change stored-field
validation or the declared scale used to format result columns.

#### Scenario: Decimal parameter beyond the synthetic field scale
- **GIVEN** stored amounts 10.49 and 10.50 and a decimal `min` parameter in a sql query selecting amounts at least `@min`
- **WHEN** the query runs with `min` 10.495 on SQLite and PostgreSQL
- **THEN** both return only the row priced 10.50, binding 10.495 without rounding or a synthetic-field scale error

### Requirement: Result columns converted
Each result value SHALL be converted to its declared column type and returned in the data API's JSON forms: an
integer from any whole number, a decimal as a string with the column's scale (default 2), a date as `yyyy-MM-dd`, a
date-time in UTC. A value that cannot be converted MUST answer 500 `sqlQueryFailed`, logging the column.

#### Scenario: Average price
- **GIVEN** Lumina products priced 100.00 and 200.02
- **WHEN** the sample report runs with `minPrice` 0
- **THEN** Lumina's row is `{ "brand": "Lumina", "products": 2, "averagePrice": "150.01" }` on SQLite and PostgreSQL

#### Scenario: Text where a number is declared
- **GIVEN** a code-built query declaring `products: int` whose SQL returns the text `many`
- **WHEN** it is run
- **THEN** the response is 500 `sqlQueryFailed` and the log names the column `products`

### Requirement: Row cap without paging
A sql query SHALL return at most `maxRows` rows in the order the SQL gives, as `{ items, truncated }`, where
`truncated` is true when more rows existed. `page`, `size`, `sort`, `dir`, `f` and `view` MUST answer 400 with code
`notSupported` naming the parameter.

#### Scenario: Truncated result
- **GIVEN** a code-built sql query with `maxRows: 2` whose SQL returns 3 rows
- **WHEN** it is requested
- **THEN** the response holds the first 2 rows and `truncated: true`

#### Scenario: Sort refused
- **WHEN** a Manager sends `GET /api/list/catalogue/BrandSummaryReport?p.minPrice=0&sort=brand`
- **THEN** the response is 400 with code `notSupported` on `sort`, saying a sql query orders its rows in the SQL

### Requirement: Result columns checked at startup
At startup, after the migration check, the runtime SHALL prepare the active dialect's file of every sql query in a
read-only session without running it, and compare the result column names with `columns`, as a set and by exact
spelling. A difference, or a statement the database cannot prepare, MUST stop startup with exit 2 and KARU713 at the
query's `columns`, naming the file.

#### Scenario: Column renamed in the file
- **GIVEN** the sample with `AS products` changed to `AS productCount` in `BrandSummary.sqlite.sql`
- **WHEN** the runtime starts on SQLite
- **THEN** it exits 2 with KARU713 at the `columns` line of `catalogue.app.yaml`, naming `BrandSummary.sqlite.sql`, the missing `products` and the undeclared `productCount`

#### Scenario: Folded alias on PostgreSQL
- **GIVEN** the PostgreSQL file with `AVG(p.price) AS averagePrice` unquoted
- **WHEN** the runtime starts on PostgreSQL
- **THEN** it exits 2 with KARU713 saying `averageprice` differs from `averagePrice` only in case and suggesting `AS "averagePrice"`

#### Scenario: Not run at startup
- **GIVEN** a sql query whose file would fail only when executed
- **WHEN** the runtime starts
- **THEN** startup succeeds and no row is read

### Requirement: SQL Server file syntax
In a `.sqlserver.sql` file, `[name]` SHALL be read as a quoted identifier, with `]]` standing for `]`, and a line
holding only `GO`, in any case, with or without a count, outside strings, comments and quoted identifiers, MUST be
KARU327 at that line: the file is sent as one batch. Files of other dialects MUST be scanned as before, where `[` has no
meaning.

#### Scenario: Bracketed table name
- **GIVEN** `reads: [Product]` and `BrandSummary.sqlserver.sql` joining `[catalogue_brand]` on line 3
- **WHEN** the model is loaded
- **THEN** KARU327 at line 3 says the file reads `catalogue_brand` (entity `Catalogue.Brand`), which `reads` does not list

#### Scenario: Escaped bracket
- **GIVEN** a SQL Server file selecting `name AS [a]]b]` from `[catalogue_brand]`
- **WHEN** it is scanned
- **THEN** the identifiers are `a]b` and `catalogue_brand`, both quoted

#### Scenario: GO refused
- **GIVEN** `BrandSummary.sqlserver.sql` whose line 5 is `go`
- **WHEN** the model is loaded
- **THEN** KARU327 at line 5 says a sql query file is sent as one batch and the `GO` line must be removed

#### Scenario: Other dialects unchanged
- **GIVEN** `BrandSummary.postgresql.sql` holding `[catalogue_brand]` and a line `GO` inside a comment
- **WHEN** the model is loaded
- **THEN** the scan finds the same statements, parameters and identifiers as before this change
