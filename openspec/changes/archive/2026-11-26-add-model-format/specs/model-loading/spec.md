# Spec Delta: model-loading

## ADDED Requirements

### Requirement: Application-wide types
`app.yaml` MAY declare `types:` with the same entries as a feature's `types:`. A field in any feature SHALL resolve a bare type name to the feature's own type, else to the application type. A feature type, entity or value object MUST NOT have the name of an application type (KARU331 at the feature's declaration). A type of a feature is still referenced as `Feature.Name`.

#### Scenario: Money for every feature
- **GIVEN** `app.yaml` with `types: { Money: { type: decimal, precision: 12, scale: 2, min: 0 } }` and the sales field `total: Money`
- **WHEN** the model is loaded
- **THEN** loading succeeds and `total` is a required decimal with precision 12, scale 2 and minimum 0

#### Scenario: A clash with an application type
- **GIVEN** the application type `Money` and a catalogue type `Money`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU331 at the catalogue type `Money`

### Requirement: Application-wide types in the generator
The source generator SHALL resolve application types when `app.yaml` is among its AdditionalFiles, and SHALL report KARUG002 naming `app.yaml` when a used type is missing.

#### Scenario: Missing app.yaml
- **GIVEN** a sales file with `total: Money`, where `Money` is an application type, and AdditionalFiles without `app.yaml`
- **WHEN** the generator runs
- **THEN** it reports KARUG002 at `Money`, saying to include `app.yaml` as AdditionalFiles
