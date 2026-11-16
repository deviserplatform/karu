# Spec Delta

## ADDED Requirements

### Requirement: Query parameters and sql queries in the metamodel
The metamodel SHALL hold each query's parameters in declaration order (name, type or reference target, required) and
`{ param }` values as typed parameter references in its condition. A sql query SHALL be held with its file name, the
text of each declared dialect's file, its columns with types and scales, its `reads` entities, `unfiltered`,
`maxRows` and its permission roles, and without a source entity, select, condition or sort.

#### Scenario: Sample report in the metamodel
- **WHEN** the metamodel is built from the sample
- **THEN** `Catalogue.BrandSummary` is a sql query with the dialect texts `sqlite` and `postgresql`, columns brand, products and averagePrice (scale 2), reads `Catalogue.Product` and `Catalogue.Brand`, `unfiltered` true, `maxRows` 1000, roles [Manager] and the required decimal parameter `minPrice`

#### Scenario: Parameter in a condition
- **WHEN** the metamodel is built from the sample
- **THEN** `Catalogue.AllProducts` has the optional decimal parameter `maxPrice`, and its condition compares `price` with `le` against a reference to `maxPrice`, not a literal value

#### Scenario: Code-built query without parameters
- **GIVEN** a query built in code with the existing constructor
- **WHEN** it is read
- **THEN** it has no parameters, is not a sql query, and behaves as before
