# command-handlers Specification

## Purpose

Lets a command run C# logic that changes the record it saves. The handler is declared on custom commands and on the
explicit create, update and delete forms, and runs on the server inside the command's transaction.

## Requirements

### Requirement: Command handler contracts
A contract with `kind: commandHandler` SHALL declare `input`, an entity of its own feature, and MUST NOT declare
`output` or `event` (KARU901). It MAY declare `reads`.

#### Scenario: Handler contract loads
- **GIVEN** `contracts: { ApplyPriceChange: { kind: commandHandler, input: Product } }`
- **WHEN** the model is loaded and the metamodel built
- **THEN** feature `catalogue` holds `Catalogue.ApplyPriceChange` of kind commandHandler with input `Catalogue.Product`

#### Scenario: Handler with an output
- **GIVEN** a contract `{ kind: commandHandler, input: Product, output: decimal }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU901 at `output`, saying a command handler has no output

### Requirement: Handler key on commands
A custom command and an explicit `kind: create`, `update` or `delete` command MAY declare `handler`, the name of one
`commandHandler` contract (`Name` or `<Feature>.<Name>`). It MUST name a command handler whose input is the command's
`on` entity. Otherwise it MUST be KARU921, with a did-you-mean for a close contract name.

#### Scenario: Handler names a rule
- **GIVEN** a command `RepriceProduct` with `handler: PremiumNeedsWarranty`, a rule
- **WHEN** the model is loaded
- **THEN** loading fails with KARU921 at `PremiumNeedsWarranty`, saying `handler` names a command handler and it is a rule

#### Scenario: Handler on another entity
- **GIVEN** a command on `Brand` with `handler: ApplyPriceChange`, whose input is `Catalogue.Product`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU921 at `ApplyPriceChange`, saying its input is `Catalogue.Product`, not `Catalogue.Brand`

#### Scenario: Misspelt handler
- **GIVEN** `handler: ApplyPriceChang` and a contract `ApplyPriceChange`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU921 at `ApplyPriceChang` asking "did you mean 'ApplyPriceChange'?"

### Requirement: When a handler runs
A handler SHALL run inside the command's transaction once the field checks, availability, `sets`, the transition and
the rules have passed. It receives the record as it would be stored, with every computed field calculated, and the
command's input values. When any earlier step fails, the handler MUST NOT be called.

#### Scenario: Rules guard the handler
- **GIVEN** a command with `rules: [HasDescription]` and `handler: ApplyPriceChange`, and a product whose `HasDescription` check fails
- **WHEN** a permitted caller runs the command
- **THEN** the response is 422 with the `rule` error, and the handler is not called

#### Scenario: Handler sees sets and input
- **GIVEN** a custom command with `sets: { decidedAt: $now }`, `input: { percent: { type: decimal, required: true } }` and a handler
- **WHEN** a caller runs it with `{ "percent": 10 }`
- **THEN** the handler's record holds the new `decidedAt` and its input record holds `percent` 10

### Requirement: Handler changes
A handler SHALL accept, refuse or return changes to fields of its own record. The changes MUST pass the field rules.
The stored computed fields are then recalculated, the entity's rules run again on the changed record, and the record
is written with the changes. A change to the id, a state field, a computed field or an unknown field MUST be an
extension failure.

#### Scenario: Reprice an active product
- **GIVEN** an Active product with price `100.00` and the sample command `RepriceProduct`
- **WHEN** a Manager posts `{ "percent": 10 }` to `/api/command/catalogue/RepriceProduct/<id>`
- **THEN** the response is 200 with price `"110.00"`, and a following read returns `110.00`

#### Scenario: Changed record breaks an entity rule
- **GIVEN** an Active product with price `950.00` and warrantyMonths 6
- **WHEN** a Manager reprices it by 10 percent
- **THEN** the response is 422 with the `rule` error on `warrantyMonths`, and the price stays `950.00`

#### Scenario: Handler sets the state field
- **GIVEN** a handler that returns a change to `status`
- **WHEN** its command runs
- **THEN** the response is 500 `extensionFailed` naming the handler, and nothing is written

#### Scenario: Change breaks a field rule
- **GIVEN** a handler that sets `price` to `-1` while `price` has `min: 0`
- **WHEN** its command runs
- **THEN** the response is 500 `extensionFailed`, the log names `price` and the broken rule, and nothing is written

### Requirement: Handler errors
A handler that refuses SHALL return one or more errors, each on a field of its entity or on no field. They MUST be
answered like rule errors with code `handler`: 422 for create, update, delete and commands, in the handler's order.
Nothing is written. An error on a field the entity does not have MUST be an extension failure.

#### Scenario: Handler refuses
- **GIVEN** a handler that fails with `Fail("price", "Price changes need a reason.")`
- **WHEN** its command runs
- **THEN** the response is 422 with `{ "field": "price", "code": "handler", "message": "Price changes need a reason." }`, and nothing is written

### Requirement: Handlers on standard commands
The handler of an explicit `kind: create` or `kind: update` command SHALL run on every create or update of its entity
through the data API, with an empty input. The handler of a `kind: delete` command SHALL run before the soft delete and
MAY only accept or refuse. A change from a delete handler MUST be an extension failure.

#### Scenario: Create handler fills a field
- **GIVEN** a `kind: create` command on Product with a handler that sets `warrantyMonths` to 24 when the body leaves it at 0
- **WHEN** a client posts a product with warrantyMonths 0
- **THEN** the response is 201 with warrantyMonths 24

#### Scenario: Delete handler refuses
- **GIVEN** a `kind: delete` command on Product whose handler fails with no field
- **WHEN** a permitted caller deletes a product
- **THEN** the response is 422 with one error of code `handler` and field null, and the product is still live

### Requirement: Same handler results on every provider
Handlers SHALL give the same responses and stored values on SQLite and PostgreSQL. Decimal changes MUST be stored
exactly, and a refused or failed handler MUST leave no change on either provider.

#### Scenario: Reprice on PostgreSQL
- **GIVEN** the PostgreSQL data source and an Active product with price `1299.99`
- **WHEN** a Manager reprices it by `-12.5` percent
- **THEN** the response equals the SQLite response, with price `"1137.49"`

### Requirement: Handlers read child collections
A command handler on an aggregate root SHALL receive a record that carries every collection of the root: the submitted items on create (ids null), the submitted items of submitted collections and the stored live children of the others on update, the collection with the action applied for a collection command, and the stored live children otherwise for a custom or delete command. Handler data query rows of an aggregate root MUST carry their live children.

#### Scenario: Custom command reads stored lines
- **GIVEN** an order with two live lines
- **WHEN** a custom command's handler reads `Children("lines")`
- **THEN** it sees both lines in id order, with product references resolved to display text

#### Scenario: Collection command reads the proposed lines
- **GIVEN** an order with two live lines and a `remove` collection command on `lines` with a handler
- **WHEN** the command removes the second line
- **THEN** the handler's `Children("lines")` holds only the first line

### Requirement: Handler collection changes are written with the root
A collection a handler replaces SHALL be validated as a submitted collection of the root, checked by the child calculations and rules, and written in the root write's transaction.

#### Scenario: Replace by id, add and delete
- **GIVEN** an order with lines A and B
- **WHEN** a handler returns `SetChildren("lines", [{ id: A, quantity: 5 }, { product: P, quantity: 3 }])`
- **THEN** A has quantity 5, B is soft-deleted, a new line for P exists, all in one transaction

### Requirement: Invalid collection changes
An item problem in a handler's collection change (an id of another root, a field rule, a missing reference) MUST fail the handler as an extension failure with nothing written. A child rule error MUST make the write Invalid at `<collection>[<index>].<field>` and roll back every change of the write.

#### Scenario: Child rule failure rolls back
- **GIVEN** a rule that allows at most 10 per line
- **WHEN** a handler sets a note and replaces the lines with one of quantity 11
- **THEN** the command is Invalid with a rule error at `lines[0].quantity`, and neither the note nor the lines changed

### Requirement: Handler changes and readonlyWhen
The collection's `readonlyWhen` MUST NOT refuse a handler's change; it guards client writes only. A delete handler MUST NOT change collections.

#### Scenario: Closed order
- **GIVEN** an order whose `lines` are read-only while it is Closed, and the order is Closed
- **WHEN** a handler replaces the lines
- **THEN** the change is written, while a client update with changed lines is still refused as notAvailable

### Requirement: Handler data creates roots with children
Handler data `Create` of an aggregate root SHALL accept collection arrays in its values and insert the root and its children in one nested write.

#### Scenario: Nested create
- **GIVEN** a handler with `creates: [Order]`
- **WHEN** it creates an Order with two lines
- **THEN** the order and both lines exist, and a later handler data query row of that order carries both lines
