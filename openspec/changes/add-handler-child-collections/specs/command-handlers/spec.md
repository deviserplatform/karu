# Spec Delta: command-handlers

## ADDED Requirements

### Requirement: Handlers read child collections
A command handler on an aggregate root SHALL receive a record that carries every collection of the root: the submitted items on create (ids null), the submitted items of submitted collections and the stored live children of the others on update, and the stored live children for a custom or delete command. Handler data query rows of an aggregate root MUST carry their live children.

#### Scenario: Custom command reads stored lines
- **GIVEN** an order with two live lines
- **WHEN** a custom command's handler reads `Children("lines")`
- **THEN** it sees both lines in id order, with product references resolved to display text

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
