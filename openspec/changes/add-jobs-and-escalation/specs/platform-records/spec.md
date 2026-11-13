# Spec Delta

## ADDED Requirements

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
