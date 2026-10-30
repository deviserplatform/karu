# ui-metadata Specification

## Purpose
Computes the default UI from the application model at runtime and serves it as complete page metadata, so a
new entity or field appears in the app without anyone editing UI files and the renderer never derives
defaults itself.

## Requirements

### Requirement: Default pages per entity
For each entity, the runtime SHALL compute a list page `<Entity>List` (template `list`, route
`<feature>/<entity-kebab>`) and a create-form page `<Entity>Create` (template `form`, route
`<feature>/<entity-kebab>/new`). Every page MUST be marked as a computed default and MUST carry `entity`
(`<Feature>/<Entity>`) and `dataEndpoint` (`/api/data/<Feature>/<Entity>`) so the renderer can load and save records.

#### Scenario: Pages for Product
- **WHEN** a client requests `GET /api/metadata` for the pilot model
- **THEN** it lists page `ProductList` with route `catalogue/product` and page `ProductCreate` with route `catalogue/product/new`, both with `isDefault: true`

#### Scenario: Entity and data endpoint
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductList` and `ProductCreate` both have `entity: "catalogue/Product"` and `dataEndpoint: "/api/data/catalogue/Product"`

### Requirement: List page content
A list page SHALL name its data endpoint and show every field except `id` and `deletedAt` as a sortable column in
declaration order, with a default sort of `id` ascending and a `create` action that opens the entity's form
page. A reference column MUST have type `ref` and show the referenced record's display text.

#### Scenario: Product list columns
- **WHEN** metadata is requested
- **THEN** `ProductList` has columns sku, name, brand, category, price, warrantyMonths, status and an action linking to `ProductCreate`, and `brand` has type `ref`

### Requirement: Form page content
A form page SHALL contain every field except `id` and `deletedAt` in declaration order, with its type, label,
`required`, `min` and `max` mapped to `minLength`/`maxLength` for strings and to `min`/`max` for numbers, `scale`
for decimals, enum values with labels, and for a reference type `ref` with `lookup`, the target's lookup endpoint.

#### Scenario: Product form fields
- **WHEN** metadata is requested
- **THEN** in `ProductCreate` field `sku` has `required: true`, `maxLength: 32`; field `price` has type `decimal`, `min: "0"`, `scale: 2`; field `category` has type `ref`, `required: true` and `lookup: "/api/lookup/catalogue/Category"`; and `status` lists its three values each with a label

### Requirement: Navigation
Metadata SHALL contain navigation with one entry per feature, holding the list page of each entity in that
feature, and a start route that is the first list page.

#### Scenario: Pilot navigation
- **WHEN** metadata is requested
- **THEN** navigation has a `Catalogue` group with items `Products`, `Brands` and `Categories` pointing to `ProductList`, `BrandList` and `CategoryList`, and the start route is `catalogue/product`

### Requirement: Metadata envelope
`GET /api/metadata` SHALL return `{ app: { name, label }, modelCommit, startRoute, navigation, pages }`. Labels MUST use
the `{key, text}` shape. Decimal bounds MUST be strings.

#### Scenario: Envelope
- **WHEN** metadata is requested for the pilot model
- **THEN** `app.name` is the manifest name, `modelCommit` equals the `X-Karu-Model-Commit` header of the same response, and every label is an object with `key` and `text`

### Requirement: UI follows the model without UI files
Adding a field to an entity in YAML SHALL make it appear in that entity's list columns and form fields after
the runtime restarts, without any UI file.

#### Scenario: New field appears
- **GIVEN** a copy of the pilot model where Product also declares `ean: { type: string, max: 13 }`, with its migration generated and applied to a new database
- **WHEN** metadata is requested
- **THEN** `ean` appears as the last column of `ProductList` and the last field of `ProductCreate`
