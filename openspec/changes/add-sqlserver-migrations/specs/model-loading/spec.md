## ADDED Requirements

### Requirement: Read-only login declaration
A `sqlserver` data source MAY declare `readOnlyConnectionEnv`, the name of an environment variable holding the
connection string of a login that can only read. It MUST be declared when the model has a `kind: sql` query; its
absence is an error at the data source naming the key. On a `sqlite` or `postgresql` data source it MUST be an error
at the key. The connection string itself never goes into YAML.

#### Scenario: Declared with sql queries
- **GIVEN** a sql query and `sql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER, readOnlyConnectionEnv: KARU_SQLSERVER_READ }`
- **WHEN** the model is loaded
- **THEN** loading succeeds, and the data source `sql` has read-only variable `KARU_SQLSERVER_READ`

#### Scenario: Missing with sql queries
- **GIVEN** a sql query `BrandSummary` and `sql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `sql` saying a sqlserver data source needs `readOnlyConnectionEnv` when the model has sql queries

#### Scenario: Not needed without sql queries
- **GIVEN** a model without sql queries and `sql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER }`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: Refused on PostgreSQL
- **GIVEN** `postgres: { dialect: postgresql, connectionEnv: KARU_DB, readOnlyConnectionEnv: KARU_DB_READ }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `readOnlyConnectionEnv` saying it belongs to a sqlserver data source
