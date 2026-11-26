# Spec Delta: command-handlers

## MODIFIED Requirements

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
