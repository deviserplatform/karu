# Spec Delta

## MODIFIED Requirements

### Requirement: Entities and fields
The metamodel SHALL hold, per feature, each entity with its qualified name `<Feature>.<Entity>` (feature
qualifier is the folder name in PascalCase) and its fields in declaration order, with type, required, unique,
min, max, enum values, precision and scale, and for a reference field its resolved target entity. Defaults MUST
be filled in (required false, unique false, decimal precision 15 and scale 2). Each feature SHALL also hold its
named queries.

#### Scenario: Product in the pilot model
- **GIVEN** the pilot model
- **WHEN** the metamodel is built
- **THEN** it contains entity `Catalogue.Product` with declared fields sku, name, brand, category, price, warrantyMonths, status, premium in that order, and `price` has precision 12 and scale 2

#### Scenario: Reference target
- **GIVEN** the pilot model
- **WHEN** the metamodel is built
- **THEN** Product's `brand` is a reference whose target is `Catalogue.Brand`, and Category's `parent` targets `Catalogue.Category`

#### Scenario: Queries in the metamodel
- **GIVEN** the pilot model
- **WHEN** the metamodel is built
- **THEN** feature `catalogue` holds queries `AllProducts` and `ActiveProducts`, both from `Catalogue.Product`

## ADDED Requirements

### Requirement: Contracts, computed fields and rules in the metamodel
The metamodel SHALL hold, per feature, its contracts in declaration order (qualified name, kind, input entity, output
type, reads). Per field it SHALL hold the computing contract and the stored flag, and per entity and command the rule
contracts in declaration order. A computed field MUST be read-only and not required. A computed field that is not
stored MUST NOT be the entity's display field.

#### Scenario: Pilot contracts built
- **GIVEN** the pilot model
- **WHEN** the metamodel is built
- **THEN** feature `catalogue` holds contracts `Catalogue.IsPremium` and `Catalogue.PremiumNeedsWarranty`, Product's `premium` is computed by `Catalogue.IsPremium` and stored, and Product has rules `Catalogue.PremiumNeedsWarranty`

#### Scenario: Display field skips a field that is not stored
- **GIVEN** an entity whose first string field is `label: { type: string, computed: ProductLabel }` and whose next string field is `sku`
- **WHEN** the metamodel is built
- **THEN** the entity's display field is `sku`
