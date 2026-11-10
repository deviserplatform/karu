# Spec Delta: extension-sdk

## ADDED Requirements

### Requirement: Value fields in contract records
A value field SHALL reach extensions as a nested object of its parts in the JSON wire record (or null), readable
through the untyped record by field and part, and as a generated read-only typed value per value object. A handler
change or subscriber write to a value field SHALL give the whole nested object, validated by the field rules.

#### Scenario: Rule reads the billing country
- **GIVEN** a rule on Customer that refuses `billing.country` `XX`, written against the generated typed record
- **WHEN** a customer with billing country `XX` is saved through the runtime and through the test helpers
- **THEN** both refuse with the rule's message, and the wire input carried `billing` as a nested object

#### Scenario: Unknown part
- **WHEN** an extension reads part `town` of `billing` through the untyped record
- **THEN** it fails with a message naming `Address`, asking "did you mean 'city'?" and listing the parts

### Requirement: Child contracts see the child
A rule or calculation of a child entity SHALL receive the child record (without the owner), not its root. Root contracts SHALL receive the root's fields only, without its collections.

#### Scenario: Root rule input
- **GIVEN** a rule on Customer, the root of `addresses`
- **WHEN** a customer with two addresses is saved
- **THEN** the rule's wire input has the customer's fields and no `addresses` key
