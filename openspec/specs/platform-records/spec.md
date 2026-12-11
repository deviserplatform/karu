# platform-records Specification

## Purpose
Owns durable platform identities, model registries and approval storage independently of application entity schemas, with the same integrity guarantees on SQLite and PostgreSQL.

## Requirements

### Requirement: Versioned platform migrations
The runtime MUST apply versioned platform SQL migrations before synchronizing registries or serving requests. Platform migrations SHALL have a separate journal, serialize concurrent startup, and run transactionally. A failed migration MUST prevent startup and leave neither partial schema nor its journal entry. Application migrations MUST remain operator-applied.

#### Scenario: Fresh and repeated startup
- **GIVEN** a database with all application migrations applied and no platform tables
- **WHEN** the runtime starts twice on SQLite or PostgreSQL
- **THEN** the platform tables and journal are created once, registry synchronization succeeds twice, and no application script is applied by startup

#### Scenario: Failed platform migration
- **GIVEN** a platform script that fails after creating a table
- **WHEN** the runtime starts
- **THEN** it exits 3 naming the platform script, serves nothing, and the script's schema changes and journal entry are absent

#### Scenario: Concurrent startup
- **GIVEN** two runtime instances starting against the same migrated application database
- **WHEN** both initialize the platform schema
- **THEN** they serialize initialization and observe one applied entry per platform script without duplicate registry rows

### Requirement: Platform migrations in the platform schema
On a PostgreSQL data source with `platformSchema`, the platform tables and the platform journal SHALL be created in that schema, with the same scripts and checksums as without it.

#### Scenario: Fresh and repeated startup in a platform schema
- **GIVEN** a PostgreSQL database with all application migrations applied and a data source with `platformSchema: karu`
- **WHEN** the runtime starts twice
- **THEN** the platform tables and journal are created once in `karu`, and the journal's checksums equal those of a database without a platform schema

### Requirement: Normalized approval storage
Platform storage MUST contain the six shared/approval tables in platform-tables.md, preserving their keys and relationships. Request status SHALL be Pending, Approved, Rejected or Cancelled; step status Waiting, Active, Approved, Skipped or Cancelled; assignment status Pending, Approved, Rejected or Cancelled. Platform records MUST NOT acquire deletedAt, and historical rows MUST NOT be deleted by model synchronization.

#### Scenario: Open-run and assignment uniqueness
- **GIVEN** a pending request for a definition and record
- **WHEN** another pending request for the same pair, duplicate step number, duplicate step/approver pair, invalid status, or broken platform foreign key is inserted
- **THEN** database constraints reject it on both providers

#### Scenario: Later run retains history
- **GIVEN** a terminal request for a definition and record
- **WHEN** the record leaves and re-enters the trigger state
- **THEN** a new run can be inserted with a different ID and the old run remains unchanged

### Requirement: Registry synchronization and rename preservation
Startup SHALL synchronize entity types and approval definitions from the metamodel, preserve registry IDs and historical rows, and update names using registry-only renamedFrom hints. A definition's entity type SHALL be reached through its registry row, not duplicated on requests. Ambiguous renames or rebinding a historical definition to another entity type MUST fail startup without partial registry changes.

#### Scenario: Registry rename
- **GIVEN** a registry row for Catalogue.ItemApproval and historical requests referencing it
- **WHEN** startup loads ProductApproval with renamedFrom ItemApproval on the same entity
- **THEN** the existing row is renamed, its ID and historical request links remain, and subsequent startup with the retained hint is idempotent

#### Scenario: Entity registry rename without table migration
- **GIVEN** a registry row Catalogue.Item and an already-compatible application schema for Catalogue.Product
- **WHEN** startup synchronizes Product with renamedFrom Item
- **THEN** the registry ID survives and no business table is renamed by registry synchronization

#### Scenario: Registry collision
- **GIVEN** different registry IDs already exist for both the old and new names
- **WHEN** a rename attempts to merge them
- **THEN** startup exits 3 with registryConflict and rolls back registry synchronization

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

### Requirement: Scoped append-only audit
Approval lifecycle actions, each decision and every successful completion-pipeline write SHALL append transactional audit rows recording request, action, acting identity, UTC time, starting and executing model commits, and applicable comment, command and target. Audit storage MUST NOT include credentials or unrestricted record/input payloads. General CRUD auditing is not required by this capability.

#### Scenario: Audited completion
- **GIVEN** a final approval runs a command whose subscriber writes another record
- **WHEN** the decision commits
- **THEN** append-only audit entries identify the deciding user, comment, completion command and subscriber write targets within that approval run

#### Scenario: Audit failure
- **GIVEN** the audit writer fails during approval completion
- **WHEN** the decision is attempted
- **THEN** the decision, command, subscriber writes and all new audit rows roll back together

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

### Requirement: Trigger snapshots survive model changes
A request SHALL snapshot its trigger field and trigger state in addition to its starting model_commit. State-exit cancellation MUST use those snapshots and registry identity, even if the current approval definition was removed or its trigger changed. It MUST NOT execute historical model code or rewrite the starting commit.

#### Scenario: Old definition removed
- **GIVEN** a pending request started in Submitted and a new deployment removes its approval definition
- **WHEN** a permitted command moves the live target out of Submitted
- **THEN** the historical request and outstanding work are cancelled transactionally using its stored trigger snapshot

### Requirement: Step eligibility survives definition changes
Each step SHALL snapshot whether its source is a role or resolver and, for a role source, the required role name. Pending-list and decision eligibility MUST use these snapshots and current configured identity, not a changed or removed definition. Resolver assignments retain their snapshotted subjects without rerunning the resolver.

#### Scenario: Pending list after definition removal
- **GIVEN** a pending Manager assignment and a new deployment removing its definition, while its assignee remains a configured Manager with record read permission
- **WHEN** the assignee lists approvals and attempts a decision
- **THEN** the assignment remains visible and the decision returns modelChanged without executing completion logic

### Requirement: Platform migration 4
Platform migration 4 SHALL add `karu_job_run` and, on existing tables, nullable escalation columns on
`karu_approval_step` (duration, role, due time, escalated time), an assignment `source` of `Approver` or `Escalation`
defaulting to `Approver`, and the audit action `Escalated`, on SQLite and PostgreSQL. Existing rows MUST keep their
values and ids, and the migration MUST run once in the platform initialization transaction.

#### Scenario: Upgrade with history
- **GIVEN** a database where platform migrations 1 to 3 were applied and approval requests, assignments and audit entries exist
- **WHEN** the runtime starts
- **THEN** migration 4 runs, every existing assignment has source `Approver`, every existing step has no escalation, the audit rows and ids are unchanged, and a new audit row gets an id above the old ones

#### Scenario: Checks on new columns
- **GIVEN** a migrated database
- **WHEN** an assignment with source `Delegate`, an audit action `Reassigned`, a job run with status `Done`, or a finished run with status `Running` is inserted
- **THEN** database constraints reject it on both providers

### Requirement: Escalation snapshots survive definition changes
A step's escalation duration, role and due time SHALL be stored when it activates, and an escalation assignment's
eligibility MUST use the stored role and current configured identity, not a changed or removed definition.

#### Scenario: Escalation role changed later
- **GIVEN** an escalation assignment for Admin on a step whose definition is later changed to escalate to Finance
- **WHEN** the Admin lists pending approvals
- **THEN** the assignment remains listed, and a decision returns modelChanged because the run's model commit differs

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
