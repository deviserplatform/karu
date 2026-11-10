# Spec Delta: ui-metadata

## MODIFIED Requirements

### Requirement: Default pages per entity
For each entity except child entities, the runtime SHALL compute a list page `<Entity>List` (template `list`, route
`<feature>/<entity-kebab>`), a create-form page `<Entity>Create` (template `form`, route
`<feature>/<entity-kebab>/new`) and a detail page `<Entity>Detail` (template `detail`, route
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

### Requirement: Navigation
Metadata SHALL contain navigation with, per feature in manifest order, the groups its UI file declares, or, when it
declares none, one default group labelled with the feature qualifier that holds the list page of each non-child
entity of the feature in declaration order. When metadata includes the My approvals page, the platform group
`Approvals` SHALL follow the feature groups. The start route MUST be the first navigation item's route, followed by
`?view=<View>` when that item names a view.

#### Scenario: Pilot navigation
- **WHEN** metadata is requested
- **THEN** navigation has a `Catalogue` group with items `Products`, `Draft products`, `Active products`, `Discontinued products`, `Brands` and `Categories`, the first four pointing to `ProductList` (the last three with the views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts`) and the others to `BrandList` and `CategoryList`, and the start route is `catalogue/product`

#### Scenario: Declared navigation replaces only its feature's default group
- **GIVEN** features `catalogue`, whose UI file declares the group `Products` with the item `ProductList`, and `sales` with entity `Customer` and no UI file
- **WHEN** metadata is requested
- **THEN** navigation is the group `Products` with item `ProductList`, then the group `Sales` with item `CustomerList`, and `BrandList` keeps its route although no navigation item points to it

#### Scenario: Start on a view
- **GIVEN** a catalogue UI file whose first navigation item is `{ page: ProductList, view: DraftProducts }`
- **WHEN** metadata is requested
- **THEN** the start route is `catalogue/product?view=DraftProducts`

#### Scenario: Sample customers group
- **GIVEN** the sample, whose `customers` feature has no UI file
- **WHEN** a caller with role Manager requests metadata
- **THEN** a `Customers` group with the single item `Customers` (page `CustomerList`) follows `Catalogue`, and the start route is still `catalogue/product`

### Requirement: List page content
A computed list page SHALL name its data endpoint and show every field except `id`, `deletedAt` and value fields as a
column in declaration order, with a default sort of `id` ascending, a `create` action that opens the entity's form
page, and `detailPage`, the name of the entity's detail page. Every column MUST be sortable except a computed field
that is not stored. A reference column MUST have type `ref` and show the referenced record's display text.

#### Scenario: Product list columns
- **GIVEN** the pilot model without its UI file
- **WHEN** metadata is requested
- **THEN** `ProductList` has columns sku, name, brand, category, price, warrantyMonths, status, premium, an action linking to `ProductCreate` and `detailPage: "ProductDetail"`, and `brand` has type `ref`

#### Scenario: Customer list without value fields
- **WHEN** metadata is requested for the sample
- **THEN** `CustomerList` has columns number, name, email, segment, status and blockReason, and no column `billing`

## ADDED Requirements

### Requirement: Value fields in form metadata
On form and detail pages a value field SHALL have type `value` and carry its parts as `fields`, each a form field with the part's label (key `<feature>.<ValueObject>.<part>`), type and rules; a part is `required` only when the field and the part are. A value field MUST NOT be a default list column.

#### Scenario: Billing value field
- **WHEN** metadata is requested for the sample
- **THEN** in `CustomerCreate` field `billing` has type `value`, `required: true`, and `fields` line1, line2, city, postalCode and country in order, where `line1` has `required: true` and `maxLength: 120`, and `line2` has no `required`

### Requirement: Child collections in metadata
The detail page and, with create permission, the create page of a root SHALL carry `children`, one per collection in declaration order, each with `name`, `label` (key `<feature>.<Entity>.<collection>`), the child's `entity`, and `fields`: the child's form fields (computed ones `readOnly: true`), without the owner. Other pages MUST carry no `children`.

#### Scenario: Customer addresses
- **WHEN** a Manager requests metadata for the sample
- **THEN** `CustomerDetail` and `CustomerCreate` have `children` with one collection `addresses`, label key `customers.Customer.addresses` text `Addresses`, entity `customers/CustomerAddress`, and fields label, address (type `value`) and preferred

#### Scenario: Product has no children
- **WHEN** metadata is requested for the sample
- **THEN** `ProductDetail` has no `children`

### Requirement: Child collections in the effective UI command
`karu ui` SHALL print `children` and value fields as the runtime serves them, and MUST print no page for a child entity.

#### Scenario: Customers in the CLI
- **WHEN** `karu ui samples/backoffice customers` runs
- **THEN** its pages are `CustomerList`, `CustomerCreate` and `CustomerDetail`, and `CustomerDetail` has the collection `addresses`
