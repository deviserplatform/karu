# Spec Delta

## MODIFIED Requirements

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

## ADDED Requirements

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
