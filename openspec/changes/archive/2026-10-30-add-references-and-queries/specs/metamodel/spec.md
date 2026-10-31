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
- **THEN** it contains entity `Catalogue.Product` with declared fields sku, name, brand, category, price, warrantyMonths, status in that order, and `price` has precision 12 and scale 2

#### Scenario: Reference target
- **GIVEN** the pilot model
- **WHEN** the metamodel is built
- **THEN** Product's `brand` is a reference whose target is `Catalogue.Brand`, and Category's `parent` targets `Catalogue.Category`

#### Scenario: Queries in the metamodel
- **GIVEN** the pilot model
- **WHEN** the metamodel is built
- **THEN** feature `catalogue` holds queries `AllProducts` and `ActiveProducts`, both from `Catalogue.Product`
