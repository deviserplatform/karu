## MODIFIED Requirements

### Requirement: Datasource declaration
`infra/datasources.yaml` SHALL map data source names to declarations and MUST declare `default`. A declaration
is `dialect: sqlite` with a database `file` relative to the model root, or `dialect: postgresql` or `dialect:
sqlserver` with `connectionEnv`, the environment variable holding the connection string, and optionally
`platformSchema`. Any other dialect MUST be an error listing `sqlite, postgresql, sqlserver`. Keys of another
dialect MUST be an error.

#### Scenario: Unsupported dialect
- **GIVEN** `default: { dialect: oracle, file: data/app.db }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `oracle` saying the supported dialects are sqlite, postgresql, sqlserver

#### Scenario: SQLite and PostgreSQL declared
- **GIVEN** `default: { dialect: sqlite, file: data/backoffice.db }` and `postgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings, and the metamodel lists both data sources in declaration order

#### Scenario: SQL Server declared
- **GIVEN** `default: { dialect: sqlite, file: data/app.db }` and `sql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION }`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings, and the data source `sql` has dialect `sqlserver`

#### Scenario: Platform schema declared
- **GIVEN** `postgres: { dialect: postgresql, connectionEnv: KARU_DB, platformSchema: karu }`
- **WHEN** the model is loaded
- **THEN** loading succeeds, and the data source's platform schema is `karu`

#### Scenario: Connection string in YAML refused
- **GIVEN** `postgres: { dialect: postgresql, connection: "Host=db;Password=***" }`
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

## ADDED Requirements

### Requirement: SQL Server limits checked at load
When a `sqlserver` data source is declared, KARU703 MUST refuse decimal precision above 28. KARU728 MUST refuse four
cases: a unique `string` field without `max` or with `max` above 850, a `string` id with `max` above 450, a composite
key needing more than 900 bytes (`int` 4, integer id or reference 8, `uuid` 16, `string` 2 per `max` character), and a
unique `enum` field. Each message names SQL Server's limit.

#### Scenario: Unique string too long
- **GIVEN** `email: { type: string, max: 1000, unique: true }` and a `sqlserver` data source
- **WHEN** the model is loaded
- **THEN** loading fails with KARU728 at `email` saying a unique string needs max 850 or less on sqlserver

#### Scenario: Same field without SQL Server
- **GIVEN** the same field and only `sqlite` and `postgresql` data sources
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: String id too long
- **GIVEN** `id: { type: string, max: 500 }` and a `sqlserver` data source
- **WHEN** the model is loaded
- **THEN** loading fails with KARU728 saying a string id needs max 450 or less on sqlserver

#### Scenario: Composite key too wide
- **GIVEN** `key: [code, region]` with `code: { type: string, max: 400 }`, `region: { type: string, max: 100 }` and a `sqlserver` data source
- **WHEN** the model is loaded
- **THEN** loading fails with KARU728 saying the key needs 1000 bytes and sqlserver primary keys hold at most 900

#### Scenario: Decimal precision above 28
- **GIVEN** `price: { type: decimal, precision: 30 }` and only a `sqlserver` data source
- **WHEN** the model is loaded
- **THEN** loading fails with KARU703 at `30` saying sqlserver supports decimal precision up to 28
