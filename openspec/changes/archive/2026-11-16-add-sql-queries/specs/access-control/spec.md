# Spec Delta

## MODIFIED Requirements

### Requirement: Permission entries
A feature's `permissions` SHALL map an entity of the feature to `{ read, create, update, delete }` role lists, and a
command or a sql query of the feature to a role list. Every ordinary role MUST be declared in `app.yaml`; the sole
reserved exception is `[System]` on a custom command. An entry for an unknown element, a YAML query, a `kind` command,
or of the wrong shape MUST be an error.

#### Scenario: Undeclared role
- **GIVEN** `permissions: { Product: { read: [Sales, Buyer] } }` and no role `Buyer`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Buyer` listing the declared roles

#### Scenario: Entry for a standard command
- **GIVEN** a command `DeleteOrder` with `kind: delete` and `permissions: { DeleteOrder: [Admin] }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `DeleteOrder` saying it uses the `delete` entry of `Order`

#### Scenario: List for an entity
- **GIVEN** `permissions: { Product: [Manager] }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Product` saying an entity takes `{ read, create, update, delete }`

#### Scenario: Command nobody may run
- **GIVEN** roles are declared and command `PublishProduct` has no permissions entry
- **WHEN** the model is loaded
- **THEN** loading succeeds with a warning at `PublishProduct` saying no role may run it

#### Scenario: Entry for a sql query
- **GIVEN** a sql query `BrandSummary` and `permissions: { BrandSummary: [Manager] }`
- **WHEN** the model is loaded
- **THEN** loading succeeds, and `permissions: { BrandSummary: { read: [Manager] } }` instead fails at `BrandSummary` saying a sql query takes a role list

#### Scenario: Entry for a YAML query
- **GIVEN** `permissions: { AllProducts: [Manager] }`
- **WHEN** the model is loaded
- **THEN** loading fails at `AllProducts` saying a YAML query is read with the read list of its source entity

#### Scenario: System on a sql query
- **GIVEN** `permissions: { BrandSummary: [System] }`
- **WHEN** the model is loaded
- **THEN** loading fails at `System` saying System runs no sql queries

## ADDED Requirements

### Requirement: SQL query permission on the API
`GET /api/query/{feature}/{Query}` and `GET /api/list/{feature}/{Page}` for a sql query SHALL answer 403 `forbidden`
unless the caller holds a role of the query's entry, checked after the 404 and before any parameter is parsed or SQL
runs. The entities in `reads` grant nothing: their read lists are not consulted.

#### Scenario: Read on the entities is not enough
- **GIVEN** sales.dev, who may read Product and Brand, and `BrandSummary: [Manager]`
- **WHEN** sales.dev sends `GET /api/list/catalogue/BrandSummaryReport?p.minPrice=bad`
- **THEN** the response is 403 with code `forbidden` naming `Brand summary`, not 422

#### Scenario: Role without entity read
- **GIVEN** a code-built model where role Analyst may read nothing and `Report: [Analyst]`
- **WHEN** an Analyst caller requests the report
- **THEN** the response is 200
