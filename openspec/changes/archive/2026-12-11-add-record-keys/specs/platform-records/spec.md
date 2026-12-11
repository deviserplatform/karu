# Spec Delta

## MODIFIED Requirements

### Requirement: Provider-neutral platform facts
Platform IDs SHALL be 64-bit generated integers, identity and registry names case-sensitive, and timestamps UTC at millisecond precision. SQLite stores dates as yyyy-MM-dd HH:mm:ss.fff text; PostgreSQL uses its native UTC timestamp type. Generic record references SHALL store the record's canonical key text and MUST have no foreign key to a business table; the engine SHALL validate the live target.

#### Scenario: Round-trip parity
- **GIVEN** users whose subjects differ only in case and a request with a millisecond UTC timestamp and a 64-bit record ID
- **WHEN** stored and read on either provider
- **THEN** both users remain distinct and the timestamp and IDs retain the same meaning without a polymorphic business-table foreign key

#### Scenario: String record key
- **GIVEN** an approval request on a territory with key `EU/WEST,2`
- **WHEN** it is stored and read on either provider
- **THEN** its record key reads back as `EU/WEST,2`, and the pending-approval list finds the live territory

## ADDED Requirements

### Requirement: Platform migration 7
Platform migration 7 SHALL replace `record_id` and `target_record_id` with `record_key` and `target_record_key` (text,
`COLLATE "C"` on PostgreSQL) in the approval request, approval audit, audit entry, notification and command request
tables. Each key MUST be the old id as decimal text. Indexes, uniqueness, the both-or-neither checks and a non-empty
check replacing `record_id > 0` SHALL hold on the key.

#### Scenario: Upgrade from version 6 with rows
- **GIVEN** a SQLite or PostgreSQL database at platform version 6 with an approval request and its steps, assignments and audit, audit entries with changes, a notification with a delivery, and a command request, all on record 42
- **WHEN** the runtime starts
- **THEN** the journal includes version 7, every row is kept with record key `42`, every platform foreign key still holds, and the record approvals, notifications and idempotent replay of record 42 work as before

#### Scenario: Fresh database
- **WHEN** the runtime starts on an empty database with the application migrations applied
- **THEN** the journal includes versions 1 to 7 and the five tables have `record_key` or `target_record_key` and no `record_id` or `target_record_id`

#### Scenario: Pending uniqueness on the key
- **GIVEN** a Pending request for a definition and record key `7`
- **WHEN** another Pending request for the same definition and key `7` is inserted
- **THEN** the database rejects it on both providers

#### Scenario: Upgrade in a platform schema
- **GIVEN** a PostgreSQL data source with `platformSchema` whose platform tables are at version 6 with rows
- **WHEN** the runtime starts
- **THEN** migration 7 runs in that schema, the rows keep their keys, and no table outside the platform schema changes

### Requirement: Platform migrations with foreign keys off on SQLite
On SQLite, the platform migration run SHALL turn foreign keys off before its transaction, check the foreign keys of the
platform tables before commit and fail without committing when a check finds a row, and turn foreign keys back on
afterwards, also when a script fails. A dangling foreign key in a business or legacy table of the same database SHALL NOT
stop the run.

#### Scenario: Failing script leaves foreign keys on
- **GIVEN** a SQLite database at platform version 6 and a platform migration 7 that fails after rebuilding one table
- **WHEN** the runtime starts
- **THEN** it exits 3 naming the script, the database is still at version 6 with its rows, and `PRAGMA foreign_keys` on the connection reads 1

#### Scenario: Broken reference found before commit
- **GIVEN** a platform script that leaves a row whose foreign key points at no row
- **WHEN** the runtime starts on SQLite
- **THEN** it exits 3 naming the script and the table, and nothing of the script is committed

#### Scenario: Legacy table with a dangling reference
- **GIVEN** a SQLite database whose business table holds a row whose foreign key points at no row
- **WHEN** the runtime starts
- **THEN** the platform migration run commits as usual and does not report that table
