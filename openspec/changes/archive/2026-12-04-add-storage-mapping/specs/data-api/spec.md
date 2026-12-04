# Spec Delta

## MODIFIED Requirements

### Requirement: Error body shape
Every 400, 401, 403, 404, 405, 409 and 422 response SHALL have the body `{ errors: [{ field, code, message }] }`, where
`field` is null for errors that do not belong to one field and `code` is a stable identifier such as `required`,
`maxLength`, `unique`, `unauthenticated`, `forbidden`, `notAvailable`, `referenced`, `readOnlyEntity` or `deleteDisabled`.

#### Scenario: Missing required field
- **WHEN** a client posts a product without `name`
- **THEN** the body contains `{ "field": "name", "code": "required", "message": "Name is required." }`

#### Scenario: Malformed JSON
- **WHEN** a client posts a body that is not valid JSON
- **THEN** the response is 400 with one error whose `field` is null

#### Scenario: Refused command
- **WHEN** a permitted caller runs a command that the record's state does not allow
- **THEN** the response is 409 with one error whose `field` is null and whose `code` is `notAvailable`

### Requirement: Delete a record
`DELETE /api/data/{feature}/{Entity}/{id}` SHALL delete that live record by the entity's delete strategy (a soft delete
for managed entities) and return 204 with no body. An id with no live record MUST return 404. When the entity has a
`kind: delete` command whose `availableWhen` is false for the record, the response MUST be 409 `notAvailable` and
nothing is written.

#### Scenario: Delete a product
- **GIVEN** product 7 that no record references, and a caller allowed to delete products
- **WHEN** the caller sends `DELETE /api/data/catalogue/Product/7`
- **THEN** the response is 204, and a following `GET /api/data/catalogue/Product/7` is 404

#### Scenario: Delete twice
- **GIVEN** product 7 already deleted
- **WHEN** a client sends `DELETE /api/data/catalogue/Product/7`
- **THEN** the response is 404

#### Scenario: Delete refused by condition
- **GIVEN** a command `DeleteOrder` with `kind: delete` and `availableWhen: { status: Draft }`, and order 3 in state Submitted
- **WHEN** a permitted caller deletes order 3
- **THEN** the response is 409 with code `notAvailable`, and order 3 is still live

## ADDED Requirements

### Requirement: Read-only entities refuse writes
A create, update or delete of a read-only entity MUST return 405 with code `readOnlyEntity`, field null, and a message
naming the entity, before permissions are checked and before the body is read. Reads are unchanged.

#### Scenario: Create a read-only employee
- **GIVEN** `Sales.Employee` with `readOnly: true`
- **WHEN** any caller sends `POST /api/data/sales/Employee`
- **THEN** the response is 405 with code `readOnlyEntity` and nothing is written

#### Scenario: Read a read-only employee
- **GIVEN** `Sales.Employee` with `readOnly: true` and employee 2
- **WHEN** a permitted caller sends `GET /api/data/sales/Employee/2`
- **THEN** the response is 200 with the employee

### Requirement: Disabled deletes refused
A delete of an entity whose deletes are disabled MUST return 405 with code `deleteDisabled`, field null, and a message
naming the entity, before permissions are checked. Create and update are unchanged.

#### Scenario: Delete a customer
- **GIVEN** `Sales.Customer` with no soft delete and no `delete` key, and customer 4
- **WHEN** a caller sends `DELETE /api/data/sales/Customer/4`
- **THEN** the response is 405 with code `deleteDisabled`, and customer 4 is unchanged
