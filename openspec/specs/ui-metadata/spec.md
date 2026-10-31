# ui-metadata Specification

## Purpose
Computes the default UI from the application model at runtime and serves it as complete page metadata, so a
new entity or field appears in the app without anyone editing UI files and the renderer never derives
defaults itself.

## Requirements

### Requirement: Default pages per entity
For each entity, the runtime SHALL compute a list page `<Entity>List` (template `list`, route
`<feature>/<entity-kebab>`), a create-form page `<Entity>Create` (template `form`, route
`<feature>/<entity-kebab>/new`) and a detail page `<Entity>Detail` (template `detail`, route
`<feature>/<entity-kebab>/:id`). Every computed page MUST have `isDefault: true` and MUST carry `entity`
(`<Feature>/<Entity>`) and `dataEndpoint` (`/api/data/<Feature>/<Entity>`) so the renderer can load and save records.

#### Scenario: Pages for Product
- **GIVEN** the pilot model without its UI file
- **WHEN** a client requests `GET /api/metadata`
- **THEN** it lists page `ProductList` with route `catalogue/product`, page `ProductCreate` with route `catalogue/product/new` and page `ProductDetail` with route `catalogue/product/:id`, all with `isDefault: true`

#### Scenario: Entity and data endpoint
- **GIVEN** the pilot model without its UI file
- **WHEN** metadata is requested
- **THEN** `ProductList`, `ProductCreate` and `ProductDetail` all have `entity: "catalogue/Product"` and `dataEndpoint: "/api/data/catalogue/Product"`

### Requirement: List page content
A computed list page SHALL name its data endpoint and show every field except `id` and `deletedAt` as a sortable
column in declaration order, with a default sort of `id` ascending, a `create` action that opens the entity's form
page, and `detailPage`, the name of the entity's detail page. A reference column MUST have type `ref` and show the
referenced record's display text.

#### Scenario: Product list columns
- **GIVEN** the pilot model without its UI file
- **WHEN** metadata is requested
- **THEN** `ProductList` has columns sku, name, brand, category, price, warrantyMonths, status, an action linking to `ProductCreate` and `detailPage: "ProductDetail"`, and `brand` has type `ref`

### Requirement: Form page content
A form page SHALL contain every field except `id` and `deletedAt`, with its type, label, `required`, `min` and `max`
mapped to `minLength`/`maxLength` for strings and to `min`/`max` for numbers, `scale` for decimals, enum values with
labels, and for a reference type `ref` with `lookup`, the target's lookup endpoint. Fields SHALL be grouped in
`sections` and listed in section order; without declared sections there is one untitled section in declaration order.

#### Scenario: Product form fields
- **WHEN** metadata is requested for the pilot model
- **THEN** in `ProductCreate` field `sku` has `required: true`, `maxLength: 32`; field `price` has type `decimal`, `min: "0"`, `scale: 2`; field `category` has type `ref`, `required: true` and `lookup: "/api/lookup/catalogue/Category"`; and `status` lists its three values each with a label

#### Scenario: Default single section
- **WHEN** metadata is requested for the pilot model
- **THEN** `BrandCreate` has one section with no title holding the field `name`

### Requirement: Navigation
Metadata SHALL contain navigation with, per feature in manifest order, the groups its UI file declares, or, when it
declares none, one default group labelled with the feature qualifier that holds the list page of each entity of the
feature in declaration order. The start route MUST be the route of the first navigation item.

#### Scenario: Pilot navigation
- **WHEN** metadata is requested
- **THEN** navigation has a `Catalogue` group with items `Products`, `Brands` and `Categories` pointing to `ProductList`, `BrandList` and `CategoryList`, and the start route is `catalogue/product`

#### Scenario: Declared navigation replaces only its feature's default group
- **GIVEN** features `catalogue`, whose UI file declares the group `Products` with the item `ProductList`, and `sales` with entity `Customer` and no UI file
- **WHEN** metadata is requested
- **THEN** navigation is the group `Products` with item `ProductList`, then the group `Sales` with item `CustomerList`, and `BrandList` keeps its route although no navigation item points to it

### Requirement: Metadata envelope
`GET /api/metadata` SHALL return `{ app: { name, label }, modelCommit, startRoute, navigation, pages }`. Labels MUST use
the `{key, text}` shape. Decimal bounds MUST be strings.

#### Scenario: Envelope
- **WHEN** metadata is requested for the pilot model
- **THEN** `app.name` is the manifest name, `modelCommit` equals the `X-Karu-Model-Commit` header of the same response, and every label is an object with `key` and `text`

### Requirement: UI follows the model without UI files
Adding a field to an entity in YAML SHALL make it appear in that entity's computed list columns and in its form and
detail fields after the runtime restarts, without any UI file. With UI overrides, a new field SHALL still appear in
the final untitled section of the entity's detail and create pages.

#### Scenario: New field appears
- **GIVEN** a copy of the pilot model without its UI file where Product also declares `ean: { type: string, max: 13 }`, with its migration generated and applied to a new database
- **WHEN** metadata is requested
- **THEN** `ean` appears as the last column of `ProductList` and the last field of `ProductCreate`

#### Scenario: New field with overrides
- **GIVEN** a copy of the pilot model with its UI file where Product also declares `ean: { type: string, max: 13 }`, with its migration generated and applied to a new database
- **WHEN** metadata is requested
- **THEN** `ean` is the last field of the final untitled section of `ProductDetail` and of `ProductCreate`, and `ProductList` columns are unchanged

### Requirement: Override pages replace or add pages
A page declared in a UI file SHALL replace the computed page of the same name and keep its route, or else be added
with route `<feature>/<page name in kebab case>`. An override page MUST have `isDefault: false`. It keeps the
replaced page's title; a new page's title is its name split into words, with key `<feature>.pages.<Page>`.

#### Scenario: Overridden product list
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductList` has route `catalogue/product`, title `Products` and `isDefault: false`, and `BrandList` still has `isDefault: true`

#### Scenario: New list page
- **GIVEN** a catalogue page `CheapProductList` with a grid on `AllProducts`
- **WHEN** metadata is requested
- **THEN** it has route `catalogue/cheap-product-list` and title `Cheap product list`

### Requirement: List page on a query
A list page with a grid SHALL have `query` (`<Feature>.<Query>`), `dataEndpoint` `/api/list/<feature>/<Page>`, no
default sort, and one sortable column per grid column with `field` set to the path and the type of the path's last
field. It MUST offer the `create` action and `detailPage` of the query's source entity.

#### Scenario: Product list on AllProducts
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductList` has `query: "Catalogue.AllProducts"`, `dataEndpoint: "/api/list/catalogue/ProductList"`, columns sku, name, brand.name, category.name, price, status in that order, `brand.name` with type `string`, an action linking to `ProductCreate` and `detailPage: "ProductDetail"`

### Requirement: Path column labels
A column for a one-segment path SHALL use the field's label. A longer path SHALL have the key
`<feature>.<Entity>.<path>` of the query's source entity and the text of its segments' labels joined by spaces, with
every word after the first in lower case.

#### Scenario: Brand name column
- **WHEN** metadata is requested for the pilot model
- **THEN** the `brand.name` column of `ProductList` has key `catalogue.Product.brand.name` and text `Brand name`

### Requirement: User filters in list metadata
A list page SHALL carry `filters`, one per `userFilters` item in order, with `field` (the path), `label`, `type`,
enum `values` with labels, `lookup` for a reference, and `ops`. Ops by type: string `contains, startsWith, eq, ne`;
enum `eq, ne`; int, decimal, date, datetime `eq, ne, lt, le, gt, ge`; bool and ref `eq`; plus `isNull` when the
field is not required.

#### Scenario: Product list filters
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductList` has filters sku, name, brand, category, status; `sku` has ops contains, startsWith, eq, ne; `brand` has type `ref`, `lookup: "/api/lookup/catalogue/Brand"` and ops eq; `status` lists Draft, Active and Discontinued

#### Scenario: No user filters
- **WHEN** metadata is requested for the pilot model
- **THEN** `BrandList` has no `filters`

### Requirement: Detail page content
A detail page SHALL carry `entity`, `dataEndpoint` (the entity's data endpoint, to which the record id is appended),
`listPage` (the entity's list page) and the same fields and sections as the entity's create page.

#### Scenario: Default brand detail
- **WHEN** metadata is requested for the pilot model
- **THEN** `BrandDetail` has route `catalogue/brand/:id`, `dataEndpoint: "/api/data/catalogue/Brand"`, `listPage: "BrandList"` and one untitled section with `name`

### Requirement: Sections with a final untitled section
A detail page's declared sections SHALL keep their order and titles. Section titles have key
`<feature>.pages.<Page>.sections.<n>`, counting from 1. Fields that no section names SHALL follow in one final
untitled section in declaration order. The entity's create page MUST use the same sections.

#### Scenario: Product detail sections
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductDetail` has sections `Identity` (sku, name, brand, category), `Pricing and warranty` (price, warrantyMonths) and an untitled section (status), and `ProductCreate` has the same three sections

### Requirement: Declared navigation labels
A declared navigation group SHALL have the label key `<feature>.navigation.<n>`, counting from 1 within the feature,
and its text. Each item SHALL use the title of the page it points to, and an entity item SHALL point to the entity's
list page.

#### Scenario: Entity item label
- **WHEN** metadata is requested for the pilot model
- **THEN** the item for `Brand` in the `Catalogue` group has label text `Brands` and page `BrandList`, and the group label has key `catalogue.navigation.1`

### Requirement: Effective UI command
`karu ui <folder>` SHALL print the effective UI as indented JSON, equal to the runtime's `GET /api/metadata` body
except `modelCommit`, which is empty. `karu ui <folder> <feature>` SHALL print only that feature's pages and
navigation. A model with errors MUST print its diagnostics and exit 1; an unlisted feature MUST exit 2.

#### Scenario: Print the catalogue UI
- **WHEN** `karu ui samples/backoffice catalogue` runs
- **THEN** it exits 0 and prints JSON whose pages include `ProductList` with `isDefault: false` and `BrandList` with `isDefault: true`

#### Scenario: Same as the runtime
- **GIVEN** the runtime serving the pilot model
- **WHEN** `karu ui samples/backoffice` runs
- **THEN** its JSON equals the `GET /api/metadata` body apart from `modelCommit`

#### Scenario: Unknown feature
- **WHEN** `karu ui samples/backoffice orders` runs
- **THEN** it prints an error naming `orders` and exits 2
