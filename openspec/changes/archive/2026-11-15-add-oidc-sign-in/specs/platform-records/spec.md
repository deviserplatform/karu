## MODIFIED Requirements

### Requirement: Persisted sign-in identity
A successful sign-in SHALL create or refresh one user keyed by stable subject, with first_seen_at preserved and last_seen_at refreshed. The dev subject MUST be dev:<exact configured name> with display_name the name and email null; a provider subject MUST be oidc:<issuer>|<sub>. Enumerating dev users or reading an anonymous session MUST NOT provision users. Approval references SHALL use the persisted user ID, not a display name.

#### Scenario: First and subsequent sign-in
- **GIVEN** manager.dev has never signed in
- **WHEN** the session is read, then manager.dev signs in twice
- **THEN** the read creates no user, sign-in creates exactly one subject dev:manager.dev, the second sign-in preserves its ID and first_seen_at, and last_seen_at is refreshed

#### Scenario: User persistence failure
- **GIVEN** the user upsert cannot commit
- **WHEN** a known dev user signs in
- **THEN** no successful sign-in cookie is issued

## ADDED Requirements

### Requirement: Stored user roles
Each sign-in SHALL replace the user's rows in `karu_user_role` (user id and role, unique together) with the roles of
that sign-in, in the transaction that upserts the user. A role MUST be nonempty and never `System`. Role names SHALL be
compared case-sensitively on every provider. Nothing else MAY write the table.

#### Scenario: Roles replaced
- **GIVEN** a user stored with roles Manager and Sales
- **WHEN** the user signs in with roles Sales and Support
- **THEN** the table holds exactly Sales and Support for that user, on SQLite and PostgreSQL

#### Scenario: Concurrent sign-ins of one user
- **GIVEN** two sign-ins of one new subject at the same time with different roles
- **WHEN** both commit
- **THEN** there is one user, and its stored roles are exactly those of one of the two sign-ins, on SQLite and PostgreSQL

#### Scenario: System refused by the table
- **WHEN** a row with role `System` or an empty role is inserted directly
- **THEN** the database refuses it on SQLite and PostgreSQL

#### Scenario: Case kept
- **GIVEN** users stored with roles `Manager` and `manager`
- **WHEN** users with role `Manager` are listed
- **THEN** only the first is listed, on SQLite and PostgreSQL

### Requirement: Platform migration 5
Platform migration 5 SHALL add `karu_user_role` with a foreign key to `karu_user`, its checks and an index by role, on
SQLite and PostgreSQL, and change no existing table or row. It runs once at startup like migrations 1 to 4.

#### Scenario: Upgrade with history
- **GIVEN** a database at platform migration 4 with users, approvals and notifications
- **WHEN** the runtime starts
- **THEN** `karu_platform_migrations` includes version 5, `karu_user_role` exists and is empty, and every existing row is unchanged

#### Scenario: Signed in before the upgrade
- **GIVEN** manager.dev signed in before migration 5
- **WHEN** a product is created after the upgrade and before manager.dev signs in again
- **THEN** manager.dev gets no assignment, and after its next sign-in a new product assigns it
