# Spec Delta

## MODIFIED Requirements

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

## ADDED Requirements

### Requirement: Handler-only custom commands
A custom command with a `handler` and neither `transition` nor `sets` SHALL load and run: its input is validated, its
availability and rules are checked, and the handler's changes are written. Its `_actions` entry follows the same role
and `availableWhen` rules as any custom command.

#### Scenario: Receive stock
- **GIVEN** `ReceiveStock: { on: StockItem, input: { quantity: { type: int, required: true, min: 1 } }, handler: ApplyStockMovement }`
- **WHEN** a permitted caller runs it with `{ "quantity": 5 }` on a stock item with onHand 10, and the handler adds the quantity
- **THEN** the response is 200 with onHand 15
