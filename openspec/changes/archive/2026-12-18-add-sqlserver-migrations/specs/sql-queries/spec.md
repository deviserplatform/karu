## MODIFIED Requirements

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

## ADDED Requirements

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
