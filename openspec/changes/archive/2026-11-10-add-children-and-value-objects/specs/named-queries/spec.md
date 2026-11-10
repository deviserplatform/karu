# Spec Delta: named-queries

## MODIFIED Requirements

### Requirement: Field paths
A path SHALL be a field of the `from` entity, or a reference field followed by `.` and a path in the referenced
entity, to any depth, and MAY end with a value field followed by `.` and one of its parts. Every path in `select`,
`where` and `orderBy` MUST resolve at load; an unresolved segment MUST be an error at the path naming the entity or
value object searched, with a did-you-mean hint.

#### Scenario: Misspelt segment
- **GIVEN** a query from `Product` selecting `brand.nme`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `brand.nme` saying `Brand` has no field `nme` and asking "did you mean 'name'?"

#### Scenario: Path through a non-reference field
- **GIVEN** a query from `Product` selecting `price.amount`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `price.amount` saying `price` is not a reference

#### Scenario: Two-level path
- **GIVEN** a query from `Product` selecting `category.parent.name`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Value object part
- **GIVEN** a query from `Customer` selecting `billing.city`, and a query selecting `billing.town`
- **WHEN** the model is loaded
- **THEN** the first resolves; the second fails at `billing.town` saying `Address` has no field `town` and asking "did you mean 'city'?"
