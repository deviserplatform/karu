# UI metadata delta

## MODIFIED Requirements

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

## ADDED Requirements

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
