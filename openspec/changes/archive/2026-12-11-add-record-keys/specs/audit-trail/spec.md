# Spec Delta

## MODIFIED Requirements

### Requirement: Audit tables
The runtime platform migration sequence SHALL add `karu_audit_entry` and `karu_audit_change` on SQLite and PostgreSQL.
An entry holds entity type, record key, action (`Created`, `Updated`, `Deleted`, `Command`), command name, actor kind
(`User`, `System`, `Unidentified`), user, cause entry, model commit and UTC time. A change holds its entry, field name,
old and new value and erasure time.

#### Scenario: Fresh database
- **WHEN** the runtime starts on an empty SQLite or PostgreSQL database with the application migrations applied
- **THEN** `karu_platform_migrations` includes versions 1 and 2, and both audit tables exist with their checks and indexes

#### Scenario: Existing approval tables
- **GIVEN** a database where platform migration 1 was applied by an earlier runtime
- **WHEN** the runtime starts
- **THEN** migration 2 runs before any later platform migration, and the approval tables and rows are unchanged

#### Scenario: Audit of a string-keyed record
- **GIVEN** territory `EU/WEST`
- **WHEN** a client updates it
- **THEN** one audit entry holds record key `EU/WEST` with its changed fields
