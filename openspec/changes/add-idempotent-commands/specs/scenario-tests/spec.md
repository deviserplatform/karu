# Spec Delta: scenario-tests

## ADDED Requirements

### Requirement: Count expectation
A scenario's `expect` MAY contain `count`, a map from entity names to whole numbers of zero or more. The scenario SHALL fail when the number of live records of a named entity after the `when` steps differs, reporting the expected and actual numbers. Entity names SHALL resolve as in other expectations, and an unknown name MUST be a scenario rule error.

#### Scenario: One order after a replay
- **GIVEN** a scenario whose `when` runs `Checkout` twice with the same `requestKey`
- **WHEN** it expects `count: { Order: 1 }`
- **THEN** the scenario passes

#### Scenario: Wrong count
- **GIVEN** a scenario that creates two customers
- **WHEN** it expects `count: { Customer: 1 }`
- **THEN** the scenario fails, saying 1 live Customer was expected and 2 were found
