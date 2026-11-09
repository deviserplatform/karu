# Spec Delta: ui-metadata

## MODIFIED Requirements

### Requirement: Navigation
Metadata SHALL contain navigation with, per feature in manifest order, the groups its UI file declares, or, when it
declares none, one default group labelled with the feature qualifier that holds the list page of each entity of the
feature in declaration order. When metadata includes the My approvals page, the platform group `Approvals` SHALL follow
the feature groups. The start route MUST be the route of the first navigation item, followed by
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

## ADDED Requirements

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
- **GIVEN** the pilot model, whose only approval step needs role Manager, and a caller with role Warehouse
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

### Requirement: Approvals block content
An `approvals` block SHALL carry `dataEndpoint`, `title`, `columns`, `definitions` (name, label, entity, detailPage, steps with name and label), `decisions` (`Approved` intent primary, `Rejected` intent danger, each with one optional string input `comment` of at most 2000 characters) and `statuses` with labels. It MUST hold no CSS class.

#### Scenario: Product approval labels
- **WHEN** a Manager requests metadata for the pilot model
- **THEN** the definitions of `karu.MyApprovals` hold `Catalogue.ProductApproval` with label key `catalogue.approvals.ProductApproval` text `Product approval`, entity `Catalogue.Product`, detailPage `ProductDetail`, and step `ManagerReview` with label key `catalogue.approvals.ProductApproval.steps.ManagerReview` text `Manager review`

#### Scenario: Decisions with a comment
- **WHEN** a Manager requests metadata for the pilot model
- **THEN** the decisions are `Approved` with label text `Approve` and `intent: primary` and `Rejected` with label text `Reject` and `intent: danger`, each with input field `comment` of type `string` with `maxLength: 2000` and no `required`

#### Scenario: My approvals columns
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
