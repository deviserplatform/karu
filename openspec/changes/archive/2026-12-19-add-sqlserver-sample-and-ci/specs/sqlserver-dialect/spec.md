## MODIFIED Requirements

### Requirement: SQL Server tests
The provider behaviour tests SHALL run on SQL Server against the server named by `KARU_TEST_SQLSERVER`, each test as its
own login, database user and schema, all dropped afterwards. They MUST be reported as skipped, not passed or failed,
when the variable is unset, unless `KARU_TEST_SQLSERVER_REQUIRED` is `true`: then they MUST fail naming the variable. Golden DDL and SQL tests MUST run without a server.

#### Scenario: No test server
- **GIVEN** `KARU_TEST_SQLSERVER` is unset
- **WHEN** the backend tests run
- **THEN** the SQL Server database tests are reported as skipped and the SQL Server golden DDL and SQL tests run and pass

#### Scenario: Test server available
- **GIVEN** `KARU_TEST_SQLSERVER` holds the connection string of the local SQL Server container
- **WHEN** the backend tests run
- **THEN** the SQL Server database tests run, each connected as its own login with its own default schema, and no test login, user or schema remains afterwards

#### Scenario: Server required but not named
- **GIVEN** `KARU_TEST_SQLSERVER_REQUIRED` is `true` and `KARU_TEST_SQLSERVER` is unset
- **WHEN** the backend tests run
- **THEN** every SQL Server database test fails with a message naming `KARU_TEST_SQLSERVER`, no SQL Server test is reported as skipped, and the golden DDL and SQL tests still pass

## ADDED Requirements

### Requirement: Backoffice sample on SQL Server
The backoffice sample SHALL declare a `sqlserver` data source after `default` and `postgres`, with `connectionEnv` and
`readOnlyConnectionEnv`. `default` (SQLite) MUST stay the default. Its `migrations/sqlserver/` MUST hold the same script
numbers and names as the other dialect folders, each byte-identical to what `karu migrations add` writes for SQL Server
at that step. Its sql query MUST have a `.sqlserver.sql` file. The other dialects' files MUST NOT change.

#### Scenario: Sample declares three data sources
- **GIVEN** `samples/backoffice`
- **WHEN** it is loaded
- **THEN** its data sources are `default` (sqlite, file `data/backoffice.db`), `postgres` (postgresql, `KARU_POSTGRES_CONNECTION`) and `sqlserver` (sqlserver, `KARU_SQLSERVER_CONNECTION`, read-only `KARU_SQLSERVER_READ`), in that order, and the active one is `default`

#### Scenario: Sample still validates and checks
- **GIVEN** `samples/backoffice` with its extensions built
- **WHEN** `karu validate samples/backoffice` and `karu migrations check samples/backoffice` run
- **THEN** both exit 0, without reading any connection variable

#### Scenario: Same script names in every folder
- **GIVEN** `samples/backoffice/migrations`
- **WHEN** the three dialect folders are listed
- **THEN** each holds exactly `0001_create_catalogue.sql`, `0002_add_premium.sql`, `0003_add_price_change.sql`, `0004_add_customers.sql` and `0005_add_tax_number.sql`

#### Scenario: Scripts replay the sample's history
- **GIVEN** a copy of the sample declaring all three dialects, rewound to its first migration, without a `migrations/` folder
- **WHEN** `karu migrations add` runs once per step of the sample's history (`create_catalogue`, `add_premium`, `add_price_change`, `add_customers`, `add_tax_number`), the model restored step by step
- **THEN** every written script of every dialect and the final snapshot are byte-identical to the committed files

#### Scenario: Other dialects untouched
- **GIVEN** the branch of this change
- **WHEN** `git diff origin/main -- samples/backoffice/migrations/sqlite samples/backoffice/migrations/postgresql samples/backoffice/migrations/model-snapshot.json samples/backoffice/features/catalogue/BrandSummary.sqlite.sql samples/backoffice/features/catalogue/BrandSummary.postgresql.sql` runs
- **THEN** it prints nothing

### Requirement: Backoffice sample migrated on SQL Server matches its model
A test SHALL apply the sample's `migrations/sqlserver/` scripts to an empty SQL Server schema and compare the result
with the schema the current model creates in one fresh script: every table, column type, length, precision, scale,
nullability, collation and identity, every key, index, foreign key, check and default constraint. The sample's
`BrandSummary.sqlserver.sql` MUST run on the migrated schema.

#### Scenario: Migrated schema equals a fresh one
- **GIVEN** `KARU_TEST_SQLSERVER` names a server, and two empty schemas
- **WHEN** the five sample scripts are migrated into the first, and the model's fresh first script is applied to the second
- **THEN** all five scripts are applied and journalled with their checksums, the two schemas describe the same tables, columns and constraints, and migrating again applies nothing

#### Scenario: Brand summary runs on the migrated schema
- **GIVEN** the migrated schema with two brands and three live products priced 100.00, 200.00 and 300.00, two of them of the first brand, and one soft-deleted product
- **WHEN** `BrandSummary.sqlserver.sql` runs with `minPrice` 0
- **THEN** it returns one row per brand ordered by name, with columns `brand`, `products` and `averagePrice`, counting only live products, and averages 150.00 and 300.00

### Requirement: Legacy orders sample on SQL Server documented
The legacy-orders README SHALL have a section "Run it on SQL Server". It loads `fixtures/sqlserver.sql` into an empty
database and applies the SQL Server storage form to a copy of the sample. It then declares a `sqlserver` data source in
that copy, runs `karu db verify` and starts the runtime. Every command in it MUST work as written against the
development SQL Server container. The sample's own files MUST NOT change.

#### Scenario: README steps work as written
- **GIVEN** the development SQL Server container and an empty database
- **WHEN** the commands of the section run in order from the repository root
- **THEN** `karu db verify` prints `mapped tables match the model`, and the runtime starts on the `sqlserver` data source and lists the three live orders

#### Scenario: Sample files unchanged
- **GIVEN** the branch of this change
- **WHEN** `git diff origin/main -- samples/legacy-orders` runs
- **THEN** only `samples/legacy-orders/README.md` differs

### Requirement: SQL Server documented as supported
The guide's Databases page SHALL have a SQL Server section covering setup and the minimum version 2019, SNAPSHOT
isolation, the application login and its permissions, the read-only login, adding SQL Server to an application that
already has migrations, and the differences from SQLite and PostgreSQL that the plan lists. README.md MUST list SQL
Server as supported. No public text may call SQL Server "being considered"; MySQL stays so.

#### Scenario: No longer considered
- **GIVEN** the branch of this change
- **WHEN** `README.md` and `docs/guide/` are searched for `being considered`
- **THEN** the only match is the README sentence naming MySQL, and it does not name SQL Server

#### Scenario: README lists SQL Server
- **GIVEN** `README.md`
- **WHEN** its project status and its diagram are read
- **THEN** the databases are SQLite, PostgreSQL and SQL Server 2019 or later

#### Scenario: Guide section complete
- **GIVEN** `docs/guide/host/databases.md`
- **WHEN** its SQL Server section is read
- **THEN** it shows the `sqlserver` data source with `connectionEnv` and `readOnlyConnectionEnv`, `ALLOW_SNAPSHOT_ISOLATION ON`, a login that owns its default schema with `CREATE TABLE` (and `CREATE SCHEMA` for `platformSchema`), a reader user in `db_datareader` only, and the differences: trailing spaces, characters above U+FFFF, uuid order, the 2,098-parameter limit, `GO` batches in scripts but not in `.sqlserver.sql` files, and the index-key size limits
