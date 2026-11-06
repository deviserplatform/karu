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
A successful dev sign-in SHALL create or refresh one user keyed by stable subject, with first_seen_at preserved and last_seen_at refreshed. The dev subject MUST be dev:<exact configured name>, display_name the name and email null. Enumerating dev users or reading an anonymous session MUST NOT provision users. Approval references SHALL use the persisted user ID, not a display name.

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
Platform IDs SHALL be 64-bit generated integers, identity and registry names case-sensitive, and timestamps UTC at millisecond precision. SQLite stores dates as yyyy-MM-dd HH:mm:ss.fff text; PostgreSQL uses its native UTC timestamp type. Generic record IDs MUST have no foreign key to a business table; the engine SHALL validate the live target.

#### Scenario: Round-trip parity
- **GIVEN** users whose subjects differ only in case and a request with a millisecond UTC timestamp and a 64-bit record ID
- **WHEN** stored and read on either provider
- **THEN** both users remain distinct and the timestamp and IDs retain the same meaning without a polymorphic business-table foreign key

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
