# Spec Delta

## MODIFIED Requirements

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

## ADDED Requirements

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
