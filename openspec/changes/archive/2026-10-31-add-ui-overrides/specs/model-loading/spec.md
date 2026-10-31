## MODIFIED Requirements

### Requirement: Model folder layout
The loader SHALL read `app.yaml` at the model root, one folder `features/<name>/` per feature listed in the
manifest holding `<name>.app.yaml` and optionally `<name>.ui.yaml`, and `infra/datasources.yaml`. A listed feature
without its folder or app file MUST be an error. An unlisted feature folder or a stray file in a feature folder MUST
be a warning.

#### Scenario: Pilot model loads
- **GIVEN** `samples/backoffice` with `app.yaml` listing `catalogue`, `features/catalogue/catalogue.app.yaml`, `features/catalogue/catalogue.ui.yaml` and `infra/datasources.yaml`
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

### Requirement: Schema validation with positions
Each file MUST be validated against the JSON Schema for its kind (manifest, application, UI, datasources). Each
schema error SHALL be reported at the line and column of the offending key or value, with a message that names
the element path and the allowed keys or values.

#### Scenario: Unknown field key
- **GIVEN** field `sku: { type: string, maxLength: 32 }` in entity `Product`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the `maxLength` key that lists the allowed field keys

#### Scenario: Unknown field type
- **GIVEN** field `price: { type: money }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `money` listing the allowed types string, int, decimal, bool, date, datetime and enum

#### Scenario: Unknown key in a UI file
- **GIVEN** a section `{ title: Identity, fields: [sku], visibleWhen: { status: Draft } }` in `catalogue.ui.yaml`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `visibleWhen` in `features/catalogue/catalogue.ui.yaml` listing the allowed keys title and fields

## REMOVED Requirements

### Requirement: UI model files not yet supported
**Reason**: UI overrides are built in this change; `<feature>.ui.yaml` is now part of the folder layout (capability `ui-overrides`).
**Migration**: None needed. A model that held no UI file loads as before. Diagnostic code KARU605 is retired and not reused.
