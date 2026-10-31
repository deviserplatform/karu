# Spec Delta

## MODIFIED Requirements

### Requirement: Datasource declaration
`infra/datasources.yaml` SHALL map data source names to declarations and MUST declare `default`. A declaration
is `dialect: sqlite` with a database `file` path relative to the model root, or `dialect: postgresql` with
`connectionEnv`, the name of the environment variable holding the connection string. Any other dialect MUST be
an error listing `sqlite, postgresql`. A declaration with keys of the other dialect MUST be an error.

#### Scenario: Unsupported dialect
- **GIVEN** `default: { dialect: oracle, file: data/app.db }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `oracle` saying the supported dialects are sqlite and postgresql

#### Scenario: SQLite and PostgreSQL declared
- **GIVEN** `default: { dialect: sqlite, file: data/backoffice.db }` and `postgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings, and the metamodel lists both data sources in declaration order

#### Scenario: Connection string in YAML refused
- **GIVEN** `postgres: { dialect: postgresql, connection: "Host=db;Password=x" }`
- **WHEN** the model is loaded
- **THEN** loading fails with an unknown-key error at `connection` listing `dialect` and `connectionEnv`

#### Scenario: Keys of the other dialect
- **GIVEN** `default: { dialect: sqlite, connectionEnv: KARU_DB }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `connectionEnv` saying a sqlite data source takes `file`

#### Scenario: No default data source
- **GIVEN** `infra/datasources.yaml` declaring only `postgres: { dialect: postgresql, connectionEnv: KARU_DB }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error saying the data source `default` is required

#### Scenario: Datasource file missing
- **GIVEN** a model folder without `infra/datasources.yaml`
- **WHEN** the model is loaded
- **THEN** loading fails with an error naming `infra/datasources.yaml`

### Requirement: Dialect limits checked at load
The loader MUST check field declarations against the limits of every dialect declared in
`infra/datasources.yaml`, because one model and one snapshot serve all of them. A decimal precision above 15
MUST be an error when SQLite is declared (SQLite stores decimals as REAL, exact only to 15 significant digits),
and above 28 when PostgreSQL is declared (the platform's decimal type holds 28 digits).

#### Scenario: Decimal precision too high for SQLite
- **GIVEN** `price: { type: decimal, precision: 18 }` and dialect `sqlite`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `18` saying SQLite supports decimal precision up to 15

#### Scenario: Precision allowed on PostgreSQL only
- **GIVEN** `price: { type: decimal, precision: 18 }` and only a `postgresql` data source declared
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Strictest declared dialect wins
- **GIVEN** `price: { type: decimal, precision: 18 }` and both a `sqlite` and a `postgresql` data source declared
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `18` saying SQLite supports decimal precision up to 15
