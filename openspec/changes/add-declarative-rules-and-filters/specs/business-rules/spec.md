# Spec Delta: business-rules

## ADDED Requirements

### Requirement: Rules written in YAML
A `rules` item MAY be a map `{ name, require, field, message }` instead of a contract name. `require` is a condition on the record, `field` (optional) the field the error is reported on, and `message` the error text. The name MUST be unique among the item's rules and the feature's contracts, and `field` a field of the entity (KARU904).

#### Scenario: YAML rule loads
- **GIVEN** Stock with `rules: [{ name: StockCovered, require: { field: reserved, op: le, value: { field: onHand } }, field: reserved, message: Reserved stock cannot exceed stock on hand. }]`
- **WHEN** the metamodel is built
- **THEN** `Catalogue.Stock` has the rule `Catalogue.StockCovered` with that condition, field and message, and no contract

#### Scenario: Name taken by a contract
- **GIVEN** a YAML rule named `ValidStock` and a contract `ValidStock`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU904 at the rule's `name`, saying the name is a contract

### Requirement: When YAML rules run
A YAML rule SHALL run where a rule contract in its place would run, in the same list order, after the field checks and calculations, in the save's transaction. It fails when its condition does not hold, and gives the error body of a rule contract: code `rule`, its `field` or null, and its `message`. It MUST NOT need an extension.

#### Scenario: Rule refuses an update
- **GIVEN** Stock 4 with onHand 5 and reserved 3, and the rule `StockCovered`
- **WHEN** a client sets reserved to 6
- **THEN** the response is 422 with `{ "field": "reserved", "code": "rule", "message": "Reserved stock cannot exceed stock on hand." }` and stock 4 is unchanged

#### Scenario: Mixed rule kinds keep their order
- **GIVEN** Product with `rules: [PremiumNeedsWarranty, { name: SomeWarranty, require: { field: warrantyMonths, op: ge, value: 1 }, message: Every product needs a warranty. }]`, where both fail
- **WHEN** a client posts the Product
- **THEN** the 422 body holds the contract's error, then the YAML rule's record-level error

#### Scenario: Scenario expectation by name
- **GIVEN** a scenario that expects `errors: [{ rule: StockCovered }]`
- **WHEN** the command it runs breaks the YAML rule
- **THEN** the case passes
