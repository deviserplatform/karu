## ADDED Requirements

### Requirement: UI overrides beside the application model
Building SHALL also produce the UI overrides of every feature (its pages and navigation, with every name resolved
to the application element it names) as a structure separate from the application metamodel. No application
metamodel type MAY reference a UI override type. A feature without a UI file MUST have no override pages and no
declared navigation.

#### Scenario: Sample overrides built
- **GIVEN** the pilot model with `catalogue.ui.yaml`
- **WHEN** the metamodel is built
- **THEN** the catalogue overrides hold page `ProductList` on query `Catalogue.AllProducts` and page `ProductDetail` on entity `Catalogue.Product`, and one navigation group `Catalogue` with three items

#### Scenario: Application model does not reference the UI
- **WHEN** the backend tests inspect the public types of the application metamodel
- **THEN** no property, constructor parameter or method of them uses a UI override type

#### Scenario: No UI file
- **GIVEN** a model whose features have no UI files
- **WHEN** the metamodel is built
- **THEN** the UI overrides are empty and the application metamodel holds the same entities, fields and queries as before this change
