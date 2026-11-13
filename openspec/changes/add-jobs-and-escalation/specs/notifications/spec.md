# Spec Delta

## MODIFIED Requirements

### Requirement: Triggers checked at load
`trigger` SHALL be `{ event: E }` naming a declared event (own feature or qualified), or `{ approval: A, event: X }`
naming a declared approval with X one of `requested`, `decided`, `escalated`, `completed`. An optional `step` MUST name
a step of A and is allowed with `requested`, `decided` and `escalated` only. `escalated` MUST name an approval with a
step that escalates, and its `step` MUST be such a step.

#### Scenario: Misspelt event
- **GIVEN** `trigger: { event: ProductRepricd }`
- **WHEN** the model loads
- **THEN** KARU818 at the event name says no event `Catalogue.ProductRepricd` exists and suggests `ProductRepriced`

#### Scenario: Escalation trigger
- **GIVEN** `trigger: { approval: ProductApproval, event: escalated }` and a ProductApproval none of whose steps declares `escalate`
- **WHEN** the model loads
- **THEN** KARU818 at `escalated` says no step of ProductApproval escalates and names the steps that would need `escalate`

#### Scenario: Unknown step
- **GIVEN** `trigger: { approval: ProductApproval, event: requested, step: FinanceReview }`
- **WHEN** the model loads
- **THEN** KARU818 at the step says ProductApproval has no step `FinanceReview` and lists `ManagerReview`

#### Scenario: Escalated trigger loads
- **GIVEN** `trigger: { approval: ProductApproval, event: escalated, step: ManagerReview }` and ManagerReview with `escalate: { after: P2D, to: { role: Admin } }`
- **WHEN** the model loads
- **THEN** it loads without errors and the rule's trigger is the approval event `escalated` limited to ManagerReview

### Requirement: Recipients checked at load
`to: { role: R }` MUST name a declared application role other than `System`. `approvers: true` MUST be used only with
approval events `requested` and `escalated`. `requester: true` MUST be used only with an approval trigger. A model
without roles MUST NOT use `role`.

#### Scenario: Approvers of a completed run
- **GIVEN** `trigger: { approval: ProductApproval, event: completed }` and `to: { approvers: true }`
- **WHEN** the model loads
- **THEN** KARU819 at `approvers` says approvers are told only when a step asks them (`requested` or `escalated`)

#### Scenario: Requester of an event
- **GIVEN** `trigger: { event: ProductRepriced }` and `to: { requester: true }`
- **WHEN** the model loads
- **THEN** KARU819 at `requester` says only approval triggers have a requester

#### Scenario: Undeclared role
- **GIVEN** `to: { role: Buyers }` and `app.yaml` roles without `Buyers`
- **WHEN** the model loads
- **THEN** KARU819 at the role names the declared roles

### Requirement: Approval triggers
`requested` SHALL fire each time a step of the approval becomes active, `decided` each time an approver approves or
rejects, `escalated` once when a step escalates, and `completed` once the run is approved or rejected, after its
completion command ran. `step` limits `requested`, `decided` and `escalated` to that step. The triggering record is the
approval's record read in the transaction then.

#### Scenario: Step activation
- **GIVEN** the sample rule and signed-in Managers manager.dev and admin.dev
- **WHEN** manager.dev creates product `NT-1` in Draft and ProductApproval activates `ManagerReview`
- **THEN** manager.dev and admin.dev each get `Product NT-1 (<name>) awaits your approval`, committed with the product

#### Scenario: Completed after approval
- **GIVEN** a `completed` rule with `to: { requester: true }` and text `Product {sku} is {status}`
- **WHEN** admin.dev approves the run that manager.dev started on product `NT-2`
- **THEN** manager.dev gets `Product NT-2 is Active` (after `PublishProduct` ran) in the decision's transaction

#### Scenario: Every step skipped
- **GIVEN** an approval whose steps are all skipped, with a `requested` and a `completed` rule
- **WHEN** a record enters its trigger state
- **THEN** only the `completed` rule fires

#### Scenario: Escalated fires once
- **GIVEN** an `escalated` rule with `to: { role: Manager }` and an overdue ManagerReview step
- **WHEN** the escalation job runs twice
- **THEN** each signed-in Manager gets one notification, written in the escalation's transaction

### Requirement: Recipient resolution
`role` SHALL resolve to persisted users currently configured with the role, `approvers` to the assignees of the step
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

### Requirement: Notification tables
Platform migration 3 SHALL add `karu_notification_channel`, `karu_notification_definition`, `karu_notification` and
`karu_notification_delivery` on SQLite and PostgreSQL, with the checks of the platform table design: record link both
set or both empty, delivery status `Pending`, `Sent` or `Failed`, and one delivery per notification and channel.

#### Scenario: Fresh database
- **WHEN** the runtime starts on an empty database with the application migrations applied
- **THEN** `karu_platform_migrations` includes versions 1, 2 and 3 and the four tables exist with their checks and indexes

#### Scenario: Existing audit tables
- **GIVEN** a database where platform migrations 1 and 2 were applied by an earlier runtime
- **WHEN** the runtime starts
- **THEN** migration 3 runs before any later platform migration and earlier platform rows are unchanged
