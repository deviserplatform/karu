## MODIFIED Requirements

### Requirement: Model folder layout
The loader SHALL read `app.yaml` at the model root, one folder `features/<name>/` per feature listed in the
manifest holding `<name>.app.yaml` and optionally `<name>.ui.yaml`, `infra/datasources.yaml`, and optionally
`infra/identity.yaml`, `infra/notifications.yaml` and `infra/connectors.yaml`. A listed feature without its folder or
app file MUST be an error. An unlisted feature folder or a stray file in a feature folder MUST be a warning.

#### Scenario: Pilot model loads
- **GIVEN** `samples/backoffice` with `app.yaml` listing `catalogue` and `customers`, their feature files, `infra/datasources.yaml`, `infra/identity.yaml`, `infra/notifications.yaml` and `infra/connectors.yaml`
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

### Requirement: Connector binding file validated
When `infra/connectors.yaml` exists the loader SHALL validate it against `schemas/connectors.schema.json`, with
positions in that file. A model without the file MUST load as before.

#### Scenario: Misspelt binding key
- **GIVEN** `infra/connectors.yaml` with a binding `{ adaptor: FakeTaxRegistry }`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `adaptor` in `infra/connectors.yaml` that lists `adapter`, `settings` and `timeout`

#### Scenario: Top-level key misspelt
- **GIVEN** `infra/connectors.yaml` with `binding:` instead of `bindings:`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `binding` that lists `bindings`
