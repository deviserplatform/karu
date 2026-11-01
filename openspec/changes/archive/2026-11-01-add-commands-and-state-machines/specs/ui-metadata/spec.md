# Spec Delta

## MODIFIED Requirements

### Requirement: Form page content
A form page SHALL contain every field except `id`, `deletedAt` and state fields, with its type, label, `required`, `min`
and `max` mapped to `minLength`/`maxLength` for strings and to `min`/`max` for numbers, `scale` for decimals, enum values
with labels, and for a reference type `ref` with `lookup`, the target's lookup endpoint. Fields SHALL be grouped in
`sections` and listed in section order; without declared sections there is one untitled section in declaration order.

#### Scenario: Product form fields
- **WHEN** metadata is requested for the pilot model
- **THEN** in `ProductCreate` field `sku` has `required: true`, `maxLength: 32`; field `price` has type `decimal`, `min: "0"`, `scale: 2`; field `category` has type `ref`, `required: true` and `lookup: "/api/lookup/catalogue/Category"`; and there is no field `status`

#### Scenario: Default single section
- **WHEN** metadata is requested for the pilot model
- **THEN** `BrandCreate` has one section with no title holding the field `name`

### Requirement: Sections with a final untitled section
A detail page's declared sections SHALL keep their order and titles. Section titles have key
`<feature>.pages.<Page>.sections.<n>`, counting from 1. Fields that no section names SHALL follow in one final
untitled section in declaration order. The entity's create page MUST use the same sections without state fields, and
MUST drop a section left with no fields.

#### Scenario: Product detail sections
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductDetail` has sections `Identity` (sku, name, brand, category), `Pricing and warranty` (price, warrantyMonths) and an untitled section (status), and `ProductCreate` has only the sections `Identity` and `Pricing and warranty`

### Requirement: Effective UI command
`karu ui <folder>` SHALL print the effective UI as indented JSON, equal to the runtime's `GET /api/metadata` body
except `modelCommit`, which is empty. `--user <name>` SHALL print it for that dev user, and without it for a user with
every role. `karu ui <folder> <feature>` SHALL print only that feature's pages and navigation. A model with errors MUST
print its diagnostics and exit 1; an unlisted feature or an unknown user MUST exit 2.

#### Scenario: Print the catalogue UI
- **WHEN** `karu ui samples/backoffice catalogue` runs
- **THEN** it exits 0 and prints JSON whose pages include `ProductList` with `isDefault: false` and `BrandList` with `isDefault: true`

#### Scenario: Same as the runtime
- **GIVEN** the runtime serving the pilot model, with `warehouse.dev` signed in
- **WHEN** `karu ui samples/backoffice --user warehouse.dev` runs
- **THEN** its JSON equals the `GET /api/metadata` body of that session apart from `modelCommit`

#### Scenario: Unknown feature
- **WHEN** `karu ui samples/backoffice orders` runs
- **THEN** it prints an error naming `orders` and exits 2

#### Scenario: Unknown user
- **WHEN** `karu ui samples/backoffice --user boss.dev` runs
- **THEN** it prints an error naming `boss.dev` and the dev users, and exits 2

## ADDED Requirements

### Requirement: Metadata for the signed-in user
With access checks on, metadata SHALL be computed for the caller's roles. A page whose entity the caller may not read
MUST be left out of `pages` and navigation, and a group left empty MUST be dropped. The `<Entity>Create` page and the
`create` action MUST appear only with create permission. The start route SHALL be the first remaining item's route.

#### Scenario: Warehouse metadata
- **GIVEN** the pilot model and a caller with role Warehouse, who may read products but not brands or categories
- **WHEN** the caller requests `GET /api/metadata`
- **THEN** the pages are `ProductList` and `ProductDetail` only, navigation is the `Catalogue` group with the item `Products`, and `ProductList` has no `create` action

#### Scenario: Same metadata for the same roles
- **GIVEN** two sessions whose users hold the same roles
- **WHEN** both request metadata
- **THEN** the bodies are equal

### Requirement: Record actions in metadata
List and detail pages SHALL carry `recordActions`: the record actions of the page's entity that the caller's roles
allow, in the `_actions` order. Each has `name` (`update`, `delete` or a command name), `label`, and the hints `intent`,
`confirm` and `hidden` when given. A command with `input` carries `input` as form fields.

#### Scenario: Manager actions on products
- **GIVEN** the pilot model and a caller with roles Manager and Sales
- **WHEN** the caller requests metadata
- **THEN** `ProductDetail` has `recordActions` `update`, `PublishProduct` (label key `catalogue.commands.PublishProduct`, text `Publish product`, `intent: primary`) and `DiscontinueProduct` (`intent: danger`, `confirm: true`), and no `delete`

#### Scenario: Input fields
- **GIVEN** a command `CancelOrder` with `input: { reason: { type: string, required: true, max: 200 } }`
- **WHEN** metadata is requested by a caller allowed to run it
- **THEN** its record action has `input` with one field `reason`, `required: true` and `maxLength: 200`

#### Scenario: Labels of standard actions
- **WHEN** metadata is requested for a caller allowed to update and delete brands
- **THEN** `BrandDetail` has record actions `update` with label key `karu.actions.update` and text `Edit`, and `delete` with key `karu.actions.delete` and text `Delete`

### Requirement: State fields in metadata
A detail page SHALL mark each state field `readOnly: true`, and SHALL carry `stateField` (the field of the entity's first
state machine, with its values and labels in declaration order) so the renderer can draw progress.

#### Scenario: Product status
- **WHEN** metadata is requested for the pilot model
- **THEN** in `ProductDetail` field `status` has `readOnly: true`, and `stateField` is `status` with values Draft, Active and Discontinued in that order

#### Scenario: Entity without a state machine
- **WHEN** metadata is requested for the pilot model
- **THEN** `BrandDetail` has no `stateField` and no field with `readOnly`
