# Spec Delta

## MODIFIED Requirements

### Requirement: Field declarations
A field SHALL declare either `type` (string, int, decimal, bool, date, datetime, enum) or `ref` (an entity
reference), and MUST NOT declare both or neither. A typed field MAY declare `required`, `unique`, `min`, `max`,
and for enum `values`. Decimal fields MAY declare `precision` (1 to 28, default 15) and `scale` (0 to precision,
default 2); other types MUST NOT declare them.

#### Scenario: Decimal with precision and scale
- **GIVEN** `price: { type: decimal, required: true, min: 0, precision: 12, scale: 2 }`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Scale on a non-decimal field
- **GIVEN** `warrantyMonths: { type: int, scale: 2 }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `scale` saying it applies to decimal fields only

#### Scenario: Enum without values
- **GIVEN** `category: { type: enum }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `category` saying an enum field needs `values`

#### Scenario: Neither type nor ref
- **GIVEN** `brand: { required: true }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `brand` saying a field declares either `type` or `ref`
