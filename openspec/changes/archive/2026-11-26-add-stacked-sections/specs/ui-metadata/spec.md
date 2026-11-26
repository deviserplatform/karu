# Spec Delta: ui-metadata

## ADDED Requirements

### Requirement: Section layout in metadata
Every section in the metadata SHALL carry `layout`: the declared value, or `grid` when the section declares none or is the final untitled section. A create page MUST keep the layout of each section it copies from the detail page.

#### Scenario: Amounts section
- **GIVEN** `OrderDetail` with a stacked section `Amounts` and an untitled section of the remaining fields
- **WHEN** the metadata is read
- **THEN** `Amounts` has `layout` `stacked` and the untitled section has `layout` `grid`
