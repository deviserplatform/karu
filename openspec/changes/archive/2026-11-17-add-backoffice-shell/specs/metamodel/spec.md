# Metamodel delta

## MODIFIED Requirements

### Requirement: UI overrides beside the application model
Building SHALL also produce the UI overrides of every feature (its pages and navigation, with every name resolved
to the application element it names) as a structure separate from the application metamodel. No application
metamodel type MAY reference a UI override type. A feature without a UI file MUST have no override pages and no
declared navigation.

#### Scenario: Sample overrides built
- **GIVEN** the pilot model with catalogue.ui.yaml and its navigation icon package
- **WHEN** the metamodel is built
- **THEN** the catalogue overrides hold page `ProductList` on query `Catalogue.AllProducts` with the views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts`, page `ProductDetail` on entity `Catalogue.Product`, and one navigation group `Catalogue` with seven items and icon package

#### Scenario: Application model does not reference the UI
- **WHEN** the backend tests inspect the public types of the application metamodel
- **THEN** no property, constructor parameter or method of them uses a UI override type

#### Scenario: No UI file
- **GIVEN** a model whose features have no UI files
- **WHEN** the metamodel is built
- **THEN** the UI overrides are empty and the application metamodel holds the same entities, fields and queries as before this change

## ADDED Requirements

### Requirement: Optional icon in UI navigation structures
Each UI override navigation group SHALL retain its optional icon name independently of its label and items. Omission SHALL preserve existing construction and default behaviour. The application metamodel MUST NOT acquire icon, theme stylesheet or other presentation references.

#### Scenario: Group with and without icon
- **GIVEN** valid UI groups with icon package and no icon respectively
- **WHEN** the model is built
- **THEN** the first override retains package and the second retains no icon, while their items resolve normally

#### Scenario: Application boundary remains intact
- **GIVEN** a manifest theme and icon-bearing UI groups
- **WHEN** application metamodel types and the built model are inspected
- **THEN** no application type references UI icon structures or selected theme resources
