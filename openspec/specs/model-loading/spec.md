# model-loading Specification

## Purpose
Reads an application's YAML model folder (manifest, feature files, infrastructure files), validates it as a
whole and reports every problem with file, line and column, so a broken model fails at load and never at
runtime.

## Requirements

### Requirement: Model folder layout
The loader SHALL read `app.yaml` at the model root, one folder `features/<name>/` per feature listed in the
manifest holding `<name>.app.yaml`, and `infra/datasources.yaml`. A listed feature without its folder or app
file MUST be an error. An unlisted feature folder or a stray file in a feature folder MUST be a warning.

#### Scenario: Pilot model loads
- **GIVEN** `samples/backoffice` with `app.yaml` listing `catalogue`, `features/catalogue/catalogue.app.yaml` and `infra/datasources.yaml`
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

### Requirement: UI model files not yet supported
The loader MUST reject any `*.ui.yaml` file in a feature folder with an error stating that UI overrides are not
supported yet, because this release computes the UI from the application model only.

#### Scenario: UI file present
- **GIVEN** a file `features/catalogue/catalogue.ui.yaml`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at line 1 of that file saying UI overrides are not supported yet

### Requirement: Schema version checked first
`app.yaml` MUST contain `schemaVersion` as the integer `1`. The loader SHALL check it before any other rule
and, when it is missing, not an integer, or unsupported, MUST stop with exactly one error.

#### Scenario: Missing schema version
- **GIVEN** an `app.yaml` without `schemaVersion`
- **WHEN** the model is loaded
- **THEN** loading fails with exactly one error, located in `app.yaml`, that names `schemaVersion`

#### Scenario: Quoted schema version
- **GIVEN** `schemaVersion: "1"`
- **WHEN** the model is loaded
- **THEN** loading fails with one error telling the author to write the number 1 without quotes

#### Scenario: Unsupported schema version
- **GIVEN** `schemaVersion: 2`
- **WHEN** the model is loaded
- **THEN** loading fails with one error saying this platform reads version 1, and feature files are not checked

### Requirement: YAML syntax and safety
The loader SHALL parse YAML 1.2 core-schema scalars (`yes` and `on` are text). It MUST report syntax errors,
tab indentation and duplicate keys as errors with their position, and MUST reject anchors, aliases and merge
keys.

#### Scenario: Duplicate key
- **GIVEN** a field `sku` declared twice in the same entity
- **WHEN** the model is loaded
- **THEN** loading fails with a duplicate-key error at the line and column of the second `sku`

#### Scenario: Anchor used
- **GIVEN** a feature file that uses `&base` and `*base`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the anchor saying anchors and aliases are not allowed

### Requirement: Schema validation with positions
Each file MUST be validated against the JSON Schema for its kind (manifest, application, datasources). Each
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

### Requirement: Field declarations
A field SHALL declare either `type` (string, int, decimal, bool, date, datetime, enum) or `ref` (an entity
reference), and MUST NOT declare both or neither. A typed field MAY declare `required`, `unique`, `min`, `max`,
and for enum `values`. Decimal fields MAY declare `precision` (1 to 28, default 15) and `scale` (0 to precision,
default 2); other types MUST NOT declare them.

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

### Requirement: Names and uniqueness
Feature folders MUST be lowercase; entity and enum value names MUST be PascalCase; field names MUST be
camelCase. A field MUST NOT be named `id`. Entity names MUST be unique within a feature, and field names
unique within an entity.

#### Scenario: Field named id
- **GIVEN** an entity declaring a field `id`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `id` saying the platform provides the id field

#### Scenario: PascalCase field name
- **GIVEN** a field named `WarrantyMonths`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `WarrantyMonths` saying field names are camelCase

### Requirement: Datasource declaration
`infra/datasources.yaml` SHALL declare exactly one data source `default` with `dialect: sqlite` and a database
`file` path relative to the model root. Any other dialect MUST be an error saying only sqlite is supported.

#### Scenario: Unsupported dialect
- **GIVEN** `default: { dialect: postgresql, connection: "Host=db" }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `postgresql` saying only sqlite is supported

#### Scenario: Datasource file missing
- **GIVEN** a model folder without `infra/datasources.yaml`
- **WHEN** the model is loaded
- **THEN** loading fails with an error naming `infra/datasources.yaml`

### Requirement: Dialect limits checked at load
The loader MUST check field declarations against the active dialect's limits. For SQLite, a decimal precision
above 15 MUST be an error, because SQLite stores decimals as REAL, which is exact only to 15 significant
digits.

#### Scenario: Decimal precision too high for SQLite
- **GIVEN** `price: { type: decimal, precision: 18 }` and dialect `sqlite`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `18` saying SQLite supports decimal precision up to 15

### Requirement: Diagnostic format and validate command
Every diagnostic SHALL be printed as `<file>:<line>:<col>: <error|warning> <CODE>: <message>` with the path
relative to the model root. `karu validate <folder>` MUST print all diagnostics, then exit 0 when there are no
errors, 1 when there are errors and 2 on a usage error.

#### Scenario: Valid model
- **GIVEN** the pilot model `samples/backoffice`
- **WHEN** `karu validate samples/backoffice` runs
- **THEN** it prints `model is valid` and exits 0

#### Scenario: Invalid model
- **GIVEN** a model with one unknown field key
- **WHEN** `karu validate` runs on it
- **THEN** it prints one line in the diagnostic format, a summary `1 error(s), 0 warning(s)`, and exits 1

#### Scenario: Missing folder argument
- **WHEN** `karu validate` runs without a folder
- **THEN** it prints usage and exits 2

### Requirement: Editor schemas are the validator's schemas
The JSON Schemas used by the validator SHALL be the files shipped for editors under `schemas/`, and they MUST
use only keywords that both the validator and the VS Code YAML extension enforce (no `const`,
`if`/`then`/`else`, `propertyNames`, `dependencies` or `dependentRequired`).

#### Scenario: Forbidden keyword added
- **GIVEN** a schema file under `schemas/` that contains `const`
- **WHEN** the backend tests run
- **THEN** a test fails naming the file and the keyword
