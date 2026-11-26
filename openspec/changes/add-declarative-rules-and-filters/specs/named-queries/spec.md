# Spec Delta: named-queries

## ADDED Requirements

### Requirement: Field operand in query conditions
A query `where` MAY use the field operand `{ field: <path> }` with paths of the query's source, including reference paths. The comparison SHALL compile to a comparison of two columns, with the joins of both paths, on every provider.

#### Scenario: Low stock
- **GIVEN** a query from Stock with `where: { field: reserved, op: ge, value: { field: onHand } }` and stocks (onHand 5, reserved 5) and (onHand 5, reserved 1)
- **WHEN** a client requests the query on SQLite and on PostgreSQL
- **THEN** both return the first stock only, with `total` 1

#### Scenario: Reference path operand
- **GIVEN** a query from OrderLine with `where: { field: unitPrice, op: lt, value: { field: product.price } }`
- **WHEN** the query is compiled
- **THEN** the SQL joins Product once and compares the two columns
