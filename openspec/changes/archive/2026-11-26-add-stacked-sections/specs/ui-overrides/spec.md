# Spec Delta: ui-overrides

## ADDED Requirements

### Requirement: Section layout
A form section MAY declare `layout` with the value `grid` (the default) or `stacked`. Any other value MUST be a schema error at the value that lists the allowed values.

#### Scenario: Stacked amounts load
- **GIVEN** `OrderDetail` with a section `Amounts` that declares `layout: stacked`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no errors and no warnings

#### Scenario: Unknown layout
- **GIVEN** a section that declares `layout: columns`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `columns` listing the allowed values grid and stacked
