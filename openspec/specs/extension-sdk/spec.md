# extension-sdk Specification

## Purpose
Gives developers a small C# API to implement calculations and rules against model data. Karu calls them through one
JSON-serialisable invoker, so the in-process host can later be swapped for an out-of-process one without changing the
contracts.

## Requirements

### Requirement: SDK has no dependencies
The extension SDK SHALL be a class library that references no NuGet package and no other project, so an extension
project depends only on the SDK and the .NET shared framework.

#### Scenario: SDK project references nothing
- **GIVEN** the SDK project file
- **WHEN** its references are listed
- **THEN** it has no package reference and no project reference

### Requirement: Untyped record API
An extension SHALL read its input through a read-only record. The record SHALL offer the record id (null before the
first save), typed field reads, null checks, and reference reads as id plus display text. Field types MUST map to
string, int, decimal, bool, date, UTC datetime, and string for enum values.

#### Scenario: Read typed values
- **GIVEN** a Product record with price `1299.00` and warrantyMonths 24
- **WHEN** an extension reads price as decimal and warrantyMonths as int
- **THEN** it gets 1299.00m and 24

#### Scenario: Read a reference
- **GIVEN** a Product record whose brand is Lumina with id 3
- **WHEN** an extension reads the reference `brand`
- **THEN** it gets id 3 and display text `Lumina`

### Requirement: Record read errors are specific
Reading a field the entity does not have MUST fail with a message that names the entity, asks "did you mean" for a
close name, and lists the known fields. Reading a field as the wrong type, or reading a null as a type that cannot
be null, MUST fail with a message that names the field, its type and the requested type.

#### Scenario: Misspelt field
- **GIVEN** an extension that reads `prise` from a Product record
- **WHEN** it runs
- **THEN** the call fails with `Entity 'Catalogue.Product' has no field 'prise'. Did you mean 'price'?`, followed by the known fields

#### Scenario: Null read as a value type
- **GIVEN** a Product record whose price is null
- **WHEN** an extension reads price as decimal
- **THEN** the call fails with a message saying price is null and to read it as decimal? instead

### Requirement: Computed fields are not visible to calculations
A calculation's input record SHALL hold every field of its entity that is not computed. Reading a computed field
inside a calculation MUST fail with a message that the field is calculated and not available to calculations. A
rule's input record SHALL hold every field, computed ones included.

#### Scenario: Calculation reads a computed field
- **GIVEN** a calculation on Product that reads the computed field `premium`
- **WHEN** it runs
- **THEN** the call fails, saying `premium` is calculated and calculations cannot read it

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

### Requirement: Rule results
A rule SHALL return either success or one or more errors. Each error MUST carry a message and either the name of a
field of the input entity or no field, for an error that belongs to the whole record.

#### Scenario: Error on a field
- **GIVEN** a premium Product record with warrantyMonths 6
- **WHEN** the rule `PremiumNeedsWarranty` checks it
- **THEN** it returns one error on `warrantyMonths` with the message `Premium products need at least 12 warranty months.`

### Requirement: JSON wire format
Contract input and output SHALL be JSON:
- the input is an object with one property per field of the input record;
- id and int are JSON integers, decimals are JSON numbers read and written exactly (never through binary floating
  point), and bools are JSON booleans;
- dates are `yyyy-MM-dd`, datetimes are UTC ISO 8601 with `Z`, enums are strings, references are `{ id, display }`,
  and null is JSON null.

A property the entity does not have MUST be rejected before extension code runs.

#### Scenario: Exact decimal
- **GIVEN** a calculation that returns `3703703670370390.32` as decimal
- **WHEN** it runs through the invoker
- **THEN** the result's value is the JSON number text `3703703670370390.32`

#### Scenario: Unknown input property
- **WHEN** the invoker gets a Product input with a property `colour`
- **THEN** the result is a failure saying `Entity 'Catalogue.Product' has no field 'colour'.`, and the extension is not called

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

### Requirement: Rule error fields are checked
The invoker MUST turn a rule outcome that names a field the input entity does not have into a failure, because the
error could not be shown at a field.

#### Scenario: Error on an unknown field
- **GIVEN** a rule that reports an error on field `warranty`
- **WHEN** the invoker runs it on a Product record
- **THEN** the result is a failure saying the rule reported an error on `warranty`, which `Catalogue.Product` does not have

### Requirement: Test helpers for extension unit tests
The platform SHALL provide test helpers that work with any test framework. They load a model folder and an extension
assembly, check the assembly's implementations against the model's contracts, build input records by field name,
and run calculations and rules through the same invoker and JSON format as the runtime.

#### Scenario: Unit test of a calculation
- **GIVEN** the sample model folder and the sample extension assembly
- **WHEN** a test builds a Product record with price `1000.00` and calculates `Catalogue.IsPremium`
- **THEN** the helper returns true

#### Scenario: Unit test of a rule
- **WHEN** a test checks `Catalogue.PremiumNeedsWarranty` on a Product record with price `1500.00` and warrantyMonths 6
- **THEN** the helper returns one error on `warrantyMonths`

#### Scenario: Record built with a misspelt field
- **WHEN** a test builds a Product record with a value for `prise`
- **THEN** the helper fails with the same did-you-mean message as the record API

#### Scenario: Assembly does not match the model
- **GIVEN** an assembly whose `Catalogue.IsPremium` returns decimal while the contract declares bool
- **WHEN** a test loads the model with that assembly
- **THEN** the helper fails with the same wrong-output message that `karu validate` reports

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
