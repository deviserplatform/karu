# field-conditions Specification

## Purpose
Lets a model make a field required or read-only depending on the record's state, with ADR-0002 conditions that the
server enforces on every write and the browser only reflects.

## Requirements

### Requirement: requiredWhen declaration
An entity field MAY declare `requiredWhen`, an ADR-0002 condition on the entity's own fields, value-object parts
included. It SHALL be checked at load like a command's `availableWhen` (unknown path with did-you-mean, value type,
`{ param: ... }` refused). A path that goes through a reference MUST be KARU324 at that path.

#### Scenario: Tax number for business customers
- **GIVEN** `taxNumber: { type: string, max: 30, requiredWhen: { segment: Business } }` on Customer
- **WHEN** the model is loaded
- **THEN** loading succeeds and the metamodel's `taxNumber` holds the condition `segment eq Business`

#### Scenario: Path through a reference
- **GIVEN** `warrantyMonths: { type: int, requiredWhen: { brand.name: Lumina } }` on Product
- **WHEN** the model is loaded
- **THEN** loading fails with KARU324 at `brand.name`, saying `requiredWhen` may use only the entity's own fields

#### Scenario: Misspelt path
- **GIVEN** `taxNumber: { type: string, requiredWhen: { segmnet: Business } }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU320 at `segmnet` asking "did you mean 'segment'?"

### Requirement: Field readonlyWhen declaration
An entity field MAY declare `readonlyWhen`, an ADR-0002 condition on the fields and reference paths of the entity. It
SHALL be checked at load exactly like the entity's `readonlyWhen`.

#### Scenario: Price of active products
- **GIVEN** `price: { type: decimal, required: true, min: 0, precision: 12, scale: 2, readonlyWhen: { status: Active } }`
- **WHEN** the model is loaded
- **THEN** loading succeeds and the metamodel's `price` holds the condition `status eq Active`

#### Scenario: Value of the wrong type
- **GIVEN** `price: { type: decimal, readonlyWhen: { status: Live } }` on Product
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Live` listing Draft, Active and Discontinued

### Requirement: Where field conditions are allowed
`requiredWhen` and field `readonlyWhen` MUST be KARU319 at the keyword on a command input, a computed field, a field of
a child entity, and `requiredWhen` beside `required: true`. `readonlyWhen` on a state field MUST be KARU319, because a
state field changes only through commands.

#### Scenario: On a command input
- **GIVEN** a command input `reason: { type: string, requiredWhen: { status: Active } }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU319 at `requiredWhen`, saying it applies to entity fields only

#### Scenario: Both required and requiredWhen
- **GIVEN** `taxNumber: { type: string, required: true, requiredWhen: { segment: Business } }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU319 at `requiredWhen`, saying the field is already required

#### Scenario: On a state field
- **GIVEN** `status: { type: enum, values: [Draft, Active], default: Draft, readonlyWhen: { status: Active } }` with a state machine on `status`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU319 at `readonlyWhen`, saying a state field changes only through commands

#### Scenario: On a child entity field
- **GIVEN** `label: { type: string, requiredWhen: { preferred: true } }` on the child entity CustomerAddress
- **WHEN** the model is loaded
- **THEN** loading fails with KARU319 at `requiredWhen`, saying child entity fields cannot declare it yet

### Requirement: requiredWhen on create and update
On create and update the condition SHALL be evaluated on the record as it would be stored: the body's values,
defaults, stored state fields, kept read-only fields and stored calculations. While it holds, an empty field MUST be
422 `required` at the field with the message `<Label> is required.`, and nothing is written. These errors follow the
field errors and come before rule errors.

#### Scenario: Business customer without a tax number
- **WHEN** a client creates a customer with `segment` `Business` and no `taxNumber`
- **THEN** the response is 422 with `{ "field": "taxNumber", "code": "required", "message": "Tax number is required." }` and no customer is created

#### Scenario: Consumer without a tax number
- **WHEN** a client creates a customer with `segment` `Consumer` and no `taxNumber`
- **THEN** the response is 201

#### Scenario: Switching to Business on update
- **GIVEN** customer 4 with `segment` `Consumer` and no tax number
- **WHEN** a PUT sets `segment` to `Business` and sends no `taxNumber`
- **THEN** the response is 422 `required` at `taxNumber` and customer 4 is unchanged

### Requirement: requiredWhen after commands
After a command's `sets`, its transition target and any handler changes, the condition SHALL be evaluated on the record
as it would be stored; while it holds, an empty field MUST be 422 `required` at the field and nothing is written. This
applies to custom commands, explicit kind commands and platform-run completions alike.

#### Scenario: Transition makes a field required
- **GIVEN** an Order with `shipTo: { type: string, requiredWhen: { field: status, op: ne, value: Draft } }`, a command `SubmitOrder` with `transition: { from: Draft, to: Submitted }`, and Draft order 9 without `shipTo`
- **WHEN** a permitted caller runs `SubmitOrder` on order 9
- **THEN** the response is 422 `required` at `shipTo`, and order 9 is still Draft

### Requirement: Read-only fields on update
While a field's `readonlyWhen` holds for the stored record, a PUT that sends a different value for it MUST be 409
`notAvailable` at the field with the message `<Field label> of <Entity label> <display> cannot be changed now.`, and
nothing is written. Sending the stored value, or leaving the field out, SHALL save and keep the stored value.

#### Scenario: Active product price refused
- **GIVEN** Active product 7 named `OLED TV` with price `"1299.00"`
- **WHEN** a Manager sends a PUT for product 7 with price `"1199.00"`
- **THEN** the response is 409 with `{ "field": "price", "code": "notAvailable", "message": "Price of Product OLED TV cannot be changed now." }` and product 7 is unchanged

#### Scenario: Price left out keeps its value
- **GIVEN** Active product 7 with price `"1299.00"`
- **WHEN** a Manager sends a PUT for product 7 that changes `name` and leaves out `price`
- **THEN** the response is 200 with the new name and price `"1299.00"`

#### Scenario: Draft product price changes
- **GIVEN** Draft product 8 with price `"500.00"`
- **WHEN** a Manager sends a PUT for product 8 with price `"450.00"`
- **THEN** the response is 200 with price `"450.00"`

### Requirement: Commands, create and delete ignore field readonlyWhen
A field's `readonlyWhen` SHALL affect plain updates only. Create, delete, custom commands and their `sets` and
handler changes MUST still write the field.

#### Scenario: Reprice an active product
- **GIVEN** Active product 7 with price `"100.00"`
- **WHEN** a Manager runs `RepriceProduct` with percent `10`
- **THEN** the response is 200 with price `"110.00"`

### Requirement: Read-only fields listed on the record
A record read SHALL list in `_readOnly` the fields whose `readonlyWhen` holds now, in field order, followed by the
read-only child collections in declaration order. `_readOnly` is present only when non-empty and sits before
`_actions`.

#### Scenario: Active product
- **WHEN** Active product 7 is read
- **THEN** the record has `_readOnly: ["price"]` before `_actions`, and a Draft product's record has no `_readOnly`

### Requirement: One condition semantics
The server's in-memory evaluation, the browser's evaluation and SQL on every provider SHALL give the same result for
every case in the shared condition case file: `ne` and `not` never match an empty field, `contains` and `startsWith`
fold ASCII letters only and treat wildcards literally, and a list value means `in`.

#### Scenario: Shared cases
- **WHEN** the shared case file runs through the server evaluator, the browser evaluator, SQLite and PostgreSQL
- **THEN** every case gives its expected result in all four

### Requirement: Field conditions on every provider
The `requiredWhen` and field `readonlyWhen` refusals SHALL give the same responses and stored rows on SQLite and on
PostgreSQL.

#### Scenario: Same refusals
- **WHEN** the requiredWhen and read-only field scenarios run on SQLite and on PostgreSQL
- **THEN** the responses and stored rows are equal
