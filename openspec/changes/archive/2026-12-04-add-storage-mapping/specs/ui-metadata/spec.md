# Spec Delta

## MODIFIED Requirements

### Requirement: Default pages per entity
For each entity except child entities, the runtime SHALL compute a list page `<Entity>List` (template `list`, route
`<feature>/<entity-kebab>`), a create-form page `<Entity>Create` (template `form`, route
`<feature>/<entity-kebab>/new`; none if read-only) and a detail page `<Entity>Detail` (template `detail`, route
`<feature>/<entity-kebab>/:id`). Every computed page MUST have `isDefault: true` and MUST carry `entity`
(`<Feature>/<Entity>`) and `dataEndpoint` (`/api/data/<Feature>/<Entity>`).

#### Scenario: Pages for Product
- **GIVEN** the pilot model without its UI file
- **WHEN** a client requests `GET /api/metadata`
- **THEN** it lists page `ProductList` with route `catalogue/product`, page `ProductCreate` with route `catalogue/product/new` and page `ProductDetail` with route `catalogue/product/:id`, all with `isDefault: true`

#### Scenario: Entity and data endpoint
- **GIVEN** the pilot model without its UI file
- **WHEN** metadata is requested
- **THEN** `ProductList`, `ProductCreate` and `ProductDetail` all have `entity: "catalogue/Product"` and `dataEndpoint: "/api/data/catalogue/Product"`

#### Scenario: No pages for a child entity
- **GIVEN** the sample with Customer and its child CustomerAddress
- **WHEN** metadata is requested by a caller who may read customers
- **THEN** it lists `CustomerList`, `CustomerCreate` and `CustomerDetail`, and no page whose name starts with `CustomerAddress`

#### Scenario: No create page for a read-only entity
- **GIVEN** `Sales.Employee` with `readOnly: true`
- **WHEN** metadata is requested
- **THEN** it lists `EmployeeList` and `EmployeeDetail` and no `EmployeeCreate`

## ADDED Requirements

### Requirement: No write actions on read-only entities
For a read-only entity the metadata MUST have no `create` page action, no `update` or `delete` record action, and no
create page, and its records' `_actions` MUST hold neither `update` nor `delete`, for every caller.

#### Scenario: Employee pages
- **GIVEN** `Sales.Employee` with `readOnly: true` and an unrestricted caller
- **WHEN** the caller requests metadata
- **THEN** `EmployeeList` has no `actions`, `EmployeeDetail` has no `update` or `delete` record action, and no `EmployeeCreate` page exists

### Requirement: No delete action when deletes are disabled
For an entity whose deletes are disabled the metadata MUST have no `delete` record action and its records' `_actions`
MUST NOT hold `delete`. Create and update actions follow the caller's permissions as before.

#### Scenario: Customer pages
- **GIVEN** `Sales.Customer` with deletes disabled and an unrestricted caller
- **WHEN** the caller requests metadata and lists customers
- **THEN** `CustomerDetail` has an `update` record action and no `delete`, and no listed customer has `delete` in `_actions`
