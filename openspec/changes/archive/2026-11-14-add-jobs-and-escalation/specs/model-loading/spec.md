# Spec Delta

## MODIFIED Requirements

### Requirement: Model folder layout
The loader SHALL read `app.yaml` at the model root, one folder `features/<name>/` per feature listed in the
manifest holding `<name>.app.yaml` and optionally `<name>.ui.yaml`, `infra/datasources.yaml`, and optionally
`infra/identity.yaml`, `infra/notifications.yaml`, `infra/connectors.yaml` and `infra/jobs.yaml`. A listed feature
without its folder or app file MUST be an error. An unlisted feature folder or a stray file in a feature folder MUST be
a warning.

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

## ADDED Requirements

### Requirement: Job binding file validated
When `infra/jobs.yaml` exists the loader SHALL validate it against `schemas/jobs.schema.json`, with positions in that
file. A model without the file MUST load as before.

#### Scenario: Top-level key misspelt
- **GIVEN** `infra/jobs.yaml` with `job:` instead of `jobs:`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `job` that lists `jobs` and `contracts`
