# commands Specification

## Purpose
State machines and commands in the application model (ADR-0023): which moves a state field allows, the commands
that make them, when a command or a plain update is available, and how the server runs and enforces them.

## Requirements

### Requirement: State machine declaration
A feature's `stateMachines` SHALL map `Entity.field` to the allowed moves: each state maps to a non-empty list of
next states. The field MUST be an enum field of an entity in the same feature, every state and next state MUST be one
of its values, and the field MUST declare a `default`, the state of a new record.

#### Scenario: Product lifecycle loads
- **GIVEN** `Product.status` with values Draft, Active, Discontinued, `default: Draft`, and `stateMachines: { Product.status: { Draft: [Active], Active: [Discontinued] } }` with commands for both moves
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: Unknown state
- **GIVEN** `Product.status: { Draft: [Live] }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Live` listing Draft, Active and Discontinued

#### Scenario: State field without default
- **GIVEN** a state machine on `Product.status` whose field declares no `default`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Product.status` saying a state field needs a `default`

#### Scenario: Not an enum field
- **GIVEN** `stateMachines: { Product.name: { Draft: [Active] } }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Product.name` saying a state machine needs an enum field

### Requirement: Command declaration
A command SHALL declare `on`, an entity of its feature or `<Feature>.<Entity>`, and at least one of `transition`,
`sets`, `handler` or `kind`. It MAY declare `availableWhen`, `input`, `field`, `rules` (rule contracts, see
business-rules), `handler` (see command-handlers) and `emits` (see domain-events). Command names MUST be PascalCase
and unique with the feature's entity, query, contract, event and page names.

#### Scenario: Unknown entity
- **GIVEN** a command `PublishProduct` with `on: Prodct`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Prodct` asking "did you mean 'Product'?"

#### Scenario: Command that does nothing
- **GIVEN** a command `Touch` with only `on: Product` and `emits: ProductTouched`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Touch` saying a command declares `transition`, `sets`, `handler` or `kind`

#### Scenario: Handler not supported yet
- **GIVEN** a command that declares `uses: [ShippingCarrier]`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `uses` listing the allowed command keys, `handler` and `emits` among them

#### Scenario: Command named like an entity
- **GIVEN** an entity `Product` and a command `Product` in the same feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the command name saying `Product` is already an entity in this feature

### Requirement: Transitions match the state machine
A command's `transition` SHALL name a state field of its entity: the only one, or the one named by `field` when the
entity has several. Every `from` to `to` pair MUST be an allowed move, and every allowed move MUST have at least one
command whose transition makes it.

#### Scenario: Move not allowed
- **GIVEN** the Product lifecycle and a command `ReviveProduct` with `transition: { from: Discontinued, to: Active }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the transition saying Discontinued → Active is not an allowed move of `Product.status`

#### Scenario: Move without a command
- **GIVEN** the Product lifecycle with `Active: [Discontinued]` and no command from Active to Discontinued
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Discontinued` in the state machine saying no command makes the move Active → Discontinued

#### Scenario: Transition without a state machine
- **GIVEN** a command on `Brand` with a `transition`, and no state machine on Brand
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `transition` saying `Brand` has no state machine

#### Scenario: Several sources
- **GIVEN** `Order.status` with moves Draft → Cancelled and Submitted → Cancelled, and a command with `transition: { from: [Draft, Submitted], to: Cancelled }`
- **WHEN** the model is loaded
- **THEN** loading succeeds and the command covers both moves

### Requirement: Command input and sets
`input` SHALL declare fields with the entity field grammar. `sets` SHALL map declared fields of the entity, other than
state fields, to exactly one of `$input.<name>` (a declared input of the same type), `$now` (a date or datetime field)
or `$user` (a string field, only when `app.yaml` declares roles). Anything else MUST be an error.

#### Scenario: Valid sets
- **GIVEN** a command with `input: { reason: { type: string, required: true, max: 200 } }` and `sets: { decisionReason: $input.reason, decidedAt: $now }`, where `decisionReason` is a string and `decidedAt` a datetime
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Unknown token
- **GIVEN** `sets: { decidedAt: $today }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `$today` listing `$input.<name>`, `$now` and `$user`

#### Scenario: Undeclared input
- **GIVEN** `sets: { decisionReason: $input.reson }` and an input named `reason`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `$input.reson` asking "did you mean 'reason'?"

#### Scenario: Setting the state field
- **GIVEN** a command on Product with `sets: { status: $input.status }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `status` saying a state field changes only through `transition`

#### Scenario: Type mismatch
- **GIVEN** `sets: { price: $now }` where `price` is a decimal
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `$now` saying it sets date or datetime fields only

### Requirement: Explicit standard commands
A command with `kind` (`create`, `update` or `delete`) SHALL replace the built-in standard command of that kind for its
entity, keep the entity's permission entries, and MUST NOT declare `transition`, `input`, `sets` or a permissions
entry of its own. It MAY declare `handler` and `emits`. `availableWhen` MUST NOT be declared on `kind: create`. An
entity MUST have at most one per kind.

#### Scenario: Delete only for drafts
- **GIVEN** a command `DeleteOrder` with `on: Order`, `kind: delete` and `availableWhen: { status: Draft }`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Transition on a kind command
- **GIVEN** a command with `kind: update` and a `transition`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `transition` saying a standard command cannot change state

#### Scenario: Two delete commands
- **GIVEN** two commands with `kind: delete` on `Order`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the second command saying `Order` already has the delete command of the first

### Requirement: Command and record conditions
`availableWhen` on a command and `readonlyWhen` on an entity SHALL be ADR-0002 conditions on fields and reference
paths of the command's entity, checked at load like a query's `where`. `{ param: ... }` values MUST be an error.

#### Scenario: Misspelt path
- **GIVEN** `readonlyWhen: { stauts: Discontinued }` on Product
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `stauts` asking "did you mean 'status'?"

#### Scenario: Value of the wrong type
- **GIVEN** `availableWhen: { status: Live }` on a Product command
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Live` listing Draft, Active and Discontinued

### Requirement: State fields change only through commands
A state field SHALL be read-only to create and update: a body that contains it MUST get 422 with code `readOnly` on
that field saying it changes only through commands. A new record SHALL start at the field's `default`, and an update
SHALL keep the stored state.

#### Scenario: New product starts as Draft
- **WHEN** a client posts a valid product without `status`
- **THEN** the response is 201 with `status` `"Draft"`

#### Scenario: Status in a create body
- **WHEN** a client posts a product with `status` `"Active"`
- **THEN** the response is 422 with code `readOnly` on `status`, and nothing is inserted

#### Scenario: Update keeps the state
- **GIVEN** product 7 in state Active
- **WHEN** a client updates product 7 with all its other fields and no `status`
- **THEN** the response is 200 and `status` is still `"Active"`

### Requirement: Run a command
`POST /api/command/{feature}/{Command}/{id}` SHALL run the command on that live record. Its body MUST be a JSON object of
input values, and an empty body counts as `{}`. The input values, `sets` and the transition SHALL be applied in one
transaction, and the response SHALL be 200 with the stored record.

#### Scenario: Publish a product
- **GIVEN** an isolated command fixture without approvals, product 7 in state Draft, PublishProduct permitted to Manager and a caller with role Manager
- **WHEN** the caller sends `POST /api/command/catalogue/PublishProduct/7` with no body
- **THEN** the response is 200 with `status` `"Active"`, and a following read returns Active

#### Scenario: Sets from input
- **GIVEN** a Draft order 3 and a command `CancelOrder` with `transition: { from: [Draft, Submitted, Approved], to: Cancelled }`, `input: { reason: { type: string, required: true, max: 200 } }` and `sets: { decisionReason: $input.reason }`
- **WHEN** a permitted caller posts `{ "reason": "Customer called" }` to `/api/command/orders/CancelOrder/3`
- **THEN** the response is 200 with `status` `"Cancelled"` and `decisionReason` `"Customer called"`

#### Scenario: Unknown command or record
- **WHEN** a client posts to `/api/command/catalogue/PublishProdct/7`, or to `PublishProduct/999` where no product 999 is live
- **THEN** the response is 404 in the error shape, naming the command or the record

### Requirement: Command refusals
A command SHALL be refused, with nothing written, when the record's state is not one of its `from` states or its
`availableWhen` is false (409 `notAvailable`, naming the current state), or when its input breaks the field rules (422
with errors on the input fields). Unknown input keys MUST be 422 `unknownField`.

#### Scenario: Wrong state
- **GIVEN** an isolated command fixture without approvals, PublishProduct permitted to Manager, and product 7 in state Active
- **WHEN** a permitted caller posts `PublishProduct` for product 7
- **THEN** the response is 409 with code `notAvailable` whose message names state `Active`, and product 7 is unchanged

#### Scenario: Missing input
- **WHEN** a permitted caller posts `CancelOrder` for a Draft order with body `{}`
- **THEN** the response is 422 with `{ "field": "reason", "code": "required" }`, and the order is unchanged

#### Scenario: Condition false
- **GIVEN** a command `ArchiveProduct` with `sets: { archivedAt: $now }` and `availableWhen: { status: Discontinued }`, and product 7 in state Active
- **WHEN** a permitted caller posts `ArchiveProduct` for product 7
- **THEN** the response is 409 with code `notAvailable`

### Requirement: Read-only records
While an entity's `readonlyWhen` is true for a record, an update of it SHALL be refused with 409 `notAvailable` and
nothing written. A delete and the commands of the record are not affected by `readonlyWhen`.

#### Scenario: Discontinued product
- **GIVEN** Product with `readonlyWhen: { status: Discontinued }` and product 7 in state Discontinued
- **WHEN** a permitted caller sends a valid `PUT /api/data/catalogue/Product/7`
- **THEN** the response is 409 with code `notAvailable`, and product 7 is unchanged

### Requirement: Per-record actions
Every record and list row returned by the data, record, list-page, create, update and command endpoints SHALL carry
`_actions`, the actions the caller may run on it now: `update`, `delete`, then command names in declaration order.
A System-only command MUST never be listed for a user caller. An action is listed only when the role, the `from` states, `availableWhen` and `readonlyWhen` (for update) allow it.

#### Scenario: Draft product for a manager
- **GIVEN** product 7 in state Draft, the catalogue permissions of the pilot model, and a caller with roles Manager and Sales
- **WHEN** the caller reads product 7
- **THEN** its `_actions` is `["update"]`; System-only PublishProduct is absent

#### Scenario: Read-only product for an admin
- **GIVEN** Product with `readonlyWhen: { status: Discontinued }`, product 8 in state Discontinued, and a caller with roles Admin and Manager
- **WHEN** the caller lists the Products list page
- **THEN** the row of product 8 has `_actions` `["delete"]`

#### Scenario: Read-only caller
- **GIVEN** a caller with role Warehouse, who may only read products
- **WHEN** the caller lists products
- **THEN** every item has `_actions` `[]`

### Requirement: Same command results on every provider
Command availability, `availableWhen`, `readonlyWhen` and `_actions` SHALL give the same answers on every data source
provider, with ADR-0002 null and case rules. A value set by `$now` SHALL read back the same on every provider.

#### Scenario: Condition on a nullable text field
- **GIVEN** a command with `availableWhen: { field: note, op: startsWith, value: ok }`, and records whose `note` is `OK-1`, `Øk` and null
- **WHEN** their `_actions` are read on SQLite and on PostgreSQL
- **THEN** both list the command for `OK-1` only

### Requirement: Rules key on commands
A command's `rules` SHALL be a list of rule contract names, and a command with only `rules` and `on` still declares
nothing to do. `rules` alone MUST NOT satisfy the "transition, sets, handler or kind" requirement.

#### Scenario: Rules accepted on a command
- **GIVEN** `DecideProduct: { on: Product, sets: { decidedAt: $now }, rules: [ProductIsComplete] }` and a rule `ProductIsComplete` on Product
- **WHEN** the model is loaded
- **THEN** loading succeeds and the command's rules hold `Catalogue.ProductIsComplete`

#### Scenario: Rules only
- **GIVEN** a command `{ on: Product, rules: [ProductIsComplete] }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the command name saying a command declares `transition`, `sets`, `handler` or `kind`

### Requirement: Handler-only custom commands
A custom command with a `handler` and neither `transition` nor `sets` SHALL load and run: its input is validated, its
availability and rules are checked, and the handler's changes are written. Its `_actions` entry follows the same role
and `availableWhen` rules as any custom command.

#### Scenario: Receive stock
- **GIVEN** `ReceiveStock: { on: StockItem, input: { quantity: { type: int, required: true, min: 1 } }, handler: ApplyStockMovement }`
- **WHEN** a permitted caller runs it with `{ "quantity": 5 }` on a stock item with onHand 10, and the handler adds the quantity
- **THEN** the response is 200 with onHand 15
