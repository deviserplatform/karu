# ui-metadata Specification

## Purpose
Computes the default UI from the application model at runtime and serves it as complete page metadata, so a
new entity or field appears in the app without anyone editing UI files and the renderer never derives
defaults itself.

## Requirements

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
- **THEN** `CustomerList` has columns number, name, email, segment, taxNumber, status and blockReason, and no column `billing`

### Requirement: Form page content
A form page SHALL contain every field except `id`, `deletedAt`, state fields and computed fields, with its type, label,
`required`, `min` and `max` mapped to `minLength`/`maxLength` for strings and to `min`/`max` for numbers, `scale` for
decimals, enum values with labels, and for a reference type `ref` with `lookup`, the target's lookup endpoint. Fields
SHALL be grouped in `sections` and listed in section order; without declared sections there is one untitled section in
declaration order.

#### Scenario: Product form fields
- **WHEN** metadata is requested for the pilot model
- **THEN** in `ProductCreate` field `sku` has `required: true`, `maxLength: 32`; field `price` has type `decimal`, `min: "0"`, `scale: 2`; field `category` has type `ref`, `required: true` and `lookup: "/api/lookup/catalogue/Category"`; and there is no field `status` and no field `premium`

#### Scenario: Default single section
- **WHEN** metadata is requested for the pilot model
- **THEN** `BrandCreate` has one section with no title holding the field `name`

### Requirement: Navigation
Metadata SHALL contain navigation with, per feature in manifest order, the groups its UI file declares, or, when it
declares none, one default group labelled with the feature qualifier that holds the list page of each non-child
entity of the feature in declaration order. When metadata includes the My approvals page, the platform group
`Approvals` SHALL follow the feature groups. The start route MUST be the first navigation item's route, followed by
`?view=<View>` when that item names a view.

#### Scenario: Pilot navigation
- **WHEN** a caller with role Manager requests metadata
- **THEN** navigation has a `Catalogue` group with items `Products`, `Draft products`, `Active products`, `Discontinued products`, `Brands`, `Categories` and `Brand summary report`, the first four pointing to `ProductList` (the last three with the views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts`), the next two to `BrandList` and `CategoryList` and the last to `BrandSummaryReport`, and the start route is `catalogue/product`

#### Scenario: Declared navigation replaces only its feature's default group
- **GIVEN** features `catalogue`, whose UI file declares the group `Products` with the item `ProductList`, and `sales` with entity `Customer` and no UI file
- **WHEN** metadata is requested
- **THEN** navigation is the group `Products` with item `ProductList`, then the group `Sales` with item `CustomerList`, and `BrandList` keeps its route although no navigation item points to it

#### Scenario: Start on a view
- **GIVEN** a catalogue UI file whose first navigation item is `{ page: ProductList, view: DraftProducts }`
- **WHEN** metadata is requested
- **THEN** the start route is `catalogue/product?view=DraftProducts`

#### Scenario: Sample customers group
- **GIVEN** the sample, whose customers UI file declares only a Customers navigation group with icon users and item Customer
- **WHEN** a caller with role Manager requests metadata
- **THEN** a `Customers` group with the single item `Customers` (page `CustomerList`) follows `Catalogue`, its icon is users, its pages stay computed defaults, and the start route is still `catalogue/product`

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
untitled section in declaration order. The entity's create page MUST use the same sections without state fields and
computed fields, and MUST drop a section left with no fields.

#### Scenario: Product detail sections
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductDetail` has sections `Identity` (sku, name, brand, category), `Pricing and warranty` (price, warrantyMonths) and an untitled section (status, premium), and `ProductCreate` has only the sections `Identity` and `Pricing and warranty`

### Requirement: Declared navigation labels
A declared navigation group SHALL have the label key `<feature>.navigation.<n>`, counting from 1 within the feature,
and its text. Each item SHALL use the title of the page it points to, and an entity item SHALL point to the entity's
list page.

#### Scenario: Entity item label
- **WHEN** metadata is requested for the pilot model
- **THEN** the item for `Brand` in the `Catalogue` group has label text `Brands` and page `BrandList`, and the group label has key `catalogue.navigation.1`

### Requirement: Effective UI command
`karu ui <folder>` SHALL print the effective UI as indented JSON, equal to the runtime's `GET /api/metadata` body
except `modelCommit`, which is empty. `--user <name>` SHALL print it for that dev user, and without it for a user with
every role. `karu ui <folder> <feature>` SHALL print only that feature's pages and navigation. A model with errors MUST
print its diagnostics and exit 1; an unlisted feature or an unknown user MUST exit 2.

#### Scenario: Print the catalogue UI
- **WHEN** `karu ui samples/backoffice catalogue` runs
- **THEN** it exits 0 and prints JSON whose pages include `ProductList` with `isDefault: false` and `BrandList` with `isDefault: true`

#### Scenario: Same as the runtime
- **GIVEN** the runtime serving the pilot model, with `warehouse.dev` signed in
- **WHEN** `karu ui samples/backoffice --user warehouse.dev` runs
- **THEN** its JSON equals the `GET /api/metadata` body of that session apart from `modelCommit`

#### Scenario: Unknown feature
- **WHEN** `karu ui samples/backoffice orders` runs
- **THEN** it prints an error naming `orders` and exits 2

#### Scenario: Unknown user
- **WHEN** `karu ui samples/backoffice --user boss.dev` runs
- **THEN** it prints an error naming `boss.dev` and the dev users, and exits 2

#### Scenario: Views printed
- **WHEN** `karu ui samples/backoffice catalogue` runs
- **THEN** `ProductList` in its JSON lists the views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts` with their labels and conditions, and the navigation items carry their `view`

### Requirement: Metadata for the signed-in user
With access checks on, metadata SHALL be computed for the caller's roles. A page whose entity the caller may not read
MUST be left out of `pages` and navigation, and a group left empty MUST be dropped. The `<Entity>Create` page and the
`create` action MUST appear only with create permission. The start route SHALL be the first remaining item's route.

#### Scenario: Warehouse metadata
- **GIVEN** the pilot model and a caller with role Warehouse, who may read products but not brands or categories
- **WHEN** the caller requests `GET /api/metadata`
- **THEN** the pages are `ProductList` and `ProductDetail` only, navigation is the `Catalogue` group with the items `Products`, `Draft products`, `Active products` and `Discontinued products`, `ProductList` keeps its three views, and `ProductList` has no `create` action

#### Scenario: Same metadata for the same roles
- **GIVEN** two sessions whose users hold the same roles
- **WHEN** both request metadata
- **THEN** the bodies are equal

### Requirement: Record actions in metadata
List and detail pages SHALL carry `recordActions`: the record actions of the page's entity that the caller's roles
allow, in the `_actions` order. Each has `name` (`update`, `delete` or a command name), `label`, and the hints `intent`,
`confirm` and `hidden` when given. A command with `input` carries `input` as form fields. System-only commands MUST be absent for every user caller.

#### Scenario: Manager actions on products
- **GIVEN** the pilot model and a caller with roles Manager and Sales
- **WHEN** the caller requests metadata
- **THEN** `ProductDetail` has `recordActions` `update`, `DiscontinueProduct` (`intent: danger`, `confirm: true`), and `RepriceProduct`, and no `delete`, `PublishProduct` or System-only rejection command

#### Scenario: Input fields
- **GIVEN** a command `CancelOrder` with `input: { reason: { type: string, required: true, max: 200 } }`
- **WHEN** metadata is requested by a caller allowed to run it
- **THEN** its record action has `input` with one field `reason`, `required: true` and `maxLength: 200`

#### Scenario: Labels of standard actions
- **WHEN** metadata is requested for a caller allowed to update and delete brands
- **THEN** `BrandDetail` has record actions `update` with label key `karu.actions.update` and text `Edit`, and `delete` with key `karu.actions.delete` and text `Delete`

### Requirement: State fields in metadata
A detail page SHALL mark each state field `readOnly: true`, and SHALL carry `stateField` (the field of the entity's first
state machine, with its values and labels in declaration order) so the renderer can draw progress.

#### Scenario: Product status
- **WHEN** metadata is requested for the pilot model
- **THEN** in `ProductDetail` field `status` has `readOnly: true`, and `stateField` is `status` with values Draft, Active and Discontinued in that order

#### Scenario: Entity without a state machine
- **WHEN** metadata is requested for the pilot model
- **THEN** `BrandDetail` has no `stateField` and no field with `readOnly`

### Requirement: Views in list metadata
A list page that declares views SHALL carry `views` in declaration order, each with `name`, `label` (key
`<feature>.pages.<Page>.views.<View>`, text the name split into words) and `where`, the condition in explicit form:
`{ field, op, value }`, `{ all }`, `{ any }` or `{ not }`, with the shorthand expanded. A page without views MUST carry
no `views`.

#### Scenario: Product views in metadata
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductList` has views `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts` in that order, the first with label key `catalogue.pages.ProductList.views.DraftProducts`, text `Draft products` and `where: { "field": "status", "op": "eq", "value": "Draft" }`

#### Scenario: No views
- **WHEN** metadata is requested for the pilot model
- **THEN** `BrandList` and `ProductDetail` have no `views`

#### Scenario: View values in metadata
- **GIVEN** a view `Pricey: { where: { all: [ { field: price, op: ge, value: 1000 }, { status: [Draft, Active] } ] } }`
- **WHEN** metadata is requested
- **THEN** its `where` is `{ "all": [ { "field": "price", "op": "ge", "value": "1000" }, { "field": "status", "op": "in", "value": ["Draft", "Active"] } ] }`, with the decimal as a string

### Requirement: View navigation items
A navigation item that names a view SHALL carry `page` and `view`, and use the view's label instead of the page title.
An item without a view MUST carry no `view`. Items whose page the caller may not see MUST be left out with their
views.

#### Scenario: Draft products item
- **WHEN** metadata is requested for the pilot model
- **THEN** the second item of the `Catalogue` group has `page: "ProductList"`, `view: "DraftProducts"` and label key `catalogue.pages.ProductList.views.DraftProducts` with text `Draft products`, and the first item has no `view`

### Requirement: Computed fields read-only in metadata
On a detail page, every computed field SHALL carry `readOnly: true`, like a state field, so the renderer neither edits
nor sends it. A computed field that is not stored MUST NOT be offered as a user filter.

#### Scenario: Premium read-only on the detail page
- **WHEN** metadata is requested for the pilot model
- **THEN** in `ProductDetail` field `premium` has type `bool` and `readOnly: true`

### Requirement: My approvals page in metadata
Metadata SHALL be able to carry the platform page `karu.MyApprovals`: template `approvals`, route `approvals`, title key
`karu.pages.MyApprovals` text `My approvals`, `isDefault: true`, no `entity`, and `dataEndpoint`
`/api/approvals/pending`. It SHALL carry an `approvals` block. Its navigation group SHALL have label key
`karu.navigation.approvals`, text `Approvals`, and one item for the page.

#### Scenario: Manager metadata
- **GIVEN** the pilot model and a caller with roles Manager and Sales
- **WHEN** the caller requests metadata
- **THEN** the last page is `karu.MyApprovals` with route `approvals` and no `entity`, the last navigation group is `Approvals` with the single item `My approvals`, and the start route is still `catalogue/product`

### Requirement: Who sees My approvals
Metadata SHALL include My approvals only when the model declares an approval and the caller holds the role of a role step, any step uses a resolver, or the caller is unrestricted. Otherwise neither the page nor its group MUST appear.

#### Scenario: Warehouse sees no My approvals
- **GIVEN** the pilot model, whose approval steps need Manager and Finance, and a caller with role Warehouse
- **WHEN** the caller requests metadata
- **THEN** there is no page `karu.MyApprovals` and no `Approvals` navigation group

#### Scenario: Resolver step
- **GIVEN** a model whose approval has a step with `approvers: { resolver: AccountManagerOf }`, and a caller with role Sales only
- **WHEN** the caller requests metadata
- **THEN** metadata includes `karu.MyApprovals` and its navigation group

#### Scenario: Model without approvals
- **GIVEN** a model that declares no approvals
- **WHEN** an unrestricted caller requests metadata
- **THEN** there is no page `karu.MyApprovals` and no `Approvals` group

#### Scenario: Finance sees My approvals
- **GIVEN** the pilot sample and a caller with role Finance
- **WHEN** metadata is requested
- **THEN** My approvals and the product detail approvals are visible, with FinanceReview declared and Finance allowed to read products

### Requirement: Approvals block content
An `approvals` block SHALL carry `dataEndpoint`, `title`, `columns`, `definitions` (name, label, entity, detailPage, steps with name and label), `decisions` (`Approved` intent primary, `Rejected` intent danger, each with one optional string input `comment` of at most 2000 characters) and `statuses` with labels. It MUST hold no CSS class.

#### Scenario: Product approval labels
- **GIVEN** the backoffice sample with ManagerReview followed by FinanceReview
- **WHEN** a Manager requests metadata for the pilot model
- **THEN** the definitions of `karu.MyApprovals` hold `Catalogue.ProductApproval` with label key `catalogue.approvals.ProductApproval` text `Product approval`, entity `Catalogue.Product`, detailPage `ProductDetail`, and ordered steps `ManagerReview` (key `catalogue.approvals.ProductApproval.steps.ManagerReview`, text `Manager review`) and `FinanceReview` (key `catalogue.approvals.ProductApproval.steps.FinanceReview`, text `Finance review`)

#### Scenario: Decisions with a comment
- **GIVEN** the backoffice sample's approval definition
- **WHEN** a Manager requests metadata for the pilot model
- **THEN** the decisions are `Approved` with label text `Approve` and `intent: primary` and `Rejected` with label text `Reject` and `intent: danger`, each with input field `comment` of type `string` with `maxLength: 2000` and no `required`

#### Scenario: My approvals columns
- **GIVEN** the backoffice sample's approval definition
- **WHEN** a Manager requests metadata for the pilot model
- **THEN** the columns of `karu.MyApprovals` are `record`, `definition`, `stepName` and `requestedAt` with label texts `Record`, `Approval`, `Step` and `Requested`, and `requestedAt` has type `datetime`

### Requirement: Approvals on detail pages
A detail page whose entity has an approval definition SHALL carry an `approvals` block with `dataEndpoint` `/api/approvals/record/<feature>/<Entity>` (the record id is appended), title `Approvals`, columns `approver`, `status`, `comment`, `decidedAt`, and that entity's definitions. Other detail pages MUST carry no `approvals`.

#### Scenario: Product detail approvals
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductDetail` has `approvals` with `dataEndpoint: "/api/approvals/record/catalogue/Product"`, title key `karu.approvals.title` text `Approvals`, and the one definition `Catalogue.ProductApproval`

#### Scenario: Brand detail without approvals
- **WHEN** metadata is requested for the pilot model
- **THEN** `BrandDetail` has no `approvals`

#### Scenario: Warehouse still sees the record list
- **GIVEN** a caller with role Warehouse, who may read products
- **WHEN** the caller requests metadata
- **THEN** `ProductDetail` has `approvals` although the caller gets no My approvals page

### Requirement: Approvals in the effective UI command
`karu ui <folder>` and `karu ui <folder> --user <name>` SHALL print the My approvals page and group under the rules for the runtime. `karu ui <folder> <feature>` SHALL print the feature's detail-page `approvals` blocks but MUST NOT print the platform page or its group.

#### Scenario: Manager in the CLI
- **WHEN** `karu ui samples/backoffice --user manager.dev` runs
- **THEN** it exits 0 and its JSON has page `karu.MyApprovals`, the `Approvals` navigation group last, and `ProductDetail` with `approvals`

#### Scenario: Warehouse in the CLI
- **WHEN** `karu ui samples/backoffice --user warehouse.dev` runs
- **THEN** its JSON has no page `karu.MyApprovals` and its only navigation group is `Catalogue`

#### Scenario: Feature output
- **WHEN** `karu ui samples/backoffice catalogue` runs
- **THEN** its JSON has `ProductDetail` with `approvals` and no page `karu.MyApprovals`

#### Scenario: Same as the runtime for a Manager
- **GIVEN** the runtime serving the pilot model, with `manager.dev` signed in
- **WHEN** `karu ui samples/backoffice --user manager.dev` runs
- **THEN** its JSON equals the `GET /api/metadata` body of that session apart from `modelCommit`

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

### Requirement: requiredWhen in form metadata
A form or detail field whose entity field declares `requiredWhen` SHALL carry `requiredWhen` in the explicit condition
form (`{ field, op, value }`, `{ all }`, `{ any }`, `{ not }`, values as in view metadata) and no `required`. Fields
without it MUST be unchanged, and field `readonlyWhen` adds nothing to metadata: the record's `_readOnly` carries it.

#### Scenario: Customer tax number
- **WHEN** metadata is requested for the sample
- **THEN** in `CustomerCreate` and `CustomerDetail` field `taxNumber` has `maxLength: 30` and `requiredWhen: { "field": "segment", "op": "eq", "value": "Business" }`, and no `required`

#### Scenario: Product price unchanged
- **WHEN** metadata is requested for the sample
- **THEN** `ProductDetail` field `price` has the same keys as before this change

#### Scenario: Effective UI command
- **WHEN** `karu ui samples/backoffice customers` runs
- **THEN** its JSON shows the same `requiredWhen` on `taxNumber`

### Requirement: My notifications page in metadata
When the model declares a notification rule, metadata SHALL carry the platform page `karu.MyNotifications`: template
`notifications`, route `notifications`, title key `karu.pages.MyNotifications` text `My notifications`,
`isDefault: true`, no `entity`, `dataEndpoint` `/api/notifications`. It SHALL follow the feature pages and precede
`karu.MyApprovals`, and MUST NOT appear in navigation.

#### Scenario: Sample metadata for a Manager
- **GIVEN** the sample with `ProductAwaitsApproval` and a caller with roles Manager and Sales
- **WHEN** the caller requests metadata
- **THEN** the page before `karu.MyApprovals` is `karu.MyNotifications` with route `notifications`, no navigation item names it, the last page is still `karu.MyApprovals`, and the start route is still `catalogue/product`

#### Scenario: Caller without approvals
- **GIVEN** the sample and a caller with role Warehouse
- **WHEN** the caller requests metadata
- **THEN** the last page is `karu.MyNotifications` and there is no `Approvals` navigation group

### Requirement: Notifications block in metadata
When the model declares a notification rule, metadata SHALL carry a top-level `notifications` object with `page`
(`karu.MyNotifications`), `unreadEndpoint` (`/api/notifications/unread`) and `readAllEndpoint`
(`/api/notifications/read-all`), for every caller. A model without rules MUST have neither the block nor the page, and
its metadata MUST stay byte-identical.

#### Scenario: Model without rules
- **GIVEN** a model that declares no notification rule
- **WHEN** an unrestricted caller requests metadata
- **THEN** there is no `notifications` key and no page `karu.MyNotifications`

#### Scenario: Block keys
- **GIVEN** the sample
- **WHEN** metadata is requested
- **THEN** `notifications` is `{ "page": "karu.MyNotifications", "unreadEndpoint": "/api/notifications/unread", "readAllEndpoint": "/api/notifications/read-all" }`, after `pages`

### Requirement: Parameters in list metadata
A list or report page whose query declares parameters SHALL carry `params`, one per parameter in declaration order,
with `field` (the name), `label` (key `<feature>.queries.<Query>.params.<name>`, text from the name), `type`,
`required: true` when required, and for a `ref` parameter type `ref` and the target's `lookup` when the caller may read
the target. A page whose query has no parameters MUST have no `params`.

#### Scenario: Product list parameter
- **WHEN** a Manager requests metadata for the sample
- **THEN** `ProductList` has `params` with one item `{ field: "maxPrice", label: { key: "catalogue.queries.AllProducts.params.maxPrice", text: "Max price" }, type: "decimal" }` and no `required`

#### Scenario: Reference parameter lookup
- **GIVEN** a list page on a query with `params: { brand: { ref: Brand, required: true } }`
- **WHEN** a caller who may read Brand requests metadata
- **THEN** the parameter has type `ref`, `required: true`, `targetLabel` for Brand and `lookup: "/api/lookup/catalogue/Brand"`, and for a caller who may not read Brand it has no `lookup` but retains `targetLabel`

#### Scenario: No parameters
- **WHEN** metadata is requested for the sample
- **THEN** `BrandList` and `ProductDetail` have no `params`

### Requirement: Reference parameter target labels
Reference query parameters SHALL carry `targetLabel` (key and text of the resolved target entity), even when the
caller has no lookup permission. Scalar parameters MUST omit it (decided during apply).

#### Scenario: Parameter label differs from target
- **GIVEN** a reference query parameter labelled Supplier whose target entity is Brand
- **WHEN** metadata is computed for a caller without read on Brand
- **THEN** the parameter has its Supplier label and Brand's `targetLabel`, but no `lookup`

### Requirement: Report pages in metadata
A page on a sql query SHALL have `template: "report"`, its `route` and `title` like any declared page,
`dataEndpoint` `/api/list/<feature>/<Page>`, `query`, `maxRows`, `params` and one column per grid column with
`field`, `label` (key `<feature>.queries.<Query>.columns.<column>`), `type` and, for decimals, `scale`. It MUST have no
`entity`, `actions`, `detailPage`, `recordActions`, `filters`, `views` or `sortable` columns.

#### Scenario: Sample report page
- **WHEN** a Manager requests metadata for the sample
- **THEN** `BrandSummaryReport` has template `report`, route `catalogue/brand-summary-report`, `query: "Catalogue.BrandSummary"`, `maxRows: 1000`, columns brand (string), products (int) and averagePrice (decimal, scale 2), and the required decimal parameter `minPrice`

### Requirement: Who sees a report page
With access checks on, a report page SHALL be left out of pages and navigation for a caller holding no role of its
query's permission entry, whatever entities the caller may read; a navigation group left empty MUST be dropped.

#### Scenario: Report hidden from Sales
- **WHEN** sales.dev requests metadata
- **THEN** no page is named `BrandSummaryReport` and no navigation item points to it

### Requirement: Reports in the effective UI command
`karu ui` SHALL print report pages and `params` as the runtime serves them; without `--user` the report is printed,
and with `--user` only when that dev user holds a role of the query's permission.

#### Scenario: Print the report
- **WHEN** `karu ui samples/backoffice catalogue` runs
- **THEN** its JSON holds `BrandSummaryReport` with template `report` and `ProductList` with the parameter `maxPrice`

#### Scenario: Print for Sales
- **WHEN** `karu ui samples/backoffice --user sales.dev` runs
- **THEN** its JSON has no `BrandSummaryReport`

### Requirement: Icons in effective navigation
A declared group's icon SHALL pass unchanged through the separate UI overrides, effective metadata and `karu ui` output, including after role filtering. Groups without a declared icon, including computed and platform groups, MUST omit icon rather than receive an invented value. Icons MUST NOT affect labels, visibility, order, view selection or routes. Metadata MUST carry no CSS class or SVG markup.

#### Scenario: Icon survives role filtering
- **GIVEN** Catalogue with icon package and two items, only one readable by the caller
- **WHEN** effective metadata is requested
- **THEN** the remaining Catalogue group has icon package and only its readable item

#### Scenario: Omitted icon stays omitted
- **GIVEN** a feature with no UI file and the platform Approvals group
- **WHEN** metadata is produced
- **THEN** neither group has an icon property and both retain their current labels and ordering

#### Scenario: CLI parity
- **GIVEN** a model with an icon-bearing group and a dev user
- **WHEN** `karu ui <folder> --user <name>` is compared with that user's metadata
- **THEN** the icon is identical and the documents remain equal apart from modelCommit

### Requirement: Section layout in metadata
Every section in the metadata SHALL carry `layout`: the declared value, or `grid` when the section declares none or is the final untitled section. A create page MUST keep the layout of each section it copies from the detail page.

#### Scenario: Amounts section
- **GIVEN** `OrderDetail` with a stacked section `Amounts` and an untitled section of the remaining fields
- **WHEN** the metadata is read
- **THEN** `Amounts` has `layout` `stacked` and the untitled section has `layout` `grid`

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
