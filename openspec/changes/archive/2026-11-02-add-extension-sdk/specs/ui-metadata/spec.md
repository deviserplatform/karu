# Spec Delta

## MODIFIED Requirements

### Requirement: List page content
A computed list page SHALL name its data endpoint and show every field except `id` and `deletedAt` as a column in
declaration order, with a default sort of `id` ascending, a `create` action that opens the entity's form page, and
`detailPage`, the name of the entity's detail page. Every column MUST be sortable except a computed field that is not
stored. A reference column MUST have type `ref` and show the referenced record's display text.

#### Scenario: Product list columns
- **GIVEN** the pilot model without its UI file
- **WHEN** metadata is requested
- **THEN** `ProductList` has columns sku, name, brand, category, price, warrantyMonths, status, premium, an action linking to `ProductCreate` and `detailPage: "ProductDetail"`, and `brand` has type `ref`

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

### Requirement: Sections with a final untitled section
A detail page's declared sections SHALL keep their order and titles. Section titles have key
`<feature>.pages.<Page>.sections.<n>`, counting from 1. Fields that no section names SHALL follow in one final
untitled section in declaration order. The entity's create page MUST use the same sections without state fields and
computed fields, and MUST drop a section left with no fields.

#### Scenario: Product detail sections
- **WHEN** metadata is requested for the pilot model
- **THEN** `ProductDetail` has sections `Identity` (sku, name, brand, category), `Pricing and warranty` (price, warrantyMonths) and an untitled section (status, premium), and `ProductCreate` has only the sections `Identity` and `Pricing and warranty`

## ADDED Requirements

### Requirement: Computed fields read-only in metadata
On a detail page, every computed field SHALL carry `readOnly: true`, like a state field, so the renderer neither edits
nor sends it. A computed field that is not stored MUST NOT be offered as a user filter.

#### Scenario: Premium read-only on the detail page
- **WHEN** metadata is requested for the pilot model
- **THEN** in `ProductDetail` field `premium` has type `bool` and `readOnly: true`
