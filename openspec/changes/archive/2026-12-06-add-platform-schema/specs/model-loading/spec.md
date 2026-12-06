# Spec Delta

## MODIFIED Requirements

### Requirement: Datasource declaration
`infra/datasources.yaml` SHALL map data source names to declarations and MUST declare `default`. A declaration
is `dialect: sqlite` with a database `file` path relative to the model root, or `dialect: postgresql` with
`connectionEnv`, the name of the environment variable holding the connection string, and optionally
`platformSchema`, the schema for Karu's platform tables. Any other dialect MUST be an error listing
`sqlite, postgresql`. A declaration with keys of the other dialect MUST be an error.

#### Scenario: Unsupported dialect
- **GIVEN** `default: { dialect: oracle, file: data/app.db }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `oracle` saying the supported dialects are sqlite and postgresql

#### Scenario: SQLite and PostgreSQL declared
- **GIVEN** `default: { dialect: sqlite, file: data/backoffice.db }` and `postgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings, and the metamodel lists both data sources in declaration order

#### Scenario: Platform schema declared
- **GIVEN** `postgres: { dialect: postgresql, connectionEnv: KARU_DB, platformSchema: karu }`
- **WHEN** the model is loaded
- **THEN** loading succeeds, and the data source's platform schema is `karu`

#### Scenario: Connection string in YAML refused
- **GIVEN** `postgres: { dialect: postgresql, connection: "Host=db;Password=x" }`
- **WHEN** the model is loaded
- **THEN** loading fails with an unknown-key error at `connection` listing `dialect`, `connectionEnv` and `platformSchema`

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
