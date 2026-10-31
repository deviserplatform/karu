# Spec Delta

## MODIFIED Requirements

### Requirement: Generate a script from the model diff
`karu migrations add <folder> [name]` SHALL compare the metamodel with the last snapshot (an empty schema when
none exists) and write the next numbered script `migrations/<dialect>/<NNNN>_<name>.sql` for every dialect
declared in `infra/datasources.yaml`, with the same number and name in each folder, then update the snapshot.
The default name describes the change, such as `create_product`.

#### Scenario: First migration for the pilot
- **GIVEN** the pilot model, declaring a `sqlite` and a `postgresql` data source, with no `migrations/` folder
- **WHEN** `karu migrations add samples/backoffice create_catalogue` runs
- **THEN** it writes `migrations/sqlite/0001_create_catalogue.sql` and `migrations/postgresql/0001_create_catalogue.sql`, each containing the create-table and index DDL for Brand, Category and Product in its dialect, writes `migrations/model-snapshot.json`, prints the three paths and exits 0

#### Scenario: Only SQLite declared
- **GIVEN** a model declaring only a `sqlite` data source and no `migrations/` folder
- **WHEN** `karu migrations add` runs
- **THEN** it writes only `migrations/sqlite/0001_<name>.sql` and the snapshot

#### Scenario: Nothing changed
- **GIVEN** a model whose snapshot matches the metamodel
- **WHEN** `karu migrations add` runs
- **THEN** it writes no file, prints `no schema changes` and exits 0

### Requirement: Apply pending scripts with a journal
`karu migrate <folder> [--datasource <name>] [--database <file>]` SHALL apply unapplied scripts of the selected
data source's dialect in numeric order, each in its own transaction, and record name, SHA-256 checksum and UTC
time in the table `karu_migrations`. A failing script MUST be rolled back, stop the run and exit 1. The data
source is `--datasource`, else `KARU_DATASOURCE`, else `default`. `--database` applies to SQLite data sources
only.

#### Scenario: Migrate a new database
- **GIVEN** the pilot model and no database file
- **WHEN** `karu migrate samples/backoffice` runs
- **THEN** it creates the database file, applies `0001_create_catalogue.sql` from `migrations/sqlite/`, records it in `karu_migrations`, and exits 0

#### Scenario: Migrate a PostgreSQL database
- **GIVEN** the pilot model, an empty PostgreSQL database, and `KARU_POSTGRES_CONNECTION` holding its connection string
- **WHEN** `karu migrate samples/backoffice --datasource postgres` runs
- **THEN** it applies `0001_create_catalogue.sql` from `migrations/postgresql/`, records it in `karu_migrations` in that database, and exits 0

#### Scenario: Migrate twice
- **GIVEN** a database where all scripts are applied
- **WHEN** `karu migrate` runs again
- **THEN** it applies nothing, prints `database is up to date`, and exits 0

#### Scenario: Failing script
- **GIVEN** a script with a SQL syntax error
- **WHEN** `karu migrate` runs
- **THEN** no part of that script is applied, it is not recorded in the journal, and the command exits 1 naming the script

#### Scenario: Unknown data source name
- **GIVEN** the pilot model
- **WHEN** `karu migrate samples/backoffice --datasource staging` runs
- **THEN** it exits 1 saying data source `staging` is not declared and listing `default, postgres`

#### Scenario: Connection variable not set
- **GIVEN** the pilot model and `KARU_POSTGRES_CONNECTION` unset
- **WHEN** `karu migrate samples/backoffice --datasource postgres` runs
- **THEN** it exits 1 saying the environment variable `KARU_POSTGRES_CONNECTION` for data source `postgres` is not set

#### Scenario: Database option on PostgreSQL
- **WHEN** `karu migrate samples/backoffice --datasource postgres --database x.db` runs
- **THEN** it exits 2 saying `--database` applies only to sqlite data sources

### Requirement: Startup refuses to serve on drift
At startup the runtime MUST refuse to serve, log the reason and exit non-zero when a script in the selected
dialect's folder is not in the journal, a journalled script's checksum differs from its file, the metamodel's
snapshot differs from `migrations/model-snapshot.json`, or the data source cannot be reached. The runtime selects
the data source with `--datasource`, else `KARU_DATASOURCE`, else `default`.

#### Scenario: Unapplied script
- **GIVEN** `0001_create_catalogue.sql` exists and the database journal is empty
- **WHEN** the runtime starts
- **THEN** it exits non-zero with a message naming the script and telling the operator to run `karu migrate`

#### Scenario: Model changed without a migration
- **GIVEN** a migrated database and a field added to Product in YAML
- **WHEN** the runtime starts
- **THEN** it exits non-zero with a message telling the author to run `karu migrations add`

#### Scenario: Applied script edited
- **GIVEN** an applied script whose file content was changed afterwards
- **WHEN** the runtime starts
- **THEN** it exits non-zero naming the script whose checksum differs

#### Scenario: Server unreachable
- **GIVEN** data source `postgres` whose connection string points at a port where no server listens
- **WHEN** the runtime starts with `--datasource postgres`
- **THEN** it exits non-zero with a message saying data source `postgres` cannot be reached, not that a script is unapplied

#### Scenario: Serving from PostgreSQL
- **GIVEN** a PostgreSQL database migrated with `karu migrate --datasource postgres`
- **WHEN** the runtime starts with `KARU_DATASOURCE=postgres`
- **THEN** it serves the API, and its startup log line names dialect `postgresql`

### Requirement: Database built from other scripts
When the journal of the database lists a script that is not in the dialect's folder, the runtime MUST refuse to
serve and `karu migrate` MUST apply nothing and exit 1. Both MUST name the script and tell the operator that, in
development, the database is to be recreated and rebuilt with `karu migrate`: for SQLite by deleting the
database file, for PostgreSQL by dropping and recreating the database.

#### Scenario: Walking-skeleton database
- **GIVEN** a database whose journal lists `0001_create_product.sql`, and a migrations folder holding only `0001_create_catalogue.sql`
- **WHEN** the runtime starts or `karu migrate` runs
- **THEN** it exits non-zero naming `0001_create_product.sql` and telling the operator to delete the database file and run `karu migrate`

## ADDED Requirements

### Requirement: Dialect script sets stay aligned
Before writing, `karu migrations add` MUST check that the folder of every declared dialect holds the same script
names. When they differ, it MUST fail without writing files, name the missing scripts per dialect, and tell the
author to regenerate the migrations for all declared dialects.

#### Scenario: PostgreSQL declared after SQLite scripts exist
- **GIVEN** `migrations/sqlite/0001_create_catalogue.sql`, no `migrations/postgresql/` folder, and a `postgresql` data source newly declared
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1 naming `0001_create_catalogue.sql` as missing for `postgresql`, and writes no file
