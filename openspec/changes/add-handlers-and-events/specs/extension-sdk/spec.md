# Spec Delta

## MODIFIED Requirements

### Requirement: Contract attribute and base classes
An implementation SHALL be a public, non-abstract class with a public parameterless constructor and the attribute
naming its contract as `<Feature>.<Name>`. A calculation SHALL derive from the calculation base class of its output
type, a rule from the rule base class, a command handler from the command handler base class, and an event handler
from the event subscriber base class.

#### Scenario: Calculation implementation
- **GIVEN** a class `IsPremium` with the attribute `Catalogue.IsPremium`, deriving from the bool calculation base class
- **WHEN** it is given a Product record with price `1299.00`
- **THEN** it returns true

#### Scenario: Command handler implementation
- **GIVEN** a class `ApplyPriceChange` with the attribute `Catalogue.ApplyPriceChange`, deriving from the command handler base class
- **WHEN** it is given a Product record with price `100.00` and an input record with percent `10`
- **THEN** it returns one change: price `110.00`

### Requirement: One invoker interface
Every call to an extension SHALL go through one invoker interface that takes a contract name and a JSON input and
returns an invocation result. A result is exactly one of: a calculation value as JSON; an outcome (valid, plus a list of
`{ field, message }` errors, plus a handler's changes or a subscriber's writes when valid); or a failure with a
message. Results MUST survive a JSON round trip unchanged.

#### Scenario: Rule outcome round trip
- **GIVEN** a rule that fails with one error on `warrantyMonths`
- **WHEN** the invocation result is written to JSON, read back and written again
- **THEN** both JSON texts are identical and hold `valid: false` and the one error

#### Scenario: Exception becomes a failure
- **GIVEN** a calculation that throws an exception
- **WHEN** the invoker runs it
- **THEN** the result is a failure whose message names the contract and the exception message, and the invoker itself does not throw

#### Scenario: Handler outcome round trip
- **GIVEN** a command handler that sets price to `1137.49`
- **WHEN** the invocation result is written to JSON, read back and written again
- **THEN** both JSON texts are identical and hold `valid: true` and `changes` with the JSON number `1137.49`

## ADDED Requirements

### Requirement: Command handler results
A command handler SHALL return success with zero or more changes to fields of its input entity, or one or more errors
on such fields or on no field. The invoker MUST turn a change or an error on a field the entity does not have, or a
value that does not fit the field's type, into a failure. A reference change is the target record's id.

#### Scenario: Change on an unknown field
- **GIVEN** a handler that sets `prise`
- **WHEN** the invoker runs it on a Product record
- **THEN** the result is a failure saying the handler changed `prise`, which `Catalogue.Product` does not have

### Requirement: Handler input
A command handler's input SHALL be the command's qualified name, the record as it would be stored (every field
readable, computed ones included), and an input record of the command's input fields. The input record of an explicit
standard command has no fields. Reading an input the command does not declare MUST fail with the record API's
did-you-mean message.

#### Scenario: Two commands share a handler
- **GIVEN** commands `ReceiveStock` (input `quantity`) and `AdjustStock` (inputs `quantity`, `reason`), both with `handler: ApplyStockMovement`
- **WHEN** each runs
- **THEN** the handler gets `Inventory.ReceiveStock` or `Inventory.AdjustStock` as the command name, and only that command's inputs

### Requirement: Event record API
An event subscriber SHALL read its event through a read-only event record: the event's qualified name, the source
entity's qualified name and record id, and typed reads and null checks of the event's fields, with the same
did-you-mean and type errors as the record API.

#### Scenario: Read an event
- **GIVEN** a `Catalogue.ProductRepriced` event from product 7 with price `110.00`
- **WHEN** a subscriber reads `price` as decimal and the source id
- **THEN** it gets 110.00m and 7

### Requirement: Subscriber results
An event subscriber SHALL return success with zero or more writes in order, each a record create (entity name and
field values) or a command run (command name, record id and input values), or a refusal with a message. The invoker
MUST turn a write that names an entity or custom command not of the subscriber's feature, a field or input that
element does not have, or a value of the wrong type into a failure.

#### Scenario: Create in another feature
- **GIVEN** a catalogue subscriber that creates `Orders.Order`
- **WHEN** the invoker runs it
- **THEN** the result is a failure saying a subscriber writes in its own feature `catalogue` only

#### Scenario: Unknown field in a create
- **GIVEN** a subscriber that creates `PriceChange` with a value for `prise`
- **WHEN** the invoker runs it
- **THEN** the result is a failure asking "did you mean 'price'?"

### Requirement: Test helpers for handlers and subscribers
The test helpers SHALL run command handlers and event subscribers through the same invoker and JSON as the runtime.
A test builds the record and input or the event by field name, and gets back the changes and errors, or the writes and
refusal. A failure throws with the failure text.

#### Scenario: Unit test of a handler
- **GIVEN** the sample model folder and the sample extension assembly
- **WHEN** a test handles `Catalogue.RepriceProduct` with a Product record of price `200.00` and input percent `-12.5`
- **THEN** the helper returns one change, price `175.00`

#### Scenario: Unit test of a subscriber
- **WHEN** a test dispatches a `Catalogue.ProductRepriced` event from product 7 with price `110.00` and percent `10` to `Catalogue.RecordPriceChange`
- **THEN** the helper returns one write: create `Catalogue.PriceChange` with product 7, price `110.00` and percent `10`
