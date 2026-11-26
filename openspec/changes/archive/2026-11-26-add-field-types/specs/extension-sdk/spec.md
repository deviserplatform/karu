# Spec Delta: extension-sdk

## ADDED Requirements

### Requirement: Generated views read named types and short fields
The source generator SHALL read `types:` and short and typed fields from the `*.app.yaml` files supplied as AdditionalFiles, resolving names across those files as the model loader does. Generated sources for a short-form model MUST equal those for its long-form twin. Generated enums and enum labels SHALL stay per field. A name that does not resolve MUST be reported as KARUG002 at the field.

#### Scenario: Same generated sources
- **GIVEN** a model written with short and typed fields, and the same model written in long form
- **WHEN** each is compiled with the generator
- **THEN** both produce identical generated sources

#### Scenario: Optional short field
- **GIVEN** `order: Order?` on `Cart`
- **WHEN** the generator runs
- **THEN** `Cart.Order` is a nullable `RecordRef`

#### Scenario: Unresolved type name
- **GIVEN** `total: Mony` with no type, entity or value object named `Mony`
- **WHEN** the generator runs
- **THEN** compilation reports KARUG002 at the field and generates no view for that feature
