# Spec Delta

## MODIFIED Requirements

### Requirement: Table and column names
The metamodel SHALL derive storage names for managed entities: table `<feature>_<entity in snake_case>` and column
`<field in snake_case>`. Names MUST match `^[a-z][a-z0-9_]*$`; names starting with `karu_` are reserved for the platform
and MUST be rejected at load. A mapped entity takes its schema, table and column names from its storage file.

#### Scenario: Product storage names
- **WHEN** the metamodel is built for the pilot model
- **THEN** Product maps to table `catalogue_product` and `warrantyMonths` maps to column `warranty_months`

#### Scenario: Reserved table prefix
- **GIVEN** a feature folder `karu` with an entity `Migrations`
- **WHEN** the model is loaded
- **THEN** loading fails with an error saying the `karu_` table prefix is reserved

## ADDED Requirements

### Requirement: Storage properties in the metamodel
The metamodel SHALL hold, per entity, whether it is managed or mapped, and for a mapped entity its schema, table, key
column and generation, declared physical types, soft-delete strategy, delete behaviour, read-only flag and ignored
columns. Application-model types MUST NOT reference infrastructure-model types to hold them.

#### Scenario: Mapped product
- **GIVEN** `Sales.Product` mapped to `products` with id column `product_id`, `name: product_name` and `softDelete: { column: is_deleted, kind: flag }`
- **WHEN** the metamodel is built
- **THEN** the entity is mapped, its table is `products`, `id` has column `product_id`, `name` has column `product_name`, and its soft delete is a flag on `is_deleted`

#### Scenario: Layer boundary
- **WHEN** the metamodel layer boundary test runs
- **THEN** no application-model type references a type of the infrastructure model
