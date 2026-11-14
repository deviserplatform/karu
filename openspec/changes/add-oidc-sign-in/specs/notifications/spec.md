## MODIFIED Requirements

### Requirement: Recipient resolution
`role` SHALL resolve to persisted users whose stored roles include the role, `approvers` to the assignees of the step
just activated, or for `escalated` to the assignees the escalation added, and `requester` to the run's initiating user.
Each recipient SHALL get one notification per firing, the acting user included. Having no recipient MUST NOT be an
error; users who never signed in get none.

#### Scenario: Role member who never signed in
- **GIVEN** two configured Sales users of whom only sales.dev has signed in
- **WHEN** a rule with `to: { role: Sales }` fires
- **THEN** only sales.dev gets a notification and the write succeeds

#### Scenario: Nobody to tell
- **GIVEN** a role rule whose role no persisted user holds
- **WHEN** it fires
- **THEN** no notification row is written and the triggering write succeeds

#### Scenario: Escalation approvers
- **GIVEN** the sample rule `ProductApprovalOverdue` with `to: { approvers: true }`, and an overdue step with original assignees manager.dev and admin.dev
- **WHEN** the step escalates and adds owner.dev
- **THEN** only owner.dev gets `Product <sku> (<name>) is overdue for approval`

#### Scenario: Role stored at sign-in, not configured
- **GIVEN** manager.dev's stored roles are Sales only from a sign-in under an earlier `infra/identity.yaml`, which now gives it Manager too
- **WHEN** a rule with `to: { role: Manager }` fires before manager.dev signs in again
- **THEN** manager.dev gets no notification
