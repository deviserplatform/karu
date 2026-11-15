## MODIFIED Requirements

### Requirement: Approver eligibility and snapshots
Role resolution SHALL use persisted users whose roles stored at their latest sign-in include the required role. Resolver results SHALL be distinct stable subjects of persisted users. Only activation and escalation create assignments; later sign-ins MUST NOT change an active snapshot. Decisions SHALL recheck the stored role for role assignments and the persisted user for resolver assignments; resolvers MUST NOT be rerun to rewrite active assignments.

#### Scenario: Unsigned-in and newly signed-in users
- **GIVEN** two configured Managers but only one has signed in at activation
- **WHEN** the other signs in later
- **THEN** only the first has an assignment in that step; the other may be assigned at a later step's activation

#### Scenario: Role revoked
- **GIVEN** an assignment to a Manager who signs in again without that role
- **WHEN** the user lists pending approvals or attempts its decision
- **THEN** the list omits it and the decision is 403 forbidden with no changes

#### Scenario: Resolver results validated
- **GIVEN** a resolver returns repeated subjects, an empty set, or an unknown/unprovisioned subject
- **WHEN** its step activates
- **THEN** duplicates count once, an empty/insufficient set returns 422 approvalUnavailable, and an unknown/unprovisioned subject fails as 500 extensionFailed with the whole write rolled back

### Requirement: Escalation with nobody to add
Escalation SHALL add the persisted users whose stored roles include the escalation role and who hold no assignment on
the step. When there is nobody to add, the step MUST NOT be marked escalated, nothing is written, and the job tries
again on its next run; it logs this once per step while the host runs.

#### Scenario: No Admin has signed in
- **GIVEN** an overdue step escalating to Admin and no Admin who has signed in
- **WHEN** the escalation job runs twice, then owner.dev signs in and it runs again
- **THEN** the first two runs write nothing and log one warning, and the third run escalates to owner.dev

#### Scenario: Admin already an approver
- **GIVEN** an overdue ManagerReview step where admin.dev (roles Admin and Manager) holds an original assignment and owner.dev (Admin) has signed in
- **WHEN** the escalation job runs
- **THEN** only owner.dev gets an escalation assignment and admin.dev's original assignment is unchanged

### Requirement: Escalation assignment eligibility
An escalation assignment SHALL be eligible while its owner is a persisted user whose stored roles include the step's
snapshotted escalation role and who may read the target, whatever the step's own approver source. The pending list, the
record approvals API's `canDecide` and the decision API MUST apply this rule to escalation assignments.

#### Scenario: Escalation approver lists and decides
- **GIVEN** owner.dev, with role Admin only, holding an escalation assignment on a Manager step
- **WHEN** owner.dev calls GET /api/approvals/pending and decides the assignment
- **THEN** the assignment is listed, `canDecide` is true in the record approvals API, and the decision succeeds

#### Scenario: Escalation role revoked
- **GIVEN** an escalation assignment whose owner has signed in again without the Admin role
- **WHEN** they list pending approvals or decide it
- **THEN** the list omits it and the decision is 403 forbidden

## ADDED Requirements

### Requirement: Approvals with provider users
Users signed in through the provider SHALL be assigned, notified, listed and allowed to decide exactly like dev users,
from their stored roles.

#### Scenario: Provider Manager approves
- **GIVEN** the sample with `--identity oidc`, a Manager who signed in through the provider, and another provider user with Manager who creates a product (the sample lets only Manager create products; decided during apply)
- **WHEN** the Manager lists pending approvals and approves it
- **THEN** the assignment is listed, the decision succeeds, PublishProduct runs, and the approval audit names the Manager's persisted user
