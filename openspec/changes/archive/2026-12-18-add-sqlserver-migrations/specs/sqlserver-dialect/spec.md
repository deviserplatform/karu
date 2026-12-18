## ADDED Requirements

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

### Requirement: Mapped entities refused on SQL Server
When `infra/datasources.yaml` declares a `sqlserver` data source, the loader MUST refuse every mapped entity with
KARU727, naming the entity and the data source and saying mapped entities on SQL Server come in a later Karu release.
`kind: sql` queries and changes to existing tables are not refused.

#### Scenario: Mapped entity refused
- **GIVEN** `samples/legacy-orders` with a data source `sql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER }` added
- **WHEN** `karu validate` runs
- **THEN** it exits 1 with KARU727 for each mapped entity

#### Scenario: Altered table written for every dialect
- **GIVEN** a model with sqlite and sqlserver data sources and migrations, whose Product gains an optional field
- **WHEN** `karu migrations add` runs
- **THEN** each dialect folder, `sqlserver` included, gains a script with the same number and name

#### Scenario: New table still written
- **GIVEN** the same model, whose change only adds a new entity
- **WHEN** `karu migrations add` runs
- **THEN** each dialect folder, `sqlserver` included, gains a script with the same number and name

## REMOVED Requirements

### Requirement: Features that come later refused on SQL Server
**Reason**: Change add-sqlserver-migrations runs `kind: sql` queries and changes to existing tables on SQL Server; only
mapped entities stay refused.
**Migration**: See "Mapped entities refused on SQL Server", which keeps the KARU727 refusal of mapped entities.
