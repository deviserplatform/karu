## ADDED Requirements

### Requirement: Identity adapter base
The SDK SHALL provide an identity adapter base class with one synchronous map method. It takes the issuer, the subject,
the ID token claims as type and value pairs in token order, and the roles the model declares, and returns roles and an
optional display name and email. It MUST NOT expose settings, services, connections or the model.

#### Scenario: Adapter compiles against the SDK alone
- **GIVEN** a class `MapGroups` deriving from the identity adapter base that maps claim `groups` value `g-42` to role `Manager`
- **WHEN** its map method is called with claims `groups: g-42` and `groups: g-7`
- **THEN** it compiles against the SDK alone and returns roles `["Manager"]` with no display name or email

#### Scenario: Claims in token order
- **GIVEN** an ID token with `groups` values `b` then `a`
- **WHEN** the adapter reads the claims
- **THEN** it sees `b` before `a`, each as its own pair
