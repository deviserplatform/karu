# Spec Delta

## MODIFIED Requirements

### Requirement: Model folder layout
The loader SHALL read `app.yaml` at the model root, one folder `features/<name>/` per feature listed in the
manifest holding `<name>.app.yaml` and optionally `<name>.ui.yaml`, `infra/datasources.yaml`, and optionally
`infra/identity.yaml`. A listed feature without its folder or app file MUST be an error. An unlisted feature folder or a
stray file in a feature folder MUST be a warning.

#### Scenario: Pilot model loads
- **GIVEN** `samples/backoffice` with `app.yaml` listing `catalogue`, `features/catalogue/catalogue.app.yaml`, `features/catalogue/catalogue.ui.yaml`, `infra/datasources.yaml` and `infra/identity.yaml`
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

### Requirement: Schema validation with positions
Each file MUST be validated against the JSON Schema for its kind (manifest, application, UI, datasources, identity).
Each schema error SHALL be reported at the line and column of the offending key or value, with a message that names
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

#### Scenario: Unknown key in the identity file
- **GIVEN** a dev user `{ name: sales.dev, roles: [Sales], password: x }` in `infra/identity.yaml`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `password` listing the allowed keys name and roles

### Requirement: Field declarations
A field SHALL declare either `type` (string, int, decimal, bool, date, datetime, enum) or `ref` (an entity
reference), and MUST NOT declare both or neither. A typed field MAY declare `required`, `unique`, `min`, `max`,
and for enum `values` and `default`, which MUST be one of the values. Decimal fields MAY declare `precision` (1 to 28,
default 15) and `scale` (0 to precision, default 2); other types MUST NOT declare them. `default` MUST NOT be declared
on other types yet.

#### Scenario: Decimal with precision and scale
- **GIVEN** `price: { type: decimal, required: true, min: 0, precision: 12, scale: 2 }`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Scale on a non-decimal field
- **GIVEN** `warrantyMonths: { type: int, scale: 2 }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `scale` saying it applies to decimal fields only

#### Scenario: Enum without values
- **GIVEN** `category: { type: enum }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `category` saying an enum field needs `values`

#### Scenario: Neither type nor ref
- **GIVEN** `brand: { required: true }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `brand` saying a field declares either `type` or `ref`

#### Scenario: Enum default
- **GIVEN** `status: { type: enum, values: [Draft, Active], default: Draft }`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Default not a value
- **GIVEN** `status: { type: enum, values: [Draft, Active], default: Live }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Live` listing Draft and Active

#### Scenario: Default on another type
- **GIVEN** `warrantyMonths: { type: int, default: 12 }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `default` saying it applies to enum fields only for now
