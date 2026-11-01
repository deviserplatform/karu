# ui-overrides Specification

## Purpose
Defines the feature UI file (`<feature>.ui.yaml`): the override keywords it may hold (pages and navigation) and the
load-time checks that every page, query, entity and field it names exists in the application model.

## Requirements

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

### Requirement: Page shape follows its template
A `list` page MUST declare `grid` and MUST NOT declare `form`. A `detail` page MUST declare `form` and MUST NOT
declare `grid`. A violation MUST be an error at the page name that names the template and the missing or extra key.

#### Scenario: List page without grid
- **GIVEN** a page `ProductList` with `template: list` and only a `form`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `ProductList` saying a list page declares `grid`, not `form`

### Requirement: Grid query resolves
A grid's `query` SHALL name a query of the same feature, or `<Feature>.<Query>` of another listed feature. A name that
resolves to nothing MUST be an error at the name with a did-you-mean hint, and a name of an entity MUST be an error
saying a grid takes a query.

#### Scenario: Misspelt query
- **GIVEN** `grid: { query: AllProduct }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `AllProduct` asking "did you mean 'AllProducts'?"

#### Scenario: Entity instead of query
- **GIVEN** `grid: { query: Product }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Product` saying it is an entity and a grid takes a query

### Requirement: Grid columns are selected paths
Each grid column MUST be one of the `select` paths of the grid's query. A column that is not selected MUST be an
error at the column that lists the query's select paths. When `columns` is omitted the grid SHALL show every select
path in query order. Listing a column twice MUST be an error.

#### Scenario: Column not selected
- **GIVEN** a grid on `AllProducts` with column `warrantyMonths`, which `AllProducts` does not select
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `warrantyMonths` listing sku, name, brand.name, category.name, price and status

### Requirement: User filters resolve on the query's entity
Each `userFilters` item SHALL be a field path of the grid query's source entity, by the query path rules. It need not
be selected. An unresolved segment MUST be an error at the item that names the entity searched, with a did-you-mean
hint. `id` and `deletedAt` MUST NOT be user filters.

#### Scenario: Reference field as a user filter
- **GIVEN** a grid on `AllProducts` with `userFilters: [sku, name, brand, category, status]`
- **WHEN** the model is loaded
- **THEN** loading succeeds, although `brand` and `category` are not select paths

#### Scenario: Misspelt user filter
- **GIVEN** `userFilters: [stauts]` on a grid on `AllProducts`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `stauts` saying `Product` has no field `stauts` and asking "did you mean 'status'?"

### Requirement: Detail form entity and page name
A detail page's `form.entity` MUST be an entity of the same feature, and the page MUST be named `<Entity>Detail` after
it, so each entity has exactly one detail page. A detail page for another feature's entity, or with another name, MUST
be an error at the page name.

#### Scenario: Detail page with another name
- **GIVEN** page `ProductCard` with `template: detail` and `form: { entity: Product }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `ProductCard` saying the detail page of `Product` is named `ProductDetail`

#### Scenario: Unknown form entity
- **GIVEN** page `ProdutDetail` with `form: { entity: Produt }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Produt` asking "did you mean 'Product'?"

### Requirement: Section fields
Each section field MUST be a declared field of the form entity. `id` and `deletedAt` are not declared fields. A field
MUST NOT appear in more than one section of a page, and a violation MUST be an error at its second occurrence.

#### Scenario: Unknown section field
- **GIVEN** a section of `ProductDetail` listing `warranty`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `warranty` saying `Product` has no field `warranty` and asking "did you mean 'warrantyMonths'?"

#### Scenario: Field in two sections
- **GIVEN** sections `Identity` and `Pricing` that both list `price`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the `price` item of `Pricing` saying `price` is already in section `Identity`

### Requirement: Default page names keep their meaning
A page named like a computed default page of an entity in its feature overrides that page. `<Entity>List` MUST be a
list page whose query's source is that entity. `<Entity>Create` MUST NOT be declared, because the create form follows
the detail page's sections. A violation MUST be an error at the page name.

#### Scenario: Create page declared
- **GIVEN** a page `ProductCreate` with `template: detail`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `ProductCreate` saying the create page is computed and follows `ProductDetail`

#### Scenario: Default list name on another entity's query
- **GIVEN** a page `BrandList` with a grid on `AllProducts`, whose source is `Product`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `BrandList` saying it overrides the list page of `Brand` and needs a query from `Brand`

### Requirement: Page names unique across element kinds
Within a feature, page names MUST be unique together with entity and query names (ADR-0015). A page named like an
entity or query of its feature MUST be an error at the page name.

#### Scenario: Page named like an entity
- **GIVEN** an entity `Brand` and a page `Brand` in the catalogue feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the page name saying `Brand` is already an entity in this feature

### Requirement: Navigation items resolve
A navigation group SHALL have a `label` and a non-empty `items` list. An item SHALL be a page name, an entity name
(meaning that entity's list page), or `{ page: <Page> }`, unqualified for its feature or `<Feature>.<Name>`. An
unresolved item MUST be an error with a did-you-mean hint. A detail page MUST NOT be an item, because it needs a record.

#### Scenario: Pages and entities mixed
- **GIVEN** navigation items `ProductList`, `Brand` and `{ page: CategoryList }` in the catalogue feature
- **WHEN** the model is loaded
- **THEN** loading succeeds, and the items point to `ProductList`, `BrandList` and `CategoryList`

#### Scenario: Unknown navigation item
- **GIVEN** a navigation item `Brnd`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Brnd` asking "did you mean 'Brand'?"

#### Scenario: Detail page in navigation
- **GIVEN** a navigation item `ProductDetail`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `ProductDetail` saying a detail page opens from a record and cannot be a navigation item

#### Scenario: View in navigation not supported yet
- **GIVEN** a navigation item `{ page: ProductList, view: Active }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `view` listing the allowed key page

### Requirement: UI checks wait for a valid application file
When a feature's application file has errors, the loader SHALL report the UI file's YAML and schema errors but MUST
NOT report its reference errors, so one mistake in the application file does not cascade into the UI file.

#### Scenario: Broken query, UI file names it
- **GIVEN** query `AllProducts` with an unknown select path, and a UI grid on `AllProducts` with column `sku`
- **WHEN** the model is loaded
- **THEN** loading reports the select-path error in the application file and no error in the UI file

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
