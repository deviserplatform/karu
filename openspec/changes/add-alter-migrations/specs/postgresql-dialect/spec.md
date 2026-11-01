# Spec Delta: postgresql-dialect

## ADDED Requirements

### Requirement: ALTER TABLE for column changes
The PostgreSQL DDL generator SHALL render a changed table as `ALTER TABLE` statements: `ADD COLUMN`, `DROP COLUMN`,
`RENAME COLUMN` with its `ux_`/`ix_` indexes and its `<table>_<column>_fkey` constraint renamed to match, and
`ALTER COLUMN ... TYPE ... USING` for automatic conversions, `SET NOT NULL` and `DROP NOT NULL`. Index changes use
`CREATE INDEX` and `DROP INDEX`. Text columns MUST keep `COLLATE "C"`.

#### Scenario: Alter DDL for Product
- **GIVEN** a code-built Product changed by adding optional `ean`, renaming `warrantyMonths` to `warrantyPeriod`, and making `name` unique
- **WHEN** the PostgreSQL DDL generator renders the operations
- **THEN** it produces `ALTER TABLE "catalogue_product" ADD COLUMN "ean" text COLLATE "C"`, `ALTER TABLE "catalogue_product" RENAME COLUMN "warranty_months" TO "warranty_period"` and `CREATE UNIQUE INDEX "ux_catalogue_product_name" ... WHERE "deleted_at" IS NULL`, matching a stored golden file byte for byte, without a database server

#### Scenario: Reference column renamed
- **GIVEN** Product's reference field `brand` renamed to `maker`
- **WHEN** the PostgreSQL DDL generator renders it
- **THEN** it renames the column `brand_id` to `maker_id`, the index `ix_catalogue_product_brand_id` to `ix_catalogue_product_maker_id`, and the constraint `catalogue_product_brand_id_fkey` to `catalogue_product_maker_id_fkey`

### Requirement: PostgreSQL conversions keep SQLite's stored values
Automatic conversions SHALL store the same values as SQLite's: bool to `true` or `false`, decimal to text with the
field's scale, date to `yyyy-MM-dd`, datetime to UTC `yyyy-MM-dd HH:mm:ss.fff`, NULL kept. A review conversion
MUST be rendered as add a new column, `UPDATE` it from the placeholder, drop the old column and rename the new one,
because `ALTER COLUMN ... USING` cannot hold the subquery a reviewer usually writes.

#### Scenario: Datetime to string on PostgreSQL
- **GIVEN** a datetime field holding 2026-10-28T08:05:00Z changed to string, and a test server
- **WHEN** the generated script is applied
- **THEN** the stored text is `2026-10-28 08:05:00.000`, whatever the server's time zone setting

#### Scenario: Review conversion shape
- **GIVEN** Product's enum field `category` changed to `{ ref: Category }`
- **WHEN** the PostgreSQL DDL generator renders it
- **THEN** it adds `category_id bigint REFERENCES "catalogue_category" ("id")`, updates it from a `karu_review(...)` call, sets it NOT NULL when required, drops `category`, and creates `ix_catalogue_product_category_id`
