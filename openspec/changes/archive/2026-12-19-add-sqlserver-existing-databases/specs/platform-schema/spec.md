## MODIFIED Requirements

### Requirement: Platform schema setting
A `postgresql` or `sqlserver` data source in `infra/datasources.yaml` SHALL accept `platformSchema`, a name matching
`^[a-z_][a-z0-9_]*$` of at most 63 bytes. KARU725 MUST refuse the key on a `sqlite` data source, a name starting with
`pg_` on `postgresql`, and the names `sys`, `guest`, `information_schema` or a `db_` prefix on `sqlserver`. When the
model has a mapped entity, a `postgresql` or `sqlserver` data source without `platformSchema` MUST get warning KARU726.

#### Scenario: Schema declared
- **GIVEN** `postgres: { dialect: postgresql, connectionEnv: KARU_DB, platformSchema: karu }`
- **WHEN** the model is loaded
- **THEN** loading succeeds without diagnostics, and the data source's platform schema is `karu`

#### Scenario: Refused on SQLite
- **GIVEN** `default: { dialect: sqlite, file: data/app.db, platformSchema: karu }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU725 at `platformSchema`

#### Scenario: Reserved prefix
- **GIVEN** a postgresql data source with `platformSchema: pg_karu`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU725 at `pg_karu`

#### Scenario: Schema declared on SQL Server
- **GIVEN** `sql: { dialect: sqlserver, connectionEnv: KARU_DB, platformSchema: karu }`
- **WHEN** the model is loaded
- **THEN** loading succeeds without diagnostics, and the data source's platform schema is `karu`

#### Scenario: Reserved name on SQL Server
- **GIVEN** a sqlserver data source with `platformSchema: db_owner`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU725 at `db_owner`

#### Scenario: Mapped model without a platform schema
- **GIVEN** a model with a mapped entity and `postgres: { dialect: postgresql, connectionEnv: KARU_DB }`
- **WHEN** `karu validate` runs
- **THEN** it reports warning KARU726 at `postgres` and exits 0

#### Scenario: Mapped sample sets a platform schema
- **GIVEN** `samples/legacy-orders`, whose postgresql data source sets `platformSchema: karu_platform`
- **WHEN** `karu validate samples/legacy-orders` runs
- **THEN** it reports no KARU726

#### Scenario: Mapped model on SQL Server without a platform schema
- **GIVEN** a model with a mapped entity and `sql: { dialect: sqlserver, connectionEnv: KARU_DB }`
- **WHEN** `karu validate` runs
- **THEN** it reports warning KARU726 at `sql` and exits 0
