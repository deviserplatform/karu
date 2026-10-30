# Spec Delta

## MODIFIED Requirements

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
