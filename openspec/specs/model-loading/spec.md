# model-loading Specification

## Purpose
Reads an application's YAML model folder (manifest, feature files, infrastructure files), validates it as a
whole and reports every problem with file, line and column, so a broken model fails at load and never at
runtime.

## Requirements

### Requirement: Model folder layout
The loader SHALL read `app.yaml`, one folder `features/<name>/` per listed feature holding `<name>.app.yaml`,
optionally `<name>.ui.yaml`, `<name>.scenarios.yaml` and its `<File>.<dialect>.sql` query files, `infra/datasources.yaml`, and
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
- **THEN** loading succeeds with a warning that the file is ignored because it is not a recognised file for catalogue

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

#### Scenario: Optional scenario file
- **GIVEN** `features/catalogue/catalogue.scenarios.yaml` with a schema-valid scenarios list
- **WHEN** the model is loaded
- **THEN** the file is schema-checked, retains its source positions and produces no KARU604 warning

#### Scenario: Scenario file named for another feature
- **GIVEN** `features/catalogue/orders.scenarios.yaml`
- **WHEN** the model is loaded
- **THEN** it is ignored with KARU604 rather than treated as catalogue scenarios

#### Scenario: Scenario file is absent
- **GIVEN** a feature with no scenario file
- **WHEN** the model is loaded
- **THEN** it has no scenarios and no new diagnostic or migration snapshot content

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

### Requirement: Dialect limits checked at load
The loader MUST check field declarations against the limits of every dialect declared in
`infra/datasources.yaml`, because one model and one snapshot serve all of them. A decimal precision above 15
MUST be an error when SQLite is declared (SQLite stores decimals as REAL, exact only to 15 significant digits),
and above 28 when PostgreSQL is declared (the platform's decimal type holds 28 digits).

#### Scenario: Decimal precision too high for SQLite
- **GIVEN** `price: { type: decimal, precision: 18 }` and dialect `sqlite`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `18` saying SQLite supports decimal precision up to 15

#### Scenario: Precision allowed on PostgreSQL only
- **GIVEN** `price: { type: decimal, precision: 18 }` and only a `postgresql` data source declared
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Strictest declared dialect wins
- **GIVEN** `price: { type: decimal, precision: 18 }` and both a `sqlite` and a `postgresql` data source declared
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

### Requirement: Rename hint on fields
A typed or reference field MAY declare `renamedFrom: <oldName>`, a camelCase field name, to tell the migration
generator that the field was renamed. The hint MUST NOT name the field itself, another field declared in the same
entity, or the platform fields `id` and `deletedAt`, two fields of one entity MUST NOT give the same old name, and
command inputs MUST NOT declare it. These errors use code KARU313. A valid hint is kept in the metamodel and
changes nothing else at runtime.

#### Scenario: Rename hint loads
- **GIVEN** Product declares `warrantyPeriod: { type: int, required: true, renamedFrom: warrantyMonths }` and no field `warrantyMonths`
- **WHEN** the model is loaded
- **THEN** loading succeeds and the metamodel field `warrantyPeriod` has the rename hint `warrantyMonths`

#### Scenario: Hint on a reference field
- **GIVEN** Product declares `maker: { ref: Brand, required: true, renamedFrom: brand }` and no field `brand`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Hint names a declared field
- **GIVEN** Product declares `name: { type: string }` and `title: { type: string, renamedFrom: name }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU313 at `name` in the `renamedFrom` value, saying `name` is still declared in Product

#### Scenario: Hint names the field itself
- **GIVEN** `sku: { type: string, renamedFrom: sku }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU313 at the `renamedFrom` value, saying a field cannot be renamed from itself

#### Scenario: Hint names a platform field
- **GIVEN** `removedOn: { type: datetime, renamedFrom: deletedAt }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU313 at the `renamedFrom` value, saying `deletedAt` is a platform field

#### Scenario: Two hints with the same old name
- **GIVEN** Product declares `a: { type: string, renamedFrom: old }` and `b: { type: string, renamedFrom: old }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU313 at the second `renamedFrom` value, naming field `a`

#### Scenario: Hint not camelCase
- **GIVEN** `title: { type: string, renamedFrom: Old_Name }`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at the `renamedFrom` value

#### Scenario: Hint on a command input
- **GIVEN** a command input `reason: { type: string, renamedFrom: note }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU313 at `renamedFrom`, saying it cannot be used on command inputs

#### Scenario: Entity rename hint not supported
- **GIVEN** an entity declaring `renamedFrom: Item` beside its `fields`, while business-table rename generation is unsupported
- **WHEN** the model is loaded and a migration is requested against an old Item table snapshot
- **THEN** the registry hint loads, but the generator still refuses the removed/table-renamed entity and writes no migration

### Requirement: Registry-only rename hints
An entity or approval definition SHALL accept renamedFrom naming its old same-feature PascalCase name, or a qualified old feature/name for registry identity only. It MUST NOT name itself, another current declaration, or an old name claimed by another declaration of that registry kind. The hint MUST NOT rename business tables, change storage-name derivation or make unsupported entity migrations legal.

#### Scenario: Approval rename loads
- **GIVEN** ProductApproval declares renamedFrom ItemApproval and ItemApproval is not declared
- **WHEN** the model loads
- **THEN** it retains the resolved old qualified registry name without changing any business storage name

#### Scenario: Ambiguous hints rejected
- **GIVEN** two approval definitions claim the same old qualified name, or a hint claims another current definition
- **WHEN** the model loads
- **THEN** it reports a positioned error at the conflicting hint

#### Scenario: Registry hint does not affect application drift
- **GIVEN** a model with compatible business tables and only a registry hint added or removed
- **WHEN** its application snapshot is compared
- **THEN** the hint alone produces no application schema drift or generated DDL

### Requirement: Notification binding file validated
When `infra/notifications.yaml` exists the loader SHALL validate it against `schemas/notifications.schema.json`, with
positions in that file. A model without the file MUST load as before.

#### Scenario: Misspelt key
- **GIVEN** `infra/notifications.yaml` with `default: { channels: [inApp] }`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `default` in `infra/notifications.yaml` that lists `channels` and `defaults`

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

### Requirement: Job binding file validated
When `infra/jobs.yaml` exists the loader SHALL validate it against `schemas/jobs.schema.json`, with positions in that
file. A model without the file MUST load as before.

#### Scenario: Top-level key misspelt
- **GIVEN** `infra/jobs.yaml` with `job:` instead of `jobs:`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `job` that lists `jobs` and `contracts`

### Requirement: Optional theme resource in model layout
The loader SHALL accept the optional manifest theme keyword and check its selected `themes/<name>/theme.css` resource under the model-themes rules. It SHALL keep schemaVersion 1 and perform the schema-version check before theme I/O. Without theme selection, existing models SHALL load unchanged; theme resources MUST remain outside application entity, query and migration definitions.

#### Scenario: Existing model without theme
- **GIVEN** a valid version-1 model with no theme key
- **WHEN** the model is loaded and built
- **THEN** its existing entities, queries, migrations and UI defaults are unchanged and no theme file is required

#### Scenario: Version error still comes first
- **GIVEN** schemaVersion 2 and a missing or invalid selected theme
- **WHEN** the model is loaded
- **THEN** it produces exactly the existing unsupported-version error and performs no theme file reads

### Requirement: Theme checks shared by CLI and runtime
Both model validation and runtime startup SHALL apply the same selected-theme syntax and safe-path checks. A valid theme SHALL not produce a stray-file warning. A rejected theme MUST prevent a partial valid build, with diagnostics following existing sorting and relative-path conventions.

#### Scenario: Same invalid declaration
- **GIVEN** an invalid selected theme
- **WHEN** the CLI validates the model and the runtime attempts startup
- **THEN** both report the same positioned theme error, the CLI exits 1, and runtime startup exits 2

#### Scenario: Sample theme loads cleanly
- **GIVEN** the sample's theme backoffice, valid CSS, existing SQL files and feature UI files with group icons
- **WHEN** the sample is loaded
- **THEN** loading succeeds without errors or warnings and database model content remains unchanged

### Requirement: Named field types
A feature application file MAY declare `types:`. Each entry is a PascalCase name with a built-in `type` and that type's constraints: `min`, `max`, `values`, `precision`, `scale`, and `default` for enums. A type MUST NOT declare a reference, a value object, another type or a per-field key (`required`, `unique`, `renamedFrom`, `computed`, `stored`, `requiredWhen`, `readonlyWhen`). The constraint rules of a long-form field SHALL apply to the type and be reported at the type.

#### Scenario: A broken type
- **GIVEN** the type `Money: { type: decimal, precision: 4, scale: 5, min: 0 }` used by several fields
- **WHEN** the model is loaded
- **THEN** loading fails with exactly one error, KARU303 at the type `Money`

### Requirement: Type names do not clash
Within a feature, a type MUST NOT have the name of an entity or value object (KARU331).

#### Scenario: A type with an entity's name
- **GIVEN** a feature with the entity `Order` and the type `Order`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU331 at the type `Order`

### Requirement: Using a named type
A field MAY use a type with `type: <Name>` or `type: <Feature>.<Name>`. It then has every constraint of the type and MAY add per-field keys, narrow `min` or `max`, and choose another enum `default`. Declaring `values`, `precision` or `scale` at such a field, or a `min` below or a `max` above the type's, MUST be an error at that key (KARU330).

#### Scenario: A money type
- **GIVEN** `types: { Money: { type: decimal, precision: 12, scale: 2, min: 0 } }` and the field `total: { type: Money, required: true }`
- **WHEN** the model is loaded
- **THEN** loading succeeds and `total` is a required decimal with precision 12, scale 2 and minimum 0

#### Scenario: An enum type from another feature
- **GIVEN** the tax feature declares `TaxClass: { type: enum, values: [Standard, Reduced, Special], default: Standard }` and the sales field `taxClass: { type: Tax.TaxClass }`
- **WHEN** the model is loaded
- **THEN** loading succeeds and `taxClass` is an enum with those values and default

#### Scenario: Narrowing a bound
- **GIVEN** the type `Money` with `min: 0` and the field `price: { type: Money, min: 0.01 }`
- **WHEN** the model is loaded
- **THEN** loading succeeds and `price` has minimum 0.01

#### Scenario: Widening a bound
- **GIVEN** the type `Quantity: { type: int, min: 1, max: 1000 }` and the field `quantity: { type: Quantity, max: 5000 }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU330 at `max`, saying a field may only narrow the type's maximum of 1000

#### Scenario: Changing a fixed key
- **GIVEN** the type `Money` and the field `total: { type: Money, scale: 4 }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU330 at `scale`, saying the type `Money` fixes it

### Requirement: Short field syntax
A field, command input or value-object part MAY be written as a single name, `Name` or `Name?`. A built-in name (`string`, `int`, `decimal`, `bool`, `date`, `datetime`) SHALL mean `{ type: <name> }`. A type SHALL mean `{ type: <Name> }`, an entity `{ ref: <Name> }` and a value object `{ value: <Name> }`. A short field SHALL be required. A trailing `?` SHALL make it optional. The long form keeps its default `required: false`.

#### Scenario: Short reference and value fields
- **GIVEN** the sales fields `customer: Customers.Customer`, `shipping: Customers.Address` and `order: Order?`
- **WHEN** the model is loaded
- **THEN** `customer` is a required reference to `Customers.Customer`, `shipping` a required value field of `Customers.Address`, and `order` an optional reference to `Sales.Order`

#### Scenario: Short scalar
- **GIVEN** `placedAt: datetime`
- **WHEN** the model is loaded
- **THEN** `placedAt` is a required datetime field

### Requirement: Short field names resolve
Short field names SHALL resolve as references do: in the field's own feature, or as `Feature.Name`. A value-object part MUST name a built-in type or a type. A name that matches nothing MUST be an error at the name (KARU329), reported once.

#### Scenario: Unknown name
- **GIVEN** `total: Mony` in a feature that declares the type `Money`
- **WHEN** the model is loaded
- **THEN** loading fails with exactly one error, KARU329 at `Mony`, suggesting `Money`

### Requirement: Short and typed fields equal the long form
Short and typed fields SHALL expand to the long form before every other model rule, so the metamodel and the migration snapshot equal those of the long form. Existing long-form models MUST load with the same meaning.

#### Scenario: Same snapshot as the long form
- **GIVEN** a model written with short and typed fields, and the same model written in long form
- **WHEN** both are loaded and their migration snapshots are built
- **THEN** the metamodels and the snapshots are equal

#### Scenario: Existing models unchanged
- **GIVEN** `samples/backoffice`, written in long form
- **WHEN** it is loaded and `karu migrations check` runs
- **THEN** loading succeeds and the check reports no changes

### Requirement: Application-wide types
`app.yaml` MAY declare `types:` with the same entries as a feature's `types:`. A field in any feature SHALL resolve a bare type name to the feature's own type, else to the application type. A feature type, entity or value object MUST NOT have the name of an application type (KARU331 at the feature's declaration). A type of a feature is still referenced as `Feature.Name`.

#### Scenario: Money for every feature
- **GIVEN** `app.yaml` with `types: { Money: { type: decimal, precision: 12, scale: 2, min: 0 } }` and the sales field `total: Money`
- **WHEN** the model is loaded
- **THEN** loading succeeds and `total` is a required decimal with precision 12, scale 2 and minimum 0

#### Scenario: A clash with an application type
- **GIVEN** the application type `Money` and a catalogue type `Money`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU331 at the catalogue type `Money`

### Requirement: Application-wide types in the generator
The source generator SHALL resolve application types when `app.yaml` is among its AdditionalFiles, and SHALL report KARUG002 naming `app.yaml` when a used type is missing.

#### Scenario: Missing app.yaml
- **GIVEN** a sales file with `total: Money`, where `Money` is an application type, and AdditionalFiles without `app.yaml`
- **WHEN** the generator runs
- **THEN** it reports KARUG002 at `Money`, saying to include `app.yaml` as AdditionalFiles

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
