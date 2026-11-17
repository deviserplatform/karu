# Model loading delta

## ADDED Requirements

### Requirement: Optional theme resource in model layout
The loader SHALL accept the optional manifest theme keyword and check its selected `themes/<name>/theme.css` resource under the model-themes rules. It SHALL keep schemaVersion 1 and perform the schema-version check before theme I/O. Without theme selection, existing models SHALL load unchanged; theme resources MUST remain outside application entity, query and migration definitions.

#### Scenario: Existing model without theme
- **GIVEN** a valid version-1 model with no theme key
- **WHEN** the model is loaded and built
- **THEN** its existing entities, queries, migrations and UI defaults are unchanged and no theme file is required

#### Scenario: Version error still comes first
- **GIVEN** schemaVersion 2 and a missing or invalid selected theme
- **WHEN** the model is loaded
- **THEN** it produces exactly the existing unsupported-version error and performs no theme file reads

### Requirement: Theme checks shared by CLI and runtime
Both model validation and runtime startup SHALL apply the same selected-theme syntax and safe-path checks. A valid theme SHALL not produce a stray-file warning. A rejected theme MUST prevent a partial valid build, with diagnostics following existing sorting and relative-path conventions.

#### Scenario: Same invalid declaration
- **GIVEN** an invalid selected theme
- **WHEN** the CLI validates the model and the runtime attempts startup
- **THEN** both report the same positioned theme error, the CLI exits 1, and runtime startup exits 2

#### Scenario: Sample theme loads cleanly
- **GIVEN** the sample's theme backoffice, valid CSS, existing SQL files and feature UI files with group icons
- **WHEN** the sample is loaded
- **THEN** loading succeeds without errors or warnings and database model content remains unchanged
