# Spec Delta: field-conditions

## ADDED Requirements

### Requirement: Field operand
A comparison MAY take `value: { field: <path> }` to compare two fields of the same record, with `eq`, `ne`, `lt`, `le`, `gt` or `ge` only. Both paths MUST be stored fields of comparable types (KARU339 otherwise, naming both types). The comparison SHALL be false when either side is empty, in the server, the browser and SQL alike.

#### Scenario: Stock covers reservations
- **GIVEN** a Stock with `onHand` 5 and `reserved` 3
- **WHEN** `{ field: reserved, op: le, value: { field: onHand } }` is evaluated
- **THEN** it holds, and with `reserved` 6 it does not

#### Scenario: Incomparable types
- **GIVEN** `{ field: name, op: lt, value: { field: price } }` on Product, where `name` is a string and `price` a decimal
- **WHEN** the model is loaded
- **THEN** loading fails with KARU339 at `price`, naming string and decimal

#### Scenario: Operator without a field form
- **GIVEN** `{ field: name, op: contains, value: { field: sku } }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU339, saying `contains` compares with a value only

#### Scenario: Empty side
- **GIVEN** a record whose `onHand` is empty
- **WHEN** `{ field: reserved, op: ne, value: { field: onHand } }` is evaluated in the server, the browser, SQLite and PostgreSQL
- **THEN** it does not hold in any of them

#### Scenario: Shared cases
- **WHEN** the shared condition case file, with its field-operand cases, runs through the server evaluator, the browser evaluator, SQLite and PostgreSQL
- **THEN** every case gives its expected result in all four
