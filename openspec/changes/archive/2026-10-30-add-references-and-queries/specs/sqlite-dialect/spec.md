# Spec Delta

## MODIFIED Requirements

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

### Requirement: Column types and constraints
The type mapper SHALL map field types to the storage types above. Required fields MUST be `NOT NULL`, `id` MUST
be `INTEGER PRIMARY KEY`, a reference column MUST carry `REFERENCES "<target table>" ("id")` and get an index
`ix_<table>_<column>`, and each unique field MUST get a partial unique index `ux_<table>_<column>` with
`WHERE "deleted_at" IS NULL`.

#### Scenario: Create-table DDL for Product
- **GIVEN** the pilot metamodel
- **WHEN** the DDL generator renders the operations for Product
- **THEN** it produces `CREATE TABLE "catalogue_product"` with `"id" INTEGER PRIMARY KEY`, `"deleted_at" TEXT`, `"sku" TEXT NOT NULL`, `"brand_id" INTEGER NOT NULL REFERENCES "catalogue_brand" ("id")`, `"price" REAL NOT NULL`, a `CREATE UNIQUE INDEX "ux_catalogue_product_sku" ... WHERE "deleted_at" IS NULL` and a `CREATE INDEX "ix_catalogue_product_brand_id"`, matching a stored golden file byte for byte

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
