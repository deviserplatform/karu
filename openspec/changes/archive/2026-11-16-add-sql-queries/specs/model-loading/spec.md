# Spec Delta

## MODIFIED Requirements

### Requirement: Model folder layout
The loader SHALL read `app.yaml`, one folder `features/<name>/` per listed feature holding `<name>.app.yaml`,
optionally `<name>.ui.yaml` and the `<File>.<dialect>.sql` files of its sql queries, `infra/datasources.yaml`, and
optionally `infra/identity.yaml`, `notifications.yaml`, `connectors.yaml` and `jobs.yaml`. A listed feature without
its folder or app file MUST be an error. An unlisted feature folder or a stray file in a feature folder MUST be a
warning.

#### Scenario: Pilot model loads
- **GIVEN** `samples/backoffice` with `app.yaml` listing `catalogue` and `customers`, their feature files, `infra/datasources.yaml`, `infra/identity.yaml`, `infra/notifications.yaml`, `infra/connectors.yaml` and `infra/jobs.yaml`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: Listed feature folder is missing
- **GIVEN** a manifest listing `features: [catalogue, orders]` and no `features/orders/` folder
- **WHEN** the model is loaded
- **THEN** loading fails with an error located at the `orders` item in `app.yaml`

#### Scenario: Unlisted feature folder
- **GIVEN** a folder `features/returns/` that the manifest does not list
- **WHEN** the model is loaded
- **THEN** loading succeeds and reports a warning naming `features/returns`

#### Scenario: Feature without a UI file
- **GIVEN** a feature folder holding only its application file
- **WHEN** the model is loaded
- **THEN** loading succeeds and the feature uses the computed default UI

#### Scenario: UI file named for another feature
- **GIVEN** a file `features/catalogue/orders.ui.yaml`
- **WHEN** the model is loaded
- **THEN** loading succeeds with a warning that the file is ignored because the folder holds `catalogue.app.yaml` and `catalogue.ui.yaml` only

#### Scenario: Identity file validated
- **GIVEN** `infra/identity.yaml` with a dev user `{ name: sales.dev }` without `roles`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at that user in `infra/identity.yaml` naming the missing key `roles`

#### Scenario: SQL files of the feature
- **GIVEN** `features/catalogue/BrandSummary.sqlite.sql` and `BrandSummary.postgresql.sql`, named by the sql query `BrandSummary`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no KARU604 warning, and the query holds both files' text

#### Scenario: SQL file of an unknown dialect
- **GIVEN** a file `features/catalogue/BrandSummary.mssql.sql`
- **WHEN** the model is loaded
- **THEN** loading succeeds with a KARU604 warning at that file saying `mssql` is not a dialect that infra/datasources.yaml declares
