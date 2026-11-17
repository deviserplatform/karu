# Model traceability delta

## MODIFIED Requirements

### Requirement: Commit shown in the UI
The renderer SHALL show the first 12 characters of the model commit, plus the `-dirty` suffix when present, in the app shell's bottom status-bar footer, with the full value available as a tooltip. The existing footer-commit test identifier MUST remain on the stamp.

#### Scenario: Footer stamp
- **GIVEN** a model commit `3f9c2a1b7d4e5f60718293a4b5c6d7e8f9012345`
- **WHEN** a user opens any page
- **THEN** the status-bar footer shows `model 3f9c2a1b7d4e`

#### Scenario: Dirty stamp preserved
- **GIVEN** model commit `3f9c2a1b7d4e5f60718293a4b5c6d7e8f9012345-dirty`
- **WHEN** any page is shown in either mode or viewport
- **THEN** footer-commit shows `model 3f9c2a1b7d4e-dirty` and its tooltip holds the full value
