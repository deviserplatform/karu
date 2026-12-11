# Spec Delta

## ADDED Requirements

### Requirement: No reference to a composite-keyed entity
A reference field (`ref: <Entity>`) MUST NOT resolve to an entity that declares `key:`. The violation MUST be an
error at the reference value naming the target and saying it has a composite key and cannot be referenced.

#### Scenario: Reference to a composite entity
- **GIVEN** `OrderLine` with `key: [order, product]` and a field `line: { ref: OrderLine }` on another entity
- **WHEN** the model is loaded
- **THEN** loading fails at `OrderLine` saying it has a composite key and cannot be referenced

#### Scenario: Reference to a single-key entity still works
- **GIVEN** `Order` with a default id and a field `order: { ref: Order }` on `OrderLine`
- **WHEN** the model is loaded
- **THEN** loading succeeds
