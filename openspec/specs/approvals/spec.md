# approvals Specification

## Purpose
Runs sequential approvals declared in the application model as durable platform records, giving each eligible approver a pending assignment and completing business commands atomically with decisions.

## Requirements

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

### Requirement: Approval references checked at load
The approval entity MUST be in its own feature with exactly one state machine, and enters MUST name a value of that state field. Roles MUST be declared application roles, never System. Resolvers MUST name same-feature approverResolver contracts with that entity as input. Completion targets MUST be custom commands on that entity with exactly [System] permission. Cross-kind names and collisions MUST be positioned errors.

#### Scenario: Invalid trigger and resolver
- **GIVEN** an approval naming a nonexistent trigger state and a rule contract as its resolver
- **WHEN** the model loads
- **THEN** both semantic errors are reported at their respective YAML values

#### Scenario: Ambiguous state machine
- **GIVEN** an approval on an entity with two state machines
- **WHEN** the model loads
- **THEN** loading fails rather than guessing which state field trigger.enters means

### Requirement: Completion input binding
onApproved and onRejected SHALL accept a command name or {command, input}. Binding values MUST be exactly $comment and target declared string command inputs; every required input MUST be bound. $comment SHALL be the triggering decision's comment, or the empty string on automatic approval. It MUST NOT become a general command sets token. The completion command's normal input validation SHALL still run.

#### Scenario: Rejection reason
- **GIVEN** onRejected: {command: RejectOrder, input: {reason: $comment}} and a required string reason input
- **WHEN** an approver rejects with comment Customer withdrew
- **THEN** the system runs RejectOrder with reason Customer withdrew in the decision transaction

#### Scenario: Unknown binding or token
- **GIVEN** a binding to an undeclared input, a non-string input or a value $input.reason
- **WHEN** the model loads
- **THEN** it reports an error at that binding

### Requirement: Trigger entry and activation
Creating a live record in its default trigger state or transitioning from a different state into it SHALL start one request per matching definition, in declaration order, in the write transaction. The request SHALL record its initiating user and starting model_commit. Updating within the same state MUST NOT start another run. Anonymous or untrusted user-originated writes MUST NOT start approvals.

#### Scenario: Default Draft entry
- **GIVEN** a signed-in Manager and an approval triggered by entering Draft
- **WHEN** that caller creates a Product in its default Draft state
- **THEN** the product, request and first eligible step assignments commit together with model_commit from the running model

#### Scenario: Activation failure rolls back entry
- **GIVEN** no already-signed-in user is eligible for a required Manager step
- **WHEN** a command enters that step's trigger state
- **THEN** it returns 422 approvalUnavailable and neither the state change nor request, assignments or audit rows commit

#### Scenario: No duplicate on ordinary update
- **GIVEN** a pending Draft product approval
- **WHEN** the product's non-state fields are updated
- **THEN** no second run is created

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

### Requirement: Atomic decision and completion
Each decision SHALL commit assignment changes, step/request progression, completion command validation/rules/handler, audit and emitted-event subscriber writes in one transaction. No part SHALL commit independently. A refusal, extension error, audit/database failure or later-step activation failure MUST roll back all effects of this attempt, preserving earlier committed decisions and leaving the attempted assignment pending.

#### Scenario: Completion rule failure
- **GIVEN** the final pending assignment and an onApproved command whose business rule refuses
- **WHEN** the assignee approves
- **THEN** the error is returned, the assignment/request remain Pending, and the target record and audit remain as before the attempt

#### Scenario: Completion subscriber failure
- **GIVEN** onApproved emits an event whose subscriber fails after writing another record
- **WHEN** the final approval is attempted on SQLite or PostgreSQL
- **THEN** the command, subscriber record, new audit and decision all roll back and the same assignment can be retried

#### Scenario: Next step cannot activate
- **GIVEN** an approval would finish step one but step two lacks enough eligible users
- **WHEN** the step-one assignee approves
- **THEN** 422 approvalUnavailable rolls back that decision and step one remains as before the attempt

### Requirement: Serialized decisions and record changes
Competing decisions and writes to the same target record SHALL serialize and recheck live state and assignment status inside the transaction. Each assignment MUST settle at most once and each request MUST run its terminal command at most once. A retry after successful commit SHALL be a conflict, not an additional completion.

#### Scenario: Concurrent final approvals
- **GIVEN** two pending assignees in a final any step
- **WHEN** both approve concurrently through separate connections
- **THEN** one completes the run, the other receives 409 approvalNotPending, and the completion command and its audit/subscriber work exist once

#### Scenario: Decision races cancellation
- **GIVEN** a pending approval and a concurrent permitted command leaving its trigger state
- **WHEN** both attempt to commit
- **THEN** they serialize, observe committed state and never leave a Pending assignment able to complete the old run after cancellation

### Requirement: Cancel pending runs on state exit
A successful write that leaves a request's trigger state, or soft-deletes its target, SHALL cancel that Pending request and its active/waiting steps and pending assignments in the same transaction, without either terminal command. Completed decisions and skipped/approved steps MUST remain historical. Terminal approval completion MUST NOT be misclassified as cancellation.

#### Scenario: Leaving the state and returning
- **GIVEN** a pending Submitted request
- **WHEN** a permitted cancel command moves its record to Cancelled and a later command returns it to Submitted
- **THEN** the old request is Cancelled with history retained, and the re-entry creates a new request

#### Scenario: Soft delete rollback
- **GIVEN** a pending approval and an explicit delete command with a failing subscriber
- **WHEN** the target is deleted
- **THEN** deletion and approval cancellation both roll back

### Requirement: Model commit mismatch
A decision on a request whose starting model_commit differs from the running model commit MUST return 409 modelChanged and leave it pending. State-exit and soft-delete cancellation MUST still work under the current model without executing old completion logic. The starting commit MUST never be rewritten.

#### Scenario: Deployment during approval
- **GIVEN** a request started at commit A and a runtime deployed at commit B
- **WHEN** an eligible assignee decides it, then a permitted command leaves its trigger state
- **THEN** the decision is refused with modelChanged, the command can cancel the request, and its model_commit remains A

### Requirement: My pending approvals API
GET /api/approvals/pending SHALL require a signed-in persisted identity even when access checks are off, and return only that user's eligible Pending assignments on Active steps of Pending requests with live readable targets. It SHALL return {items,total,page,size}, default page 1 and size 25, maximum size 100, ordered by requestedAt then assignmentId. Each item SHALL carry its target's display text. Items MUST NOT expose other users' assignments or comments.

#### Scenario: Private paged list
- **GIVEN** two signed-in eligible Managers with different assignments and read permission on their targets
- **WHEN** each calls /api/approvals/pending?page=1&size=25
- **THEN** each sees only their own assignment IDs, request IDs, definition/entity/record IDs, the record's display text as `display`, step name, requestedAt and modelCommit, with a total computed using identical eligibility filters

#### Scenario: Invalid paging
- **GIVEN** a signed-in user
- **WHEN** page is zero, size exceeds 100, or an unsupported query parameter is supplied
- **THEN** the response is 400 invalidPaging or unknownParameter, and nothing is written

### Requirement: Decision API authorization and input
POST /api/approvals/{assignmentId}/decision SHALL accept exactly {decision: Approved|Rejected, comment: string}, with comment optional, default empty and at most 2000 characters. It MUST require ownership, current eligibility and target read permission, but not user permission to execute the System completion command. Success SHALL be 200 {assignmentId,requestId,status} with request status after progression.

#### Scenario: Own rejection with comment
- **GIVEN** a signed-in eligible assignee with target read permission
- **WHEN** they post {decision: Rejected, comment: Not ready}
- **THEN** the request completes atomically with status Rejected and preserves the exact comment

#### Scenario: Unauthorized probe
- **GIVEN** a signed-in caller who is not the owner or lacks eligibility/read permission
- **WHEN** they post a decision
- **THEN** a non-owner or nonexistent assignment returns the same 404 notFound shape; an owned but ineligible/unreadable assignment returns 403 forbidden; no record or command information leaks

#### Scenario: Invalid and duplicate decision
- **GIVEN** an owned assignment
- **WHEN** malformed JSON, an unknown key, an invalid decision, a non-string/overlong comment, or a repeated settled decision is submitted
- **THEN** responses are respectively 400 malformedJson, 422 unknownField, 422 invalidDecision, 422 invalidComment, or 409 approvalNotPending, with no new writes

### Requirement: Approval-gated publication sample
The backoffice sample SHALL start ProductApproval on creation in Draft, assign ManagerReview then FinanceReview (roles Manager and Finance, both any), and publish through System-only PublishProduct only after both. Rejection SHALL leave the product Draft, retaining the rejection comment in audit. The sample MUST document user provisioning, browser/API decisions and authorized cancellation.

#### Scenario: Publish only after approval
- **GIVEN** manager.dev and finance.dev have signed in and a Manager creates a valid sample product
- **WHEN** the Manager tries PublishProduct directly, approves ManagerReview, and Finance then approves FinanceReview
- **THEN** direct publication is 403 forbidden, the product stays Draft after ManagerReview, and becomes Active only after FinanceReview

#### Scenario: Reject without publication
- **GIVEN** a new Draft sample product and its Manager assignment
- **WHEN** the Manager rejects with a comment
- **THEN** the product remains Draft, the request is Rejected, the comment is auditable, and the record approvals API returns the rejected assignment with that comment

#### Scenario: Reject at Finance
- **GIVEN** a Draft sample product with approved ManagerReview and pending FinanceReview
- **WHEN** finance.dev rejects with a comment
- **THEN** the request is Rejected, the product remains Draft and the rejection comment is auditable

### Requirement: Record approvals API
GET /api/approvals/record/{feature}/{entity}/{id} SHALL return {items}: every approval request on that live record, newest first, each with definition, status, requestedAt, completedAt, requester name, modelCommit and its steps in order. Each step SHALL list its assignments with approver name, status, comment, decidedAt and canDecide. It SHALL include requests whose definition was removed. It MUST NOT write anything.

#### Scenario: Two runs on one product
- **GIVEN** a product whose first run was Rejected by manager.dev with comment `Not ready` and whose second run is Pending with assignments for manager.dev and admin.dev
- **WHEN** manager.dev calls GET /api/approvals/record/catalogue/Product/<id>
- **THEN** items holds the Pending request first and the Rejected one second, the Rejected request's step shows manager.dev's assignment with status Rejected and comment `Not ready`, and the Pending request's step lists both approvers with status Pending

#### Scenario: Record without approvals
- **GIVEN** a live readable brand, on which no approval is declared
- **WHEN** a signed-in caller calls GET /api/approvals/record/catalogue/Brand/<id>
- **THEN** the response is 200 with `items: []`

#### Scenario: Record with a string key
- **GIVEN** an approval declared on `Sales.Territory` and a Pending request on territory `EU/WEST`
- **WHEN** a signed-in caller calls GET /api/approvals/record/sales/Territory/EU%2FWEST
- **THEN** the response lists that request

### Requirement: Decidable assignments in the record approvals API
An assignment's canDecide SHALL be true exactly when GET /api/approvals/pending would list it for the caller: owned, Pending, on an Active step of a Pending request, and currently eligible. Every other assignment, including another user's, MUST have canDecide false.

#### Scenario: Own pending assignment
- **GIVEN** a Pending request with Pending assignments for manager.dev and admin.dev
- **WHEN** manager.dev reads the record approvals
- **THEN** only manager.dev's assignment has `canDecide: true`

#### Scenario: Role revoked
- **GIVEN** a Pending assignment to a user who has since lost the step's role
- **WHEN** that user reads the record approvals
- **THEN** the assignment is listed with status Pending and `canDecide: false`

### Requirement: Record approvals API errors
The record approvals API SHALL require a signed-in persisted identity even when access checks are off (401 unauthenticated). An unknown feature or entity, or a missing, soft-deleted or invalid record id, SHALL answer 404 as GET /api/data does; a caller without read permission 403 forbidden; any query parameter 400 unknownParameter. No error MUST reveal approval data.

#### Scenario: No read permission
- **GIVEN** warehouse.dev, who may not read brands, signed in
- **WHEN** they call GET /api/approvals/record/catalogue/Brand/1
- **THEN** the response is 403 forbidden with the same message as GET /api/data/catalogue/Brand/1

#### Scenario: Deleted record
- **GIVEN** a soft-deleted product with a cancelled approval run
- **WHEN** a signed-in reader calls the record approvals API for it
- **THEN** the response is 404 with the data API's record-not-found shape

#### Scenario: Not signed in
- **GIVEN** a runtime with access checks off and no session
- **WHEN** a client calls the record approvals API
- **THEN** the response is 401 unauthenticated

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

### Requirement: Escalating approval sample
The backoffice sample's `ManagerReview` step SHALL escalate after P2D to Admin, Admin SHALL be allowed to read
products, the dev identity SHALL have `owner.dev` with the single role Admin, and the rule `ProductApprovalOverdue`
SHALL tell the escalation approvers `Product {sku} ({name}) is overdue for approval`.

#### Scenario: Overdue product approval on the sample
- **GIVEN** the sample, manager.dev, owner.dev and finance.dev signed in, and a product created at a test clock time T
- **WHEN** the escalation job runs at T plus two days and one minute, and owner.dev approves
- **THEN** owner.dev has the notification `Product <sku> (<name>) is overdue for approval`, ManagerReview completes and FinanceReview becomes Requested while the product stays Draft; after finance.dev approves, the request completes and the product is Active

### Requirement: Approvals with provider users
Users signed in through the provider SHALL be assigned, notified, listed and allowed to decide exactly like dev users,
from their stored roles.

#### Scenario: Provider Manager approves
- **GIVEN** the sample with `--identity oidc`, persisted provider users with Manager and Finance roles, and another provider Manager who creates a product
- **WHEN** the Manager lists and approves ManagerReview, and the Finance user then lists and approves FinanceReview
- **THEN** both assignments are listed for their respective users, the product stays Draft after Manager and publishes after Finance, and each decision's audit names its persisted actor with publication attributed to the deciding Finance user

### Requirement: Record keys in My pending approvals
Each item of GET /api/approvals/pending SHALL carry `recordKey`, the canonical key text of its record, and `recordId`,
the record's key in its entity's JSON id form (a number for an integer key, a string otherwise).

#### Scenario: Integer key
- **GIVEN** a pending assignment on Product 7
- **WHEN** the approver lists pending approvals
- **THEN** the item has `recordId` 7 (a JSON number) and `recordKey` `"7"`

#### Scenario: String key
- **GIVEN** a pending assignment on territory `EU/WEST`
- **WHEN** the approver lists pending approvals
- **THEN** the item has `recordId` `"EU/WEST"` and `recordKey` `"EU/WEST"`
