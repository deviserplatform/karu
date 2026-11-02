# Spec Delta: sqlite-dialect

## ADDED Requirements

### Requirement: Table rebuild for column changes
For a changed table whose column definitions change, the SQLite DDL generator SHALL emit a rebuild: create
`karu_new_<table>` with the new columns in field order, copy every row with its id, drop the old table, rename the
new one, and recreate every index of the entity. A change that only adds or drops indexes MUST NOT rebuild the
table, and a change that leaves every SQLite column definition equal MUST emit only a comment.

#### Scenario: Alter DDL for Product
- **GIVEN** a code-built Product changed by adding optional `ean`, renaming `warrantyMonths` to `warrantyPeriod`, and making `name` unique
- **WHEN** the SQLite DDL generator renders the operations
- **THEN** it produces `CREATE TABLE "karu_new_catalogue_product"`, `INSERT INTO "karu_new_catalogue_product" (...) SELECT ... "warranty_months" ... FROM "catalogue_product"`, `DROP TABLE "catalogue_product"`, `ALTER TABLE "karu_new_catalogue_product" RENAME TO "catalogue_product"` and the `ux_` and `ix_` indexes of Product including `ux_catalogue_product_name`, matching a stored golden file byte for byte

#### Scenario: Index-only change
- **GIVEN** a change that only makes `name` unique
- **WHEN** the SQLite DDL generator renders it
- **THEN** it emits only `CREATE UNIQUE INDEX "ux_catalogue_product_name" ... WHERE "deleted_at" IS NULL` and no rebuild

#### Scenario: Same storage on SQLite
- **GIVEN** a change of a decimal field from precision 12 to precision 15, or of an enum field to string
- **WHEN** the SQLite DDL generator renders it
- **THEN** it emits a comment saying the SQLite storage does not change, and no statement

### Requirement: SQLite conversion expressions
The rebuild copy SHALL convert values with expressions that keep NULL as NULL: int to decimal as REAL, int to
string as decimal digits, bool to `true` or `false`, decimal to string with exactly the field's scale, and date,
datetime, enum and string values unchanged. A review placeholder MUST appear in the copy where the column's value
is selected.

#### Scenario: NULL kept in a conversion
- **GIVEN** an optional decimal field with scale 2 holding NULL on one row and 5 on another, changed to string
- **WHEN** the rebuild runs
- **THEN** the rows hold NULL and `5.00`
