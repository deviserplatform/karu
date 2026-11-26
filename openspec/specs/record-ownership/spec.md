# record-ownership Specification

## Purpose
Lets a model declare which field of an entity holds the signed-in owner and which roles see every record, so the
runtime stamps, protects and filters owned records without row-filter classes or owner checks in handlers.

## Requirements

### Requirement: Ownership declaration
An entity MAY declare `ownership: { field: <field>, staff: [<roles>] }` or `ownership: { via: <reference> }`. `field` MUST name a declared `string` field of the entity that is not computed, has no `default`, `readonlyWhen` or `requiredWhen`, and is not a state field (KARU332). `via` MUST name a declared reference field whose target entity declares `ownership` with `field` (KARU333).

#### Scenario: A customer-owned entity
- **GIVEN** Customer with `owner: { type: string, max: 300 }` and `ownership: { field: owner, staff: [Support] }`
- **WHEN** the model is loaded
- **THEN** loading succeeds, Customer's ownership names the field `owner` and the staff role Support, and `owner` is read-only

#### Scenario: Owner field of the wrong type
- **GIVEN** `ownership: { field: owner }` where `owner` is an `int` field
- **WHEN** the model is loaded
- **THEN** loading fails with KARU332 at `owner` in the ownership

#### Scenario: Via an entity without ownership
- **GIVEN** PaymentAttempt with `ownership: { via: order }`, where Order declares no ownership
- **WHEN** the model is loaded
- **THEN** loading fails with KARU333 at `order` in the ownership

### Requirement: Ownership shape
An ownership MUST declare exactly one of `field` and `via`, MUST NOT declare `staff` with `via`, and MUST NOT be declared on a child entity (KARU334). Each `staff` role MUST be declared in `app.yaml` (KARU811), and `System` MUST NOT be listed (KARU813). A command's `sets` MUST NOT target the owner field (KARU335).

#### Scenario: Both forms
- **GIVEN** `ownership: { field: owner, via: order }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU334 at the ownership, saying it declares one of `field` and `via`

#### Scenario: Sets the owner
- **GIVEN** a command on Customer with `sets: { owner: $user }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU335 at `owner` in the sets

### Requirement: Owned reads
For an entity with ownership, every compiled read for a caller (entity lists, `/api/list` pages, named queries whose source is the entity, lookups, their totals and the read by id) SHALL return only the records the caller owns. A record is owned when its owner field (for `via`, the owner field of the referenced record) equals the caller's identity: the persisted subject, else the user name. The ownership condition SHALL be ANDed with the entity's row filter, if any, after every other condition.

#### Scenario: Two customers
- **GIVEN** customers owned by `dev:ann` and `dev:bob`
- **WHEN** ann lists Customer, runs a named query over Customer and requests a Customer lookup
- **THEN** each returns only ann's customer, with `total` 1

#### Scenario: Another user's record by id
- **WHEN** ann requests bob's customer by id
- **THEN** the response is 404 as for a missing record

#### Scenario: Via a reference
- **GIVEN** PaymentAttempt with `ownership: { via: order }` and attempts on ann's and bob's orders
- **WHEN** ann lists PaymentAttempt
- **THEN** only the attempts on ann's orders are returned

### Requirement: Staff and callers without identity
A caller with a staff role, or the platform job caller, SHALL see every record of an owned entity. A caller without an identity SHALL see none.

#### Scenario: Staff
- **WHEN** a caller with the staff role Support lists Customer
- **THEN** both customers are returned

#### Scenario: Anonymous caller
- **WHEN** a caller with no subject and no name lists Customer
- **THEN** no customers are returned and `total` is 0

### Requirement: Owner stamped on create
A create MUST store the caller's identity in the owner field. A body that sends the owner field MUST get `readOnly` at that field. A create without a caller identity MUST be Invalid with `required` at the owner field. Trusted platform code (a handler's nested create, a subscriber or a completion) MAY set the owner field on create, and the value is checked with the field's rules.

#### Scenario: Create stamps the owner
- **WHEN** ann creates a Customer without `owner`
- **THEN** the record is created with `owner` = `dev:ann`

#### Scenario: Sending the owner
- **WHEN** ann creates a Customer with `owner: dev:bob`
- **THEN** the response is 422 with `readOnly` at `owner`, and nothing is written

#### Scenario: A handler keeps the owner
- **GIVEN** a handler that creates an Order with `owner` copied from the cart, run by a Support caller
- **WHEN** the command runs
- **THEN** the order's owner is the cart's owner, not Support's identity

### Requirement: Owned writes
An update, delete or command by a caller on a record they do not own MUST answer 404 and write nothing. The owner field MUST NOT change after create: update bodies get `readOnly`, and a handler that changes it fails the request.

#### Scenario: Another user's record on update
- **WHEN** ann sends a valid update for bob's customer
- **THEN** the response is 404 and bob's customer is unchanged

#### Scenario: Changing the owner
- **WHEN** ann sends an update of her customer with `owner: dev:bob`
- **THEN** the response is 422 with `readOnly` at `owner`, and the owner is unchanged

### Requirement: References to owned records
When a caller submits a reference to a record of an entity with ownership (a record field on create or update, a child-row field, or a command input), the referenced record MUST be one the caller may see under owned reads; otherwise the reference MUST be the error `reference` with the message of a missing record. References written by trusted platform code SHALL NOT be checked for ownership. Contract row filters SHALL NOT apply to reference checks.

#### Scenario: A cart for another user's profile
- **GIVEN** Cart with `customer: Customers.Customer`, and bob's customer 7
- **WHEN** ann creates a Cart with `customer: 7`
- **THEN** the response is 422 with `reference` at `customer`, saying Customer 7 does not exist

#### Scenario: Own profile
- **WHEN** ann creates a Cart with her own customer
- **THEN** the cart is created and owned by `dev:ann`

### Requirement: Owner field in UI metadata
UI metadata SHALL mark the owner field read-only on detail pages and SHALL leave it out of create pages.

#### Scenario: Customer pages
- **WHEN** the UI metadata of an entity with `ownership: { field: owner }` is computed
- **THEN** the detail page's `owner` field has `readOnly: true` and the create page has no `owner` field
