# Spec Delta: web-renderer

## MODIFIED Requirements

### Requirement: Smoke tests per template
Playwright smoke tests SHALL cover the list, form and detail templates, the filter bar, sign-in, record actions,
views, My approvals, the record Approvals list and the decision dialog at 390 px and 1280 px against the built app
served by the real runtime with a freshly migrated database.

#### Scenario: Smoke suite
- **WHEN** the frontend test command runs
- **THEN** list, form, detail, filter, sign-in, action, view, My approvals, record Approvals list and decision dialog tests pass in both viewport projects

#### Scenario: Edit a product end to end
- **GIVEN** the runtime serving the pilot model with one product, and the user signed in as `manager.dev`
- **WHEN** the user opens it from the Products list, changes its price and saves
- **THEN** the detail page shows the new price after a reload, and the list shows it too

#### Scenario: Product lifecycle end to end
- **GIVEN** the runtime serving the pilot model with a Draft product, and the user signed in as `manager.dev`
- **WHEN** the user approves the product's approval in its Approvals list, then activates `Discontinue product` and confirms
- **THEN** the progress shows Active and then Discontinued, and after the second step the fields are read-only

#### Scenario: Views end to end
- **GIVEN** the runtime serving the pilot model with a Draft and an Active product, and the user signed in as `manager.dev`
- **WHEN** the user opens `Draft products` in the navigation, then approves the Draft product's approval
- **THEN** the list first shows the test's Draft product, and after the reload it no longer shows it, while `Active products` shows both

## ADDED Requirements

### Requirement: My approvals page
The `approvals` template SHALL load the page's data endpoint with `page` and `size=25`, show the total, and list each item with its record's display text, approval label and step label from the page's `approvals` definitions, and requested time. Rows SHALL be cards below `md` and a table from `md`, with paging. With no items it SHALL show an empty state.

#### Scenario: Pending items
- **GIVEN** metadata with `karu.MyApprovals` and a pending item for Product 7 with display `55" OLED TV` and step `ManagerReview`
- **WHEN** the user opens `/approvals`
- **THEN** the page `My approvals` shows a row with `55" OLED TV`, `Product approval` and `Manager review`, and the total 1

#### Scenario: Nothing waiting
- **GIVEN** the pending endpoint answers `items: []`
- **WHEN** the user opens `/approvals`
- **THEN** the page says that no approvals are waiting

#### Scenario: Next page
- **GIVEN** 30 pending items
- **WHEN** the user goes to the next page
- **THEN** the pending endpoint is requested with `page=2&size=25`

### Requirement: Record links on My approvals
A row SHALL link to the route of its definition's `detailPage` with the record id. When metadata names no definition or no detail page for the item, the row SHALL show the display text without a link and the raw approval and step names.

#### Scenario: Open the record
- **GIVEN** the row for Product 7
- **WHEN** the user activates its record link
- **THEN** the browser shows `/catalogue/product/7`

#### Scenario: Unknown definition
- **GIVEN** a pending item whose definition `Catalogue.OldReview` is not in metadata
- **WHEN** My approvals is shown
- **THEN** the row shows its display text with no link and the names `Catalogue.OldReview` and its step name

### Requirement: Approvals list on the record
A detail page with `approvals` SHALL load `<dataEndpoint>/<id>` and show each request, newest first, with its approval label and status, and per step its label and status and its assignments' approver, status, comment and decision time, using the block's labels. With no requests it SHALL say so. A detail page without `approvals` MUST NOT request it.

#### Scenario: Rejected then pending
- **GIVEN** Product 7 with a Pending request and an older Rejected request whose assignment has comment `Not ready`
- **WHEN** the user opens `/catalogue/product/7`
- **THEN** the Approvals list shows the Pending request first, and the Rejected request shows the approver, status `Rejected` and comment `Not ready`

#### Scenario: No approvals metadata
- **GIVEN** metadata whose `ProductDetail` has no `approvals`
- **WHEN** the user opens a product
- **THEN** no record approvals request is sent and no Approvals list is shown

### Requirement: Decision buttons
The record Approvals list SHALL show the block's decisions as buttons only on assignments with `canDecide: true`, and My approvals on every row. Buttons SHALL use the decision labels and be styled by intent with theme tokens.

#### Scenario: Only own assignment
- **GIVEN** a Pending step with assignments for manager.dev (`canDecide: true`) and admin.dev (`canDecide: false`)
- **WHEN** manager.dev opens the record
- **THEN** `Approve` and `Reject` appear only on manager.dev's assignment

### Requirement: Decision dialog
Activating a decision SHALL open a dialog titled with the decision label and holding the comment input with the form rules. Submitting SHALL post `{decision, comment}` to `/api/approvals/<assignmentId>/decision`; cancelling or Escape MUST send nothing. The dialog SHALL be usable by keyboard at 390 px and 1280 px.

#### Scenario: Approve with a comment
- **GIVEN** My approvals with the row for assignment 12
- **WHEN** the user activates `Approve`, types `Looks good` and submits
- **THEN** `POST /api/approvals/12/decision` carries `{ "decision": "Approved", "comment": "Looks good" }`

#### Scenario: Reject without a comment
- **WHEN** the user activates `Reject` on assignment 12 and submits with the comment empty
- **THEN** the body is `{ "decision": "Rejected", "comment": "" }`

#### Scenario: Comment too long
- **WHEN** the user types 2001 characters as the comment and submits
- **THEN** the dialog shows the max-length message under the comment and sends nothing

#### Scenario: Cancel
- **WHEN** the user opens the `Approve` dialog and cancels it
- **THEN** no request is sent

### Requirement: Lists follow a decision
After a 200 decision the dialog SHALL close; My approvals SHALL reload its current page, and the detail page SHALL reload the record, its progress, buttons and Approvals list. A 4xx or 5xx SHALL show its messages in the dialog, a `comment` error under the comment, and after the dialog closes the lists SHALL reload.

#### Scenario: Approved row leaves My approvals
- **GIVEN** My approvals with one row
- **WHEN** the user approves it and the server answers 200
- **THEN** the list is requested again and shows that nothing is waiting

#### Scenario: Record follows the approval
- **GIVEN** Draft Product 7 open with a decidable assignment
- **WHEN** the user approves it and the server answers 200
- **THEN** the record is loaded again, the progress shows Active, and the Approvals list shows the assignment as Approved

#### Scenario: Already decided
- **WHEN** the user approves and the server answers 409 `approvalNotPending`
- **THEN** the dialog shows `This approval is no longer pending.`, and closing it reloads the list
