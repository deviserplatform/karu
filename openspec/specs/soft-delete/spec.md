# soft-delete Specification

## Purpose
Makes every delete recoverable (ADR-0022): each entity carries a platform `deletedAt` field, every read the
platform compiles sees only live records, and unique values are unique among live records only.

## Requirements

### Requirement: Platform deletedAt field
Every managed entity SHALL have a platform field `deletedAt` of type datetime (UTC), nullable and read-only, placed
directly after `id` and stored in column `deleted_at`. A record is live while `deletedAt` is null. A mapped entity has
no `deletedAt` field; its storage file's soft-delete strategy decides which rows are live.

#### Scenario: Product fields
- **WHEN** the metamodel is built for the pilot model
- **THEN** `Catalogue.Product` has `id` first and `deletedAt` second, typed datetime, not required and read-only, mapped to column `deleted_at`

#### Scenario: Mapped entity fields
- **GIVEN** `Sales.Order` mapped with `softDelete: { column: CancelledAt, kind: timestamp }`
- **WHEN** the metamodel is built
- **THEN** `Sales.Order` has `id` first, followed by its declared fields, and no field `deletedAt`

### Requirement: deletedAt is reserved
A field MUST NOT be declared with the name `deletedAt`; doing so MUST be an error at the field name saying the
platform provides it.

#### Scenario: Declared deletedAt
- **GIVEN** an entity declaring `deletedAt: { type: datetime }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `deletedAt` saying the platform provides the deletedAt field

### Requirement: deletedAt not exposed
Responses of the data, query and lookup endpoints MUST NOT contain `deletedAt`, and the default UI MUST NOT show
it. A create request that contains `deletedAt` MUST be rejected with code `readOnly` on that field.

#### Scenario: List item keys
- **WHEN** a client lists products
- **THEN** no item has a key `deletedAt`

#### Scenario: Client sends deletedAt
- **WHEN** a client posts a product with `deletedAt` `"2026-10-29T10:00:00Z"`
- **THEN** the response is 422 with code `readOnly` on `deletedAt`

### Requirement: Reads see live records only
Every list, count, named query, lookup, reference check and uniqueness check the platform compiles MUST exclude
records that are not live: a set `deletedAt` for managed entities, and the soft-delete strategy for mapped ones. The
condition MUST apply to the root entity before any other condition, and no request parameter can remove it.

#### Scenario: Deleted product not listed
- **GIVEN** three products, one of which has `deletedAt` set by SQL
- **WHEN** a client lists products and runs `AllProducts`
- **THEN** both return two items and `total` 2

#### Scenario: Flagged mapped product not listed
- **GIVEN** mapped `Sales.Product` with a flag soft delete on `is_deleted` and three products, one with `is_deleted` true
- **WHEN** a client lists products and looks up products by name
- **THEN** both return two items

### Requirement: Unique among live records
A unique field SHALL be unique among live records only. For a managed entity its index MUST be a partial unique index
covering rows whose `deleted_at` is null, so a deleted record does not block its value. Mapped entities are checked by
the platform, as storage-mapping describes.

#### Scenario: Reuse a deleted SKU
- **GIVEN** a product with SKU `TV-55-OLED` whose `deletedAt` is set
- **WHEN** a client posts a new product with SKU `TV-55-OLED`
- **THEN** the response is 201

#### Scenario: Live SKU still unique
- **GIVEN** a live product with SKU `TV-55-OLED`
- **WHEN** a client posts a new product with SKU `TV-55-OLED`
- **THEN** the response is 422 with code `unique` on `sku`

### Requirement: Delete keeps the row
Deleting a record of a managed entity SHALL set its `deletedAt` to the current UTC time and change nothing else. The
row MUST stay in its table, and from then on every compiled read treats it as deleted. A mapped entity deletes as its
storage file's delete strategy says.

#### Scenario: Row kept after delete
- **GIVEN** product 7 with SKU `TV-55-OLED`
- **WHEN** a permitted caller deletes product 7
- **THEN** the `catalogue_product` row with id 7 still exists with SKU `TV-55-OLED` and a non-null `deleted_at` near the current UTC time, and listing products does not return it

#### Scenario: Deleted SKU free again
- **GIVEN** product 7 with SKU `TV-55-OLED`, deleted through the API
- **WHEN** a client posts a new product with SKU `TV-55-OLED`
- **THEN** the response is 201
