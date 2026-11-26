# Spec Delta: collection-commands

## MODIFIED Requirements

### Requirement: Merge and fields options
`merge` MAY map `int` or `decimal` writable child fields other than the key to `sum`, on `add` and `change` only. `fields` MAY list the writable child fields, other than the key, that the command takes, on `add` and `change` only. Without a handler, `fields` MUST include every required child field that has no `default` and is not a snapshot (KARU338).

#### Scenario: Merge on remove
- **GIVEN** `RemoveItem` with `collection: { name: lines, action: remove, merge: { quantity: sum } }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU338 at `merge`, saying only add and change merge

#### Scenario: Fields that leave a required field unfilled
- **GIVEN** `AddOrderItem` with `collection: { name: lines, action: add, fields: [quantity] }`, no handler, and OrderLine with the required field `sku`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU338 at `fields`, saying `sku` is required and no handler fills it

#### Scenario: A required snapshot is filled by the platform
- **GIVEN** `AddOrderItem` with `collection: { name: lines, action: add, fields: [quantity] }`, no handler, and OrderLine whose only other required field is `sku: { snapshot: product.sku }`
- **WHEN** the model is loaded
- **THEN** loading succeeds
