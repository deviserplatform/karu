## MODIFIED Requirements

### Requirement: Run a command
`POST /api/command/{feature}/{Command}/{id}` SHALL run the command on that live record. Its body MUST be a JSON object of
input values, and an empty body counts as `{}`. The input values, `sets` and the transition SHALL be applied in one
transaction, and the response SHALL be 200 with the stored record.

#### Scenario: Publish a product
- **GIVEN** an isolated command fixture without approvals, product 7 in state Draft, PublishProduct permitted to Manager and a caller with role Manager
- **WHEN** the caller sends `POST /api/command/catalogue/PublishProduct/7` with no body
- **THEN** the response is 200 with `status` `"Active"`, and a following read returns Active

#### Scenario: Sets from input
- **GIVEN** a Draft order 3 and a command `CancelOrder` with `transition: { from: [Draft, Submitted, Approved], to: Cancelled }`, `input: { reason: { type: string, required: true, max: 200 } }` and `sets: { decisionReason: $input.reason }`
- **WHEN** a permitted caller posts `{ "reason": "Customer called" }` to `/api/command/orders/CancelOrder/3`
- **THEN** the response is 200 with `status` `"Cancelled"` and `decisionReason` `"Customer called"`

#### Scenario: Unknown command or record
- **WHEN** a client posts to `/api/command/catalogue/PublishProdct/7`, or to `PublishProduct/999` where no product 999 is live
- **THEN** the response is 404 in the error shape, naming the command or the record

### Requirement: Per-record actions
Every record and list row returned by the data, record, list-page, create, update and command endpoints SHALL carry
`_actions`, the actions the caller may run on it now: `update`, `delete`, then command names in declaration order.
A System-only command MUST never be listed for a user caller. An action is listed only when the role, the `from` states, `availableWhen` and `readonlyWhen` (for update) allow it.

#### Scenario: Draft product for a manager
- **GIVEN** product 7 in state Draft, the catalogue permissions of the pilot model, and a caller with roles Manager and Sales
- **WHEN** the caller reads product 7
- **THEN** its `_actions` is `["update"]`; System-only PublishProduct is absent

#### Scenario: Read-only product for an admin
- **GIVEN** Product with `readonlyWhen: { status: Discontinued }`, product 8 in state Discontinued, and a caller with roles Admin and Manager
- **WHEN** the caller lists the Products list page
- **THEN** the row of product 8 has `_actions` `["delete"]`

#### Scenario: Read-only caller
- **GIVEN** a caller with role Warehouse, who may only read products
- **WHEN** the caller lists products
- **THEN** every item has `_actions` `[]`

### Requirement: Command refusals
A command SHALL be refused, with nothing written, when the record's state is not one of its `from` states or its
`availableWhen` is false (409 `notAvailable`, naming the current state), or when its input breaks the field rules (422
with errors on the input fields). Unknown input keys MUST be 422 `unknownField`.

#### Scenario: Wrong state
- **GIVEN** an isolated command fixture without approvals, PublishProduct permitted to Manager, and product 7 in state Active
- **WHEN** a permitted caller posts `PublishProduct` for product 7
- **THEN** the response is 409 with code `notAvailable` whose message names state `Active`, and product 7 is unchanged

#### Scenario: Missing input
- **WHEN** a permitted caller posts `CancelOrder` for a Draft order with body `{}`
- **THEN** the response is 422 with `{ "field": "reason", "code": "required" }`, and the order is unchanged

#### Scenario: Condition false
- **GIVEN** a command `ArchiveProduct` with `sets: { archivedAt: $now }` and `availableWhen: { status: Discontinued }`, and product 7 in state Active
- **WHEN** a permitted caller posts `ArchiveProduct` for product 7
- **THEN** the response is 409 with code `notAvailable`
