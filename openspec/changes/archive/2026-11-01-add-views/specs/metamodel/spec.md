## MODIFIED Requirements

### Requirement: UI overrides beside the application model
Building SHALL also produce the UI overrides of every feature (its pages and navigation, with every name resolved
to the application element it names) as a structure separate from the application metamodel. No application
metamodel type MAY reference a UI override type. A feature without a UI file MUST have no override pages and no
declared navigation.

#### Scenario: Sample overrides built
- **GIVEN** the pilot model with `catalogue.ui.yaml`
- **WHEN** the metamodel is built
- **THEN** the catalogue overrides hold page `ProductList` on query `Catalogue.AllProducts` with the views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts`, page `ProductDetail` on entity `Catalogue.Product`, and one navigation group `Catalogue` with six items

#### Scenario: Application model does not reference the UI
- **WHEN** the backend tests inspect the public types of the application metamodel
- **THEN** no property, constructor parameter or method of them uses a UI override type

#### Scenario: No UI file
- **GIVEN** a model whose features have no UI files
- **WHEN** the metamodel is built
- **THEN** the UI overrides are empty and the application metamodel holds the same entities, fields and queries as before this change

## ADDED Requirements

### Requirement: Views in the UI overrides
Each list page in the UI overrides SHALL hold its views in declaration order, each with its name and its condition
resolved to the database-neutral condition form, with the shorthand expanded and values typed by the field. Each
navigation item SHALL hold the view it names, or none.

#### Scenario: Draft products view built
- **GIVEN** page `ProductList` with the view `DraftProducts: { where: { status: Draft } }`
- **WHEN** the metamodel is built
- **THEN** `ProductList` holds the view `DraftProducts` whose condition compares `status` with `eq` and the value `Draft`

#### Scenario: Shorthand list built
- **GIVEN** the view `Open: { where: { status: [Draft, Active] } }`
- **WHEN** the metamodel is built
- **THEN** its condition compares `status` with `in` and the values `Draft` and `Active`

#### Scenario: Navigation item with a view
- **GIVEN** the navigation item `{ page: ProductList, view: DraftProducts }`
- **WHEN** the metamodel is built
- **THEN** the item points to the catalogue page `ProductList` with the view `DraftProducts`, and an item without `view` holds no view
