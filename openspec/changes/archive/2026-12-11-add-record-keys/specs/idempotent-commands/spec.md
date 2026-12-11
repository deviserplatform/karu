# Spec Delta

## ADDED Requirements

### Requirement: Requests keyed by the record key
A stored command request SHALL identify its record by the record's canonical key, so idempotent commands work on
records with integer, uuid and string keys alike.

#### Scenario: Idempotent command on a string-keyed record
- **GIVEN** an idempotent command `Close` on `Sales.Territory` with input `requestKey`
- **WHEN** its caller runs `Close` on territory `EU/WEST` with `requestKey: k1` twice
- **THEN** both answers are 200, the handler ran once, and one command request holds record key `EU/WEST`
