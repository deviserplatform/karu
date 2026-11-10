# Spec Delta

## MODIFIED Requirements

### Requirement: Contract declaration
A feature MAY declare `contracts`, keyed by PascalCase name; each SHALL declare `kind`: `calculation`, `rule`,
`commandHandler`, `eventHandler`, `approverResolver` or `rowFilter` (which declares `entity`). Calculations, rules
and approver resolvers declare `input`, a same-feature entity; approver resolvers declare no `event`. Only a
calculation declares `output`, and it MUST (string, int, decimal, bool, date or datetime). Names MUST be unique
within the feature. Violations use KARU901.

#### Scenario: Contracts load
- **GIVEN** contracts `IsPremium: { kind: calculation, input: Product, output: bool }` and `PremiumNeedsWarranty: { kind: rule, input: Product }`
- **WHEN** the model is loaded and the metamodel built
- **THEN** feature `catalogue` holds contracts `Catalogue.IsPremium` (calculation, input `Catalogue.Product`, output bool) and `Catalogue.PremiumNeedsWarranty` (rule) in that order

#### Scenario: Calculation without output
- **GIVEN** a contract `{ kind: calculation, input: Product }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU901 at the contract name, saying a calculation declares `output`

#### Scenario: Rule with output
- **GIVEN** a contract `{ kind: rule, input: Product, output: bool }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU901 at `output`, saying a rule has no output

#### Scenario: Input in another feature
- **GIVEN** a contract in feature `catalogue` with `input: Orders.Order`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU901 at `Orders.Order`, saying a contract's input is an entity of its own feature

#### Scenario: Unknown kind
- **GIVEN** a contract with `kind: handler`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `handler` listing `calculation`, `rule`, `commandHandler`, `eventHandler`, `approverResolver` and `rowFilter`

#### Scenario: Contract named like an entity
- **GIVEN** an entity `Product` and a contract `Product` in the same feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the contract name saying `Product` is already an entity in this feature
