# Spec Delta

## MODIFIED Requirements

### Requirement: UI file keywords
A UI file SHALL be a mapping with the optional keys `pages`, `navigation` and `actions`. A page SHALL declare
`template` (`list` or `detail`) and MAY declare `grid` (`query`, `columns`, `userFilters`) or `form` (`entity`,
`sections`, each section with `title` and `fields`). An `actions` entry SHALL be keyed by a command name and MAY declare
`intent` (`primary`, `neutral` or `danger`), `confirm` and `hidden`. Any other key MUST be a schema error at that key
listing the allowed keys.

#### Scenario: Catalogue overrides load
- **GIVEN** a catalogue UI file with page `ProductList` (template `list`, grid on `AllProducts` with columns and userFilters), page `ProductDetail` (template `detail`, form on `Product` with two sections), one navigation group and the hints `PublishProduct: { intent: primary }` and `DiscontinueProduct: { intent: danger, confirm: true }`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: Views not supported yet
- **GIVEN** page `ProductList` that declares `views: { Drafts: { where: { status: Draft } } }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `views` listing the allowed keys template, grid and form

#### Scenario: Action hints not supported yet
- **GIVEN** an action hint with a key this change does not build, `PublishProduct: { intent: primary, placement: header }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `placement` listing the allowed keys intent, confirm and hidden

#### Scenario: Unknown intent
- **GIVEN** an action hint `PublishProduct: { intent: loud }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `loud` listing primary, neutral and danger

#### Scenario: Unknown template
- **GIVEN** a page with `template: kanban`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `kanban` listing the templates list and detail

## ADDED Requirements

### Requirement: Action hints name commands of the feature
Each `actions` key MUST name a command declared in the same feature's application file, including an explicit standard
command. A name that is no command of the feature MUST be an error at the key with a did-you-mean hint.

#### Scenario: Misspelt command
- **GIVEN** an action hint `PublishProdct: { intent: primary }` in the catalogue UI file
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `PublishProdct` asking "did you mean 'PublishProduct'?"

#### Scenario: Hint on an explicit delete
- **GIVEN** a command `DeleteOrder` with `kind: delete` and the hint `DeleteOrder: { intent: danger, confirm: true }` in the orders UI file
- **WHEN** the model is loaded
- **THEN** loading succeeds
