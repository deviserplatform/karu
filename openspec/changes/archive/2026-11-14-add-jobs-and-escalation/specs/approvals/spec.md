# Spec Delta

## MODIFIED Requirements

### Requirement: Approval declarations
A feature SHALL support approvals keyed by unique PascalCase element names, each with on, trigger.enters, a nonempty ordered steps list, onApproved and onRejected. Each step SHALL have a unique name, exactly one role or resolver approver source, a rule of any, all or {atLeast: positive integer}, and optional ADR-0002 when and escalate. Unknown keys including delegation and reassignment MUST be errors.

#### Scenario: Ordered conditional approval
- **GIVEN** OrderApproval on Order, trigger Submitted, a Manager step with rule any and a Finance step with rule {atLeast: 2} and when total ge 5000.00
- **WHEN** the model loads
- **THEN** the ordered steps and typed condition load successfully without embedding procedural logic in YAML

#### Scenario: Unsupported escalation
- **GIVEN** a step containing escalate: {after: P3D, to: {resolver: AccountManagerOf}}
- **WHEN** the model loads
- **THEN** a positioned schema diagnostic rejects resolver and lists role as the supported key of to

### Requirement: Step progression
The engine SHALL consider steps in order, evaluate when on the current transaction's record at activation, mark false steps Skipped, and activate only one eligible step at a time. any requires one approval, all every snapshotted original assignment, and atLeast n at least n distinct original approvals. First rejection SHALL terminate the request regardless of rule. Empty or insufficient eligible sets MUST fail activation, not approve vacuously.

#### Scenario: Two required approvals
- **GIVEN** an active step with three distinct assignees and rule {atLeast: 2}
- **WHEN** the first assignee approves and then the second approves
- **THEN** the first decision leaves the step active, the second approves it, remaining pending assignments are Cancelled, and the next step is considered once

#### Scenario: All and any rules
- **GIVEN** otherwise identical steps with two assignees, one using all and one any
- **WHEN** one assignee approves in each run
- **THEN** the all run remains pending and the any run progresses

#### Scenario: Every step skipped
- **GIVEN** all step conditions are false
- **WHEN** a record enters the trigger state
- **THEN** every step is Skipped, onApproved runs immediately with an empty comment, and any completion failure rolls back the triggering write

#### Scenario: First rejection
- **GIVEN** a step with prior approvals and one still-pending assignment
- **WHEN** that assignee rejects
- **THEN** the request is Rejected, the active step is Cancelled, all remaining pending assignments and waiting steps are Cancelled, and onRejected runs once

#### Scenario: All rule after escalation
- **GIVEN** an escalated step with rule all, two original assignees and one escalation assignee
- **WHEN** both original assignees approve
- **THEN** the step is approved without the escalation assignee's decision, and that assignment is Cancelled

### Requirement: Approver eligibility and snapshots
Role resolution SHALL use persisted users still configured in the dev identity with the required current role. Resolver results SHALL be distinct stable subjects of persisted, currently configured users. Only activation and escalation create assignments; later sign-ins MUST NOT change an active snapshot. Decisions SHALL recheck current role for role assignments and current configured identity for resolver assignments; resolvers MUST NOT be rerun to rewrite active assignments.

#### Scenario: Unsigned-in and newly signed-in users
- **GIVEN** two configured Managers but only one has signed in at activation
- **WHEN** the other signs in later
- **THEN** only the first has an assignment in that step; the other may be assigned at a later step's activation

#### Scenario: Role revoked
- **GIVEN** an assignment to a Manager who loses that role in the current dev identity
- **WHEN** the user lists pending approvals or attempts its decision
- **THEN** the list omits it and the decision is 403 forbidden with no changes

#### Scenario: Resolver results validated
- **GIVEN** a resolver returns repeated subjects, an empty set, or an unknown/unprovisioned subject
- **WHEN** its step activates
- **THEN** duplicates count once, an empty/insufficient set returns 422 approvalUnavailable, and an unknown/unprovisioned subject fails as 500 extensionFailed with the whole write rolled back

## ADDED Requirements

### Requirement: Escalation checked at load
A step's `escalate` SHALL be `{ after, to: { role } }`. `after` MUST be an ISO 8601 duration of days, hours and minutes
only (no years, months, weeks or seconds) of at least PT1M. The role MUST be a declared application role other than
System and other than the step's own role, and when access checks are on it MUST be allowed to read the approval's
entity. Violations are KARU821 errors at the value.

#### Scenario: Escalation loads
- **GIVEN** ManagerReview with `escalate: { after: P2D, to: { role: Admin } }` and Admin in Product's read permission
- **WHEN** the model loads
- **THEN** the step's escalation holds two days and the role Admin

#### Scenario: Month duration
- **GIVEN** `escalate: { after: P1M, to: { role: Admin } }`
- **WHEN** the model loads
- **THEN** KARU821 at `P1M` says to write days, hours and minutes, for example P30D

#### Scenario: Role that cannot read the record
- **GIVEN** an escalation to Finance and a Product read permission without Finance
- **WHEN** the model loads
- **THEN** KARU821 at `Finance` says Finance may not read Catalogue.Product, so its approvers could not decide

#### Scenario: Same role as the step
- **GIVEN** a Manager step with `escalate: { after: P1D, to: { role: Manager } }`
- **WHEN** the model loads
- **THEN** KARU821 at the role says escalation must name another role than the step's approvers

### Requirement: Escalation snapshot at activation
When a step with `escalate` becomes Active, it SHALL store the duration, the escalation role and its due time (the
activation time plus the duration) with the step. Escalation MUST use these snapshots, never the current definition.
A step without `escalate` stores none and never escalates.

#### Scenario: Due time
- **GIVEN** ManagerReview with `after: P2D` and a test clock at 2026-11-13T09:00:00Z
- **WHEN** a product enters Draft and the step activates
- **THEN** the step's escalation is due at 2026-11-15T09:00:00Z with role Admin

#### Scenario: Step decided in time
- **GIVEN** a step due at 2026-11-15T09:00:00Z that the Manager approves at 2026-11-14T10:00:00Z
- **WHEN** the escalation job runs at 2026-11-16T00:00:00Z
- **THEN** nothing is escalated, audited or notified

### Requirement: Overdue steps escalate once
The escalation job SHALL find Active steps of Pending requests whose due time has passed and that have not escalated,
and escalate each. A step MUST escalate at most once, even when runs overlap a decision, a cancellation or another
host's run. A request started under another model commit than the running one MUST NOT be escalated.

#### Scenario: Overdue step escalates
- **GIVEN** a step due at 2026-11-15T09:00:00Z with manager.dev's assignment, and owner.dev (role Admin) signed in
- **WHEN** the escalation job runs at 2026-11-15T09:01:00Z
- **THEN** owner.dev gets a Pending assignment on that step, manager.dev keeps theirs, and the step is marked escalated

#### Scenario: Second run does nothing
- **GIVEN** a step that escalated on the previous run
- **WHEN** the escalation job runs again
- **THEN** no assignment, audit entry or notification is added

#### Scenario: Decision races escalation
- **GIVEN** an overdue step whose last original assignee approves while the escalation job runs
- **WHEN** both reach the write gate on SQLite or PostgreSQL
- **THEN** either the step escalates first and the approval then completes it, or the step completes first and is never escalated; no assignment is added to a step that is no longer Active

#### Scenario: Run of an older model
- **GIVEN** an overdue step of a request whose model commit differs from the running one
- **WHEN** the escalation job runs
- **THEN** the step is not escalated

### Requirement: Escalation in one transaction
Each step's escalation SHALL commit its new assignments, the escalated mark, one approval audit entry with action
`Escalated` and actor kind `System` without a user, and the notifications of its `escalated` rules in one transaction.
If any part fails, none of it commits, the failure is logged and the step is tried again on the next run.

#### Scenario: Notification insert fails
- **GIVEN** an overdue step and an `escalated` rule whose notification insert fails in the database
- **WHEN** the escalation job runs on SQLite or PostgreSQL
- **THEN** no assignment, mark, audit entry or notification of that step is committed, the run is `Failed`, and the next run escalates the step

#### Scenario: Other steps continue
- **GIVEN** two overdue steps where the first one's escalation fails
- **WHEN** the escalation job runs
- **THEN** the second step escalates and commits

### Requirement: Escalation with nobody to add
Escalation SHALL add the persisted users currently configured with the escalation role who hold no assignment on the
step. When there is nobody to add, the step MUST NOT be marked escalated, nothing is written, and the job tries again
on its next run; it logs this once per step while the host runs.

#### Scenario: No Admin has signed in
- **GIVEN** an overdue step escalating to Admin and no Admin who has signed in
- **WHEN** the escalation job runs twice, then owner.dev signs in and it runs again
- **THEN** the first two runs write nothing and log one warning, and the third run escalates to owner.dev

#### Scenario: Admin already an approver
- **GIVEN** an overdue ManagerReview step where admin.dev (roles Admin and Manager) holds an original assignment and owner.dev (Admin) has signed in
- **WHEN** the escalation job runs
- **THEN** only owner.dev gets an escalation assignment and admin.dev's original assignment is unchanged

### Requirement: Escalation approvers decide alone
An approval by an escalation assignee SHALL approve the step at once, whatever its rule, and cancel the step's other
pending assignments. A rejection by an escalation assignee SHALL end the request as any first rejection does. Original
assignees can still decide while the step is Active.

#### Scenario: Escalation approval completes the run
- **GIVEN** an escalated ManagerReview step with manager.dev's original and owner.dev's escalation assignment
- **WHEN** owner.dev approves
- **THEN** the step is Approved, manager.dev's assignment is Cancelled, PublishProduct runs and the product is Active

#### Scenario: Original approver after escalation
- **GIVEN** the same escalated step
- **WHEN** manager.dev approves instead
- **THEN** the step is Approved and owner.dev's assignment is Cancelled

### Requirement: Escalation assignment eligibility
An escalation assignment SHALL be eligible while its owner is a persisted user currently configured with the step's
snapshotted escalation role and may read the target, whatever the step's own approver source. The pending list, the
record approvals API's `canDecide` and the decision API MUST apply this rule to escalation assignments.

#### Scenario: Escalation approver lists and decides
- **GIVEN** owner.dev, with role Admin only, holding an escalation assignment on a Manager step
- **WHEN** owner.dev calls GET /api/approvals/pending and decides the assignment
- **THEN** the assignment is listed, `canDecide` is true in the record approvals API, and the decision succeeds

#### Scenario: Escalation role revoked
- **GIVEN** an escalation assignment whose owner has lost the Admin role
- **WHEN** they list pending approvals or decide it
- **THEN** the list omits it and the decision is 403 forbidden

### Requirement: Escalating approval sample
The backoffice sample's `ManagerReview` step SHALL escalate after P2D to Admin, Admin SHALL be allowed to read
products, the dev identity SHALL have `owner.dev` with the single role Admin, and the rule `ProductApprovalOverdue`
SHALL tell the escalation approvers `Product {sku} ({name}) is overdue for approval`.

#### Scenario: Overdue product approval on the sample
- **GIVEN** the sample, manager.dev and owner.dev signed in, and a product created at a test clock time T
- **WHEN** the escalation job runs at T plus two days and one minute, and owner.dev approves
- **THEN** owner.dev has the notification `Product <sku> (<name>) is overdue for approval`, the approval completes and the product is Active
