# row-filters Specification

## Purpose
Lets a C# extension narrow which live records of an entity a caller can see, through one condition that the query
engine ANDs into every compiled read of that entity so that no request can widen it.

## Requirements

### Requirement: Row filter declaration
A contract `{ kind: rowFilter, entity: <Entity> }` SHALL name an entity of its own feature and declare no `input`,
`output` or `event` (KARU901). An entity MAY declare `rowFilter: <Contract>`, which MUST name a rowFilter contract for
that entity; anything else, or a child entity, MUST be KARU909. A rowFilter contract no entity names is KARU908.

#### Scenario: Products for the caller's role
- **GIVEN** `ProductsForRole: { kind: rowFilter, entity: Product }` and `rowFilter: ProductsForRole` on Product
- **WHEN** the model is loaded with the sample extension built
- **THEN** loading succeeds and Product's row filter is `Catalogue.ProductsForRole`

#### Scenario: Wrong kind
- **GIVEN** `rowFilter: PremiumNeedsWarranty` on Product, where `PremiumNeedsWarranty` is a rule
- **WHEN** the model is loaded
- **THEN** loading fails with KARU909 at `PremiumNeedsWarranty`, saying a row filter names a rowFilter contract for Product

#### Scenario: Filter with an input
- **GIVEN** `{ kind: rowFilter, entity: Product, input: Product }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU901 at `input`, saying a row filter declares `entity` only

### Requirement: Row filter implementation
A row filter SHALL be a C# class of the contract's name that receives the entity's qualified name and the caller's
user name (absent when none) and roles, and returns a condition in the ADR-0002 grammar built with the SDK, or none for
no restriction. Extension loading MUST report a missing, duplicate or wrong-kind implementation as for other kinds.

#### Scenario: Manager sees everything
- **WHEN** `ProductsForRole` runs for a caller with roles Manager and Sales
- **THEN** it returns no condition

#### Scenario: Sales sees no drafts
- **WHEN** `ProductsForRole` runs for a caller with role Sales
- **THEN** it returns `{ field: status, op: ne, value: Draft }`

### Requirement: Filtered read paths
The engine SHALL apply an entity's row filter to every compiled read of it for the caller: the entity list, `/api/list`
pages and named queries whose source it is, lookups of it, the totals of each, and the read by id (a hidden record is
404). Any related list added later MUST use the same filtered resolver.

#### Scenario: Sales list and total
- **GIVEN** two Draft products and three Active products
- **WHEN** sales.dev requests `GET /api/data/catalogue/Product`, `GET /api/list/catalogue/ProductList` and `GET /api/query/catalogue/AllProducts`
- **THEN** each returns the three Active products and `total` 3

#### Scenario: Sales lookup
- **WHEN** sales.dev requests `GET /api/lookup/catalogue/Product` with the products above
- **THEN** only the Active products are offered

#### Scenario: Hidden record by id
- **GIVEN** Draft product 8
- **WHEN** sales.dev requests `GET /api/data/catalogue/Product/8`
- **THEN** the response is 404 as for a missing record, and manager.dev gets 200

### Requirement: Order in the query
The row filter's condition SHALL be ANDed at the top level after the `deletedAt IS NULL` condition and after the
query's `where`, the view and the user filters, so neither can widen it. Reference paths in it add their joins. An
entity without a row filter MUST compile to the same SQL as before.

#### Scenario: View cannot widen
- **WHEN** sales.dev requests `GET /api/list/catalogue/ProductList?view=DraftProducts`
- **THEN** the response is 200 with no items and `total` 0

#### Scenario: Golden SQL
- **WHEN** the entity list of Product is compiled with the condition `status ne Draft` on SQLite and PostgreSQL
- **THEN** on both providers the WHERE clause holds the live condition first and the `status` comparison after it, and Brand's list SQL is unchanged

### Requirement: Hidden records on writes
An update, delete or command by a caller on a record their row filter hides MUST answer 404 as for a missing record,
after the permission check, and write nothing. Platform-run completions, subscriber writes, reference checks,
uniqueness, referenced-by and availability checks SHALL NOT apply row filters.

#### Scenario: Hidden record on update, delete and command
- **GIVEN** a model where role Clerk may update and delete Product and run `DiscontinueProduct`, a row filter that hides Draft products from Clerk, and Draft product 8
- **WHEN** a Clerk sends a valid PUT, a DELETE and the command for product 8
- **THEN** each response is 404 as for a missing record, and product 8 and the audit trail are unchanged

#### Scenario: Permission before visibility
- **GIVEN** Draft product 8
- **WHEN** sales.dev sends `PUT /api/data/catalogue/Product/8`
- **THEN** the response is 403 `forbidden`, because Sales may not update products

#### Scenario: Platform completion is not filtered
- **GIVEN** a row filter that hides Draft products from every caller, and Draft product 8 with a pending ProductApproval
- **WHEN** a Manager approves it
- **THEN** `PublishProduct` runs on product 8 and it becomes Active

### Requirement: Row filter failures
A row filter that throws, or returns a condition naming an unknown or computed-not-stored field, an operator that does
not fit the field or a value of the wrong type, MUST fail the request with 500 `extensionFailed` naming the contract,
and MUST NOT return unfiltered rows.

#### Scenario: Throwing filter
- **GIVEN** a row filter that throws for every caller
- **WHEN** a caller lists the entity
- **THEN** the response is 500 `extensionFailed` naming the contract and no rows are returned

#### Scenario: Unknown field
- **GIVEN** a row filter that returns `{ field: tenant, op: eq, value: A }` for an entity without `tenant`
- **WHEN** a caller requests a lookup of the entity
- **THEN** the response is 500 `extensionFailed`

### Requirement: Row filters on every provider
Filtered lists, queries, lookups, totals and reads by id SHALL return the same records on SQLite and PostgreSQL.

#### Scenario: Same rows
- **WHEN** the filtered read scenarios run on SQLite and on PostgreSQL
- **THEN** the items and totals are equal

### Requirement: Row filters written in YAML
An entity MAY declare `rowFilter: { where, staff }` instead of a contract name. `where` is an ADR-0002 condition on the entity's fields and reference paths, without parameters (KARU909 otherwise), and `staff` an optional list of declared roles (KARU909 otherwise). A child entity MUST NOT have one (KARU909).

#### Scenario: Visible products
- **GIVEN** `rowFilter: { where: { status: Active }, staff: [CatalogueManager, Admin] }` on Product
- **WHEN** the metamodel is built
- **THEN** Product's row filter is that condition with those staff roles, and no contract

#### Scenario: Unknown staff role
- **GIVEN** `staff: [Manger]` in a model whose roles are Manager and Admin
- **WHEN** the model is loaded
- **THEN** loading fails with KARU909 at `Manger`, suggesting `Manager`

### Requirement: YAML row filters on reads and writes
For a caller without a staff role, a YAML row filter's condition SHALL be ANDed into every read path and write check a row-filter contract's result is, in the same place in the query and with the ownership condition. Staff roles and the platform caller `System` MUST see every record. No extension SHALL be invoked.

#### Scenario: Customer sees active products only
- **GIVEN** one Draft and two Active products and the filter above
- **WHEN** a Customer lists Product, looks it up and reads the Draft product by id
- **THEN** the list and the lookup hold the two Active products with `total` 2, and the read by id is 404

#### Scenario: Staff sees every product
- **WHEN** a CatalogueManager lists Product
- **THEN** all three products are returned

#### Scenario: Same rows on every provider
- **WHEN** the scenarios above run on SQLite and on PostgreSQL
- **THEN** the items and totals are equal
