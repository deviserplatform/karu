# Spec Delta

## MODIFIED Requirements

### Requirement: Command declaration
A command SHALL declare `on`, an entity of its feature or `<Feature>.<Entity>`, and at least one of `transition`,
`sets` or `kind`. It MAY declare `availableWhen`, `input`, `field` and `rules` (rule contracts, see business-rules).
Command names MUST be PascalCase and unique with the feature's entity, query, contract and page names. `handler` and
`emits` MUST be unknown keys.

#### Scenario: Unknown entity
- **GIVEN** a command `PublishProduct` with `on: Prodct`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Prodct` asking "did you mean 'Product'?"

#### Scenario: Command that does nothing
- **GIVEN** a command `Touch` with only `on: Product`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Touch` saying a command declares `transition`, `sets` or `kind`

#### Scenario: Handler not supported yet
- **GIVEN** a command that declares `handler: CreateShipment`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `handler` listing the allowed command keys

#### Scenario: Command named like an entity
- **GIVEN** an entity `Product` and a command `Product` in the same feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the command name saying `Product` is already an entity in this feature

## ADDED Requirements

### Requirement: Rules key on commands
A command's `rules` SHALL be a list of rule contract names, and a command with only `rules` and `on` still declares
nothing to do. `rules` alone MUST NOT satisfy the "transition, sets or kind" requirement.

#### Scenario: Rules accepted on a command
- **GIVEN** `DecideProduct: { on: Product, sets: { decidedAt: $now }, rules: [ProductIsComplete] }` and a rule `ProductIsComplete` on Product
- **WHEN** the model is loaded
- **THEN** loading succeeds and the command's rules hold `Catalogue.ProductIsComplete`

#### Scenario: Rules only
- **GIVEN** a command `{ on: Product, rules: [ProductIsComplete] }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the command name saying a command declares `transition`, `sets` or `kind`
