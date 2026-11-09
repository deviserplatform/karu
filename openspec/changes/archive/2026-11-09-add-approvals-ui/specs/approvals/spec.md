# Spec Delta: approvals

## MODIFIED Requirements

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

### Requirement: Approval-gated publication sample
The backoffice sample SHALL start ProductApproval on creation in Draft, assign its Manager step with rule any and run System-only PublishProduct for Draft to Active after approval. Rejection SHALL leave the product Draft, retaining the rejection comment in audit. The sample MUST document sign-in provisioning, approval in the browser (My approvals and the product's Approvals list) or through the API, and cancelling a stuck run by an authorized state-exit or soft delete.

#### Scenario: Publish only after approval
- **GIVEN** manager.dev has signed in and creates a valid sample product
- **WHEN** the Manager tries PublishProduct directly and then approves their pending assignment
- **THEN** direct publication is 403 forbidden, approval succeeds, and the product becomes Active

#### Scenario: Reject without publication
- **GIVEN** a new Draft sample product and its Manager assignment
- **WHEN** the Manager rejects with a comment
- **THEN** the product remains Draft, the request is Rejected, the comment is auditable, and the record approvals API returns the rejected assignment with that comment

## ADDED Requirements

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
