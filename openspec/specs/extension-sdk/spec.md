# extension-sdk Specification

## Purpose
Gives developers a small C# API to implement calculations and rules against model data. Karu calls them through one
JSON-serialisable invoker, so the in-process host can later be swapped for an out-of-process one without changing the
contracts.

## Requirements

### Requirement: SDK has no dependencies
The runtime extension SDK SHALL remain a class library with no NuGet package or project references. Optional compile-time tooling SHALL be separate and MUST NOT add runtime assembly dependencies to the SDK or require untyped extensions to use it.

#### Scenario: SDK project references nothing
- **GIVEN** the SDK project file
- **WHEN** its references are listed
- **THEN** it has no package reference and no project reference

#### Scenario: Untyped project remains independent
- **GIVEN** an existing untyped extension referencing only the runtime SDK
- **WHEN** it builds and runs without the optional compiler tooling
- **THEN** its API and invocation behavior are unchanged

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
An implementation SHALL be a public, non-abstract class with a public parameterless constructor and a direct or inherited attribute naming its contract as `<Feature>.<Name>`. It SHALL derive from the base for its kind: the calculation base of its output type, or the rule, command handler, event subscriber or approver resolver base. Generated contract bases SHALL satisfy these rules without repeating an attribute on the concrete class.

#### Scenario: Calculation implementation
- **GIVEN** a class `IsPremium` with the attribute `Catalogue.IsPremium`, deriving from the bool calculation base class
- **WHEN** it is given a Product record with price `1299.00`
- **THEN** it returns true

#### Scenario: Command handler implementation
- **GIVEN** a class `ApplyPriceChange` with the attribute `Catalogue.ApplyPriceChange`, deriving from the command handler base class
- **WHEN** it is given a Product record with price `100.00` and an input record with percent `10`
- **THEN** it returns one change: price `110.00`

#### Scenario: Inherited generated binding
- **GIVEN** a concrete implementation deriving from its generated contract base without its own contract attribute
- **WHEN** the runtime loads the extension assembly
- **THEN** it matches the inherited qualified contract and ignores the abstract generated base as an implementation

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
returns an invocation result. A result is exactly one of: a calculation value as JSON; an approver subject list as JSON; an outcome (valid, plus a list of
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

### Requirement: Opt-in application model compilation
An extension project SHALL opt in by supplying application feature files as compiler additional inputs. The compiler tooling SHALL use only supplied `*.app.yaml` files, generate deterministically, and update its output when an input changes or is removed. It MUST NOT read UI or infrastructure files or discover application files by scanning the filesystem.

#### Scenario: Additional input filtering
- **GIVEN** a project supplying catalogue and orders application files and a UI file
- **WHEN** the project builds
- **THEN** it receives typed APIs for both supplied application features and none for the UI file

#### Scenario: Removed input
- **GIVEN** a successfully built project with a typed reference to a supplied feature
- **WHEN** that additional input is removed and the project rebuilds
- **THEN** its generated declarations disappear and the typed reference fails compilation

### Requirement: Typed read-only entity views
Each declared entity SHALL have a read-only typed view over the existing untyped record, preserving its identity and read restrictions. Views SHALL expose field-name constants and nullable record ids, but not platform fields hidden by the SDK. Required fields SHALL be non-nullable; optional fields SHALL be nullable. Types SHALL preserve exact decimals, dates, UTC datetimes and references as id plus display text, with enums represented as typed values.

#### Scenario: Typed values and reference
- **GIVEN** a Product record with price `1299.00`, brand id 3 and display `Lumina`, and status `Active`
- **WHEN** its typed view reads those fields
- **THEN** it returns 1299.00m, the same reference id and display, and the corresponding typed enum value

#### Scenario: Optional and platform fields
- **GIVEN** an unsaved record with an unset optional field
- **WHEN** its typed view reads the optional field and id
- **THEN** each is null, and the platform deletion timestamp remains hidden as in the untyped SDK

#### Scenario: Computed read restriction survives wrapping
- **GIVEN** a calculation input whose computed field is unavailable
- **WHEN** its typed view attempts to read that computed field
- **THEN** the call fails with the same computed-field error as the untyped record

#### Scenario: Wrong entity cannot be wrapped
- **GIVEN** a Brand record
- **WHEN** it is wrapped as a Product view
- **THEN** wrapping fails and identifies the expected and actual qualified entity names

### Requirement: Generated contract signatures
Each declared calculation, rule, command handler and event handler SHALL have an abstract implementation base that fixes its qualified contract name, kind, input type and result type. Implementing a different override signature MUST fail compilation. Renaming a contract or changing its kind, input or calculation output MUST invalidate implementations that still use the old base or signature.

#### Scenario: Changed calculation output
- **GIVEN** a typed calculation implementing a bool-output contract
- **WHEN** the YAML output changes to decimal without updating the override
- **THEN** its build fails on the incompatible override

#### Scenario: Changed calculation input
- **GIVEN** a typed calculation accepting Product
- **WHEN** its contract input changes to Brand without changing the override
- **THEN** its build fails because the override no longer matches

#### Scenario: Renamed or reclassified contract
- **GIVEN** an implementation deriving from a generated rule contract base
- **WHEN** the contract is renamed or changed to another supported kind
- **THEN** the old base reference fails compilation

### Requirement: Typed command inputs preserve shared handlers
Command handler contracts SHALL expose typed entity records and a distinct typed input for each command using that handler, including empty explicit standard-command input. A shared handler SHALL require an implementation for each bound command and dispatch by its qualified name, without merging unlike command input schemas or changing the untyped handler interface.

#### Scenario: Two commands share a typed handler
- **GIVEN** ReceiveStock with quantity and AdjustStock with quantity and reason share one handler
- **WHEN** the typed implementation builds and each command runs
- **THEN** each override sees its own typed inputs and command identity, and an attempt to read reason on ReceiveStock fails compilation

#### Scenario: Empty standard command input
- **GIVEN** an explicit standard command bound to a typed handler
- **WHEN** its handler runs
- **THEN** its typed command input has no declared business fields

### Requirement: Typed event inputs
Event handler contracts SHALL expose a typed view of the declared event's fields plus its qualified name and source entity/id. Contracts referencing events in another feature SHALL use that supplied feature's event type. Missing referenced application inputs MUST be build errors, not silently untyped fallbacks.

#### Scenario: Typed subscriber fields
- **GIVEN** a ProductRepriced event with price `110.00` from product 7
- **WHEN** its typed subscriber handles it
- **THEN** it reads 110.00m, source id 7 and the event's qualified name without string-keyed field reads

#### Scenario: Cross-feature event
- **GIVEN** a subscriber contract referencing an event in another supplied feature
- **WHEN** the extension builds
- **THEN** the generated base accepts that event's typed view

#### Scenario: Missing event feature
- **GIVEN** a subscriber contract referencing an event whose feature is not supplied
- **WHEN** the extension builds
- **THEN** it fails with a diagnostic at the YAML reference explaining which declaration is missing

### Requirement: Compiler and runtime share YAML interpretation
The compiler tooling and runtime model loader SHALL compile the same YAML reader source, preserving parsing, scalar interpretation, duplicate-key checks and rejection of aliases, anchors, merges and multiple documents. The runtime's existing schema validation and diagnostics MUST remain unchanged. Compiler diagnostics SHALL identify the additional file, line and column rather than report a generator crash.

#### Scenario: Duplicate key parity
- **GIVEN** an application file declaring the same field key twice
- **WHEN** runtime loading and extension compilation each read it
- **THEN** both reject the duplicate at its YAML position and compilation reports no generator-crash warning

#### Scenario: Malformed YAML parity
- **GIVEN** a malformed application file or one containing an anchor, alias, merge or second document
- **WHEN** runtime loading and extension compilation read it
- **THEN** both report the applicable parsing error with file and position

### Requirement: Generated symbols are unambiguous
The generated API SHALL use qualified feature identities, escape legal names that are C# keywords, and report a YAML-positioned build error for names that collide after conversion to C# symbols. It MUST NOT silently rename conflicting fields, emit duplicate declarations or depend on input enumeration order.

#### Scenario: Same entity name in separate features
- **GIVEN** two supplied features each declare Product
- **WHEN** the extension builds
- **THEN** both typed entity views are independently usable through their feature-qualified namespaces

#### Scenario: Generated member collision
- **GIVEN** a legal YAML field name that collides with a generated infrastructure member
- **WHEN** the extension builds
- **THEN** it reports a diagnostic naming the collision at that field, rather than emitting conflicting C#

### Requirement: Analyzer distribution works without compiler server state
Both project-reference and packaged consumers SHALL receive the generator and its YAML parser dependency. The package SHALL place both DLLs under `analyzers/dotnet/cs`, without introducing runtime dependencies on compiler tooling. SDK consumer-build tests and CI SHALL build with `UseSharedCompilation=false` and MUST fail on generator load/crash diagnostics.

#### Scenario: Cold packaged consumer
- **GIVEN** a locally packed generator and an isolated consumer with no project reference to that generator
- **WHEN** it builds without shared compilation
- **THEN** typed entity views and all five contract kinds, including approverResolver compile without missing-parser or generator-load diagnostics

#### Scenario: Missing dependency is caught
- **GIVEN** the same package with its parser DLL deliberately removed in an isolated test copy
- **WHEN** the consumer builds without shared compilation
- **THEN** the test detects the generator dependency failure and cannot pass on missing generated types alone

### Requirement: Sample proves compile-time rename safety
The sample SHALL implement the calculation, rule, command-handler and event-handler contract kinds using generated bases, typed reads and generated field constants while keeping its existing results. An automated experiment SHALL build the sample against an isolated YAML copy, rename a field its implementation reads, require a C# missing-member build error, and restore a passing build. The tracked sample model MUST remain unchanged.

#### Scenario: Sample field rename
- **GIVEN** the typed sample builds successfully
- **WHEN** warrantyMonths is renamed to warrantyPeriodMonths in an isolated application input without changing extension source
- **THEN** the build fails on the missing WarrantyMonths property, the restored model builds successfully, and tracked YAML hashes are unchanged

#### Scenario: Existing sample behavior
- **GIVEN** the migrated sample assembly
- **WHEN** its extension unit tests and runtime sample tests run
- **THEN** calculation values, rule errors, handler changes and subscriber writes retain their existing behavior

### Requirement: Generated source is never maintained
Generated declarations SHALL exist only in the compilation by default and MUST NOT be committed. Explicit compiler-generated-file inspection SHALL write only to ignored build directories, and rebuilding from a clean checkout SHALL reproduce the typed API without a generation or commit step.

#### Scenario: Clean checkout build
- **GIVEN** a checkout containing no generated extension source
- **WHEN** the opted-in sample builds
- **THEN** its typed API compiles and no generated source appears outside ignored build output

### Requirement: Approver resolver contract
An approver resolver SHALL receive a read-only entity record through the existing JSON invoker and return a list of stable identity subjects, never platform user IDs, roles or writes. It MUST support an untyped base and generated typed contract base with inherited binding. Resolver exceptions, malformed JSON results and empty subject strings MUST become invocation failures, without leaking implementation details to API callers.

#### Scenario: Subject-list round trip
- **GIVEN** a resolver returning [dev:manager.dev, dev:finance.dev]
- **WHEN** it is invoked and its result is serialized, deserialized and serialized again
- **THEN** the result remains an approvers string array with identical subjects and no database or infrastructure type in the SDK

#### Scenario: Typed and untyped parity
- **GIVEN** typed and untyped resolvers selecting the same subject from the same Product data
- **WHEN** each is invoked through the runtime invoker and the extension test helper
- **THEN** both return the same wire result and match the same declared contract

#### Scenario: Invalid resolver output
- **GIVEN** a resolver that throws or returns a result containing a non-string or blank subject
- **WHEN** it runs
- **THEN** invocation fails with the qualified contract name, and an approval activation rolls back as extensionFailed

### Requirement: Generated resolver compile-time safety
The optional generator SHALL resolve approverResolver input entities, emit typed resolver bases using the existing typed views and binding conventions, and diagnose missing or ambiguous inputs at the YAML position. Existing four-kind generated extensions MUST remain source-compatible. The runtime SDK MUST remain dependency-free and the generator MUST add no new package.

#### Scenario: Resolver input rename
- **GIVEN** a typed resolver reading a generated Product field
- **WHEN** an isolated model copy renames that field without changing the resolver source
- **THEN** compilation fails on the missing typed member and succeeds after source restoration, without altering tracked sample files

### Requirement: Value fields in contract records
A value field SHALL reach extensions as a nested object of its parts in the JSON wire record (or null), readable
through the untyped record by field and part, and as a generated read-only typed value per value object. A handler
change or subscriber write to a value field SHALL give the whole nested object, validated by the field rules.

#### Scenario: Rule reads the billing country
- **GIVEN** a rule on Customer that refuses `billing.country` `XX`, written against the generated typed record
- **WHEN** a customer with billing country `XX` is saved through the runtime and through the test helpers
- **THEN** both refuse with the rule's message, and the wire input carried `billing` as a nested object

#### Scenario: Unknown part
- **WHEN** an extension reads part `town` of `billing` through the untyped record
- **THEN** it fails with a message naming `Address`, asking "did you mean 'city'?" and listing the parts

### Requirement: Child contracts see the child
A rule or calculation of a child entity SHALL receive the child record (without the owner), not its root. Root contracts SHALL receive the root's fields only, without its collections.

#### Scenario: Root rule input
- **GIVEN** a rule on Customer, the root of `addresses`
- **WHEN** a customer with two addresses is saved
- **THEN** the rule's wire input has the customer's fields and no `addresses` key

### Requirement: Handler context
A command handler SHALL be able to receive a context next to its record and input: the request id and the port
clients of the ports its contract uses. A handler that overrides only the record-and-input form keeps working. A
handler class that overrides neither form MUST be KARU920 at its source.

#### Scenario: Context form
- **GIVEN** a class deriving from the command handler base that overrides the form with a context
- **WHEN** its command runs
- **THEN** the handler receives the request id and can get the client of each port its contract uses

#### Scenario: Existing handler unchanged
- **GIVEN** the sample's `ApplyPriceChange`, which overrides the record-and-input form only
- **WHEN** `Catalogue.RepriceProduct` runs with percent `10` on a product priced `100.00`
- **THEN** it returns one change, price `110.00`, as before

#### Scenario: Neither form overridden
- **GIVEN** a class with the attribute `Catalogue.ApplyPriceChange` deriving from the command handler base and overriding no `Handle` method
- **WHEN** `karu validate` runs
- **THEN** it reports KARU920 at the class, saying it must override one `Handle` method

### Requirement: Port client API
A port client SHALL call an operation by name with input values by field name (unset fields are null) and return the
output values, read by field name and type like record values; a value field reads as a value record. An unknown field
MUST throw the record API's did-you-mean error. A failed call throws a port failure naming the port and operation.

#### Scenario: Read the output
- **WHEN** a handler calls `Verify` with `{ taxNumber: "de 123 456 789", country: "DE" }` and the adapter answers valid true and taxNumber `DE123456789`
- **THEN** the output reads valid as true and taxNumber as `DE123456789`

#### Scenario: Misspelt output field
- **WHEN** the handler reads `taxNumbr` from the output
- **THEN** it throws asking "did you mean 'taxNumber'?"

### Requirement: Port adapter base
An adapter SHALL derive from the SDK's port adapter base, declare each setting it needs by key with an attribute, and
implement each operation as a public method taking its input type and the call context and returning a task of its
output type. The call context holds the port and operation names, the request id, the idempotency key, the declared
settings, an HTTP client with the binding's timeout and a cancellation token.

#### Scenario: Fake adapter
- **GIVEN** `FakeTaxRegistry` with a method `Verify(TaxNumberQuery input, PortCallContext context)` returning a task of `TaxNumberCheck`
- **WHEN** it is called with taxNumber `de 123 456 789` and country `DE`
- **THEN** it answers valid true and taxNumber `DE123456789` without using the HTTP client

#### Scenario: Cancellation on timeout
- **WHEN** a call outlasts the binding's timeout
- **THEN** the context's cancellation token is cancelled and the HTTP client's requests are cancelled

### Requirement: Typed handler bases with ports
For a command handler contract that declares `uses`, the generated typed base SHALL take the context next to the
typed record and input. For a contract without `uses` the generated source MUST stay byte-identical to before.

#### Scenario: Typed handler with a port
- **GIVEN** `CheckTaxNumber: { kind: commandHandler, input: Customer, uses: [TaxRegistry] }` and the command `VerifyTaxNumber`
- **WHEN** the extension project builds
- **THEN** the generated `CheckTaxNumberCommandHandler` has an abstract `Handle(Customer record, VerifyTaxNumberInput input, HandlerContext context)`

#### Scenario: Handlers without ports unchanged
- **WHEN** the generator runs on a model whose handlers declare no `uses`
- **THEN** the generated sources equal the committed goldens

### Requirement: Test helpers with fake ports
The test helpers SHALL run a handler with fake port clients given by port name. A fake answers each operation with
values a test supplies, records its calls, and checks input and output against the declared types as the runtime
does. The helpers SHALL also build a client that runs a real adapter with given settings, timeout and HTTP client.

#### Scenario: Handler test with a fake port
- **GIVEN** the sample model, the customers extension assembly and a fake `Customers.TaxRegistry` answering `Verify` with valid true and taxNumber `DE123456789`
- **WHEN** a test handles `Customers.VerifyTaxNumber` on a customer with taxNumber `de 123 456 789`
- **THEN** the helper returns one change, taxNumber `DE123456789`, and the fake recorded one call with country `DE`

#### Scenario: Fake answers a wrong type
- **GIVEN** a fake whose `Verify` answer sets valid to the string `yes`
- **WHEN** the handler calls it
- **THEN** the helper fails with the same type message as the runtime

#### Scenario: Real adapter against a stub server
- **GIVEN** `HttpTaxRegistry`, settings baseUrl of a local stub server and apiKey `test-key`, and a timeout of 2 seconds
- **WHEN** a test calls `Verify` through the helper's adapter client
- **THEN** the stub receives a POST with the bearer key, the idempotency key header and the input JSON, and the client returns the stub's answer

### Requirement: Job base and context
The SDK SHALL provide a job base class with one asynchronous run method taking a job context. The context SHALL give
the job name, the run id, the current UTC time from the platform clock, a cancellation token that fires when the host
stops, a paged query read by qualified query name, and a command run by qualified command name with a record id and an
input map. It MUST NOT expose connections, services or the model.

#### Scenario: Sample job
- **GIVEN** `RefreshPremiumFlags` deriving from the job base
- **WHEN** it reads `Catalogue.ActiveProducts` page by page and runs `Catalogue.RefreshPremium` for each row id
- **THEN** it compiles against the SDK alone and every row is visited once

#### Scenario: Refused command result
- **GIVEN** a job that runs a command its rule refuses
- **WHEN** the run method reads the command result
- **THEN** the result is not ok, has status `invalid` and carries the rule's field errors

### Requirement: Job values in the JSON wire format
Query rows and command inputs in the job context SHALL use the JSON wire format of the extension SDK: exact decimals,
dates as `yyyy-MM-dd`, UTC datetimes, references as ids, and paths such as `brand.name` as names.

#### Scenario: Query row values
- **GIVEN** a row of `Catalogue.ActiveProducts` with price `1299.00` and brand Acme
- **WHEN** a job reads it
- **THEN** `Get<decimal>("price")` is `1299.00`, `Get<string>("brand.name")` is `Acme` and `Id` is the product id

### Requirement: Test helpers for jobs
The test helpers SHALL run a job class against a fake job context built from the model's `infra/jobs.yaml`: tests set
the rows each listed query returns and the result of each listed command, read the commands run in order, and set the
clock. A query or command the contract does not list MUST fail with the runtime's message.

#### Scenario: Unit test of the sample job
- **GIVEN** the sample model folder, the sample extension assembly, and two fake rows of `Catalogue.ActiveProducts`
- **WHEN** a test runs `RefreshPremiumFlags` through the helper
- **THEN** the recorded calls are `Catalogue.RefreshPremium` for both row ids, in order

#### Scenario: Unlisted name in a test
- **GIVEN** a job class that runs `Catalogue.PublishProduct`
- **WHEN** a test runs it through the helper
- **THEN** the helper throws with the message naming the contract's listed commands

### Requirement: Identity adapter base
The SDK SHALL provide an identity adapter base class with one synchronous map method. It takes the issuer, the subject,
the ID token claims as type and value pairs in token order, and the roles the model declares, and returns roles and an
optional display name and email. It MUST NOT expose settings, services, connections or the model.

#### Scenario: Adapter compiles against the SDK alone
- **GIVEN** a class `MapGroups` deriving from the identity adapter base that maps claim `groups` value `g-42` to role `Manager`
- **WHEN** its map method is called with claims `groups: g-42` and `groups: g-7`
- **THEN** it compiles against the SDK alone and returns roles `["Manager"]` with no display name or email

#### Scenario: Claims in token order
- **GIVEN** an ID token with `groups` values `b` then `a`
- **WHEN** the adapter reads the claims
- **THEN** it sees `b` before `a`, each as its own pair

### Requirement: Collections in the entity schema
An aggregate root's `EntitySchema` SHALL list its child collections, each name mapped to the child's schema without the owner field. A collection name MUST NOT repeat a field name.

#### Scenario: Name clash
- **GIVEN** an entity schema with a field `lines`
- **WHEN** it is built with a collection also named `lines`
- **THEN** the constructor throws `ArgumentException`

### Requirement: Children in records
An `EntityRecord` SHALL expose the children it carries through `Children(collection)`, and `FromJson`, `Create` and `WriteTo` MUST read and write each carried collection as an array of child records after the fields.

#### Scenario: Round trip
- **GIVEN** an Order record created with one line `{ id: 5, product: (2, "Mug"), quantity: 3 }`
- **WHEN** it is written to JSON and read back
- **THEN** `Children("lines")` holds one line with id 5, product display "Mug" and quantity 3, and the JSON is unchanged

### Requirement: Unknown and unloaded collections
`Children` MUST throw `UnknownFieldException` for a name that is neither a field nor a collection, and `InvalidOperationException` for a collection the record does not carry; it MUST never return an unloaded collection as empty.

#### Scenario: Unloaded collection
- **GIVEN** an Order record created without `lines`
- **WHEN** a handler calls `Children("lines")`
- **THEN** it throws `InvalidOperationException`, and `HasChildren("lines")` is false

### Requirement: Replacing a collection
`HandlerResult.SetChildren(collection, items)` SHALL replace a child collection with the data API's replace semantics: an item with `id` updates that live child, an item without adds one, and a live child left out is deleted. The change MUST travel in the result's `changes` under the collection name as a JSON array.

#### Scenario: Change on the wire
- **GIVEN** a handler that returns `SetChildren("lines", [{ id: 5, product: 2, quantity: 4 }, { product: 9, quantity: 1 }])`
- **WHEN** the invoker runs it
- **THEN** `changes.lines` is `[{"id":5,"product":2,"quantity":4},{"product":9,"quantity":1}]`

### Requirement: Misfit collection changes fail
The invoker MUST fail the call when a replaced collection is unknown, an item names an unknown or computed child field, a value does not fit its field, or an id is not a positive whole number.

#### Scenario: Misfit item
- **GIVEN** a handler that sets `quantity` of a line to `"many"`
- **WHEN** the invoker runs it
- **THEN** the result is a failure that names `quantity` as an int

### Requirement: Generated views read named types and short fields
The source generator SHALL read `types:` and short and typed fields from the `*.app.yaml` files supplied as AdditionalFiles, resolving names across those files as the model loader does. Generated sources for a short-form model MUST equal those for its long-form twin. Generated enums and enum labels SHALL stay per field. A name that does not resolve MUST be reported as KARUG002 at the field.

#### Scenario: Same generated sources
- **GIVEN** a model written with short and typed fields, and the same model written in long form
- **WHEN** each is compiled with the generator
- **THEN** both produce identical generated sources

#### Scenario: Optional short field
- **GIVEN** `order: Order?` on `Cart`
- **WHEN** the generator runs
- **THEN** `Cart.Order` is a nullable `RecordRef`

#### Scenario: Unresolved type name
- **GIVEN** `total: Mony` with no type, entity or value object named `Mony`
- **WHEN** the generator runs
- **THEN** compilation reports KARUG002 at the field and generates no view for that feature

### Requirement: Typed handler data calls for declared targets
For every query, custom command and root entity named in at least one supplied command handler contract's `data:` list, the generator SHALL emit one extension method on `IHandlerData` in the target feature's `<Feature>Data` class, named after the query, the command, or `Create<Entity>`. A target that no supplied contract declares MUST NOT get a method.

#### Scenario: Declared targets get methods
- **GIVEN** `Work: { kind: commandHandler, input: Item, data: { queries: [Items], creates: [Log], commands: [Archive] } }` and an undeclared query `Others`
- **WHEN** the extension project builds
- **THEN** `ItemsData` has the extension methods `Items`, `CreateLog` and `Archive`, and no method `Others`

#### Scenario: Removing the last grant breaks the build
- **GIVEN** a helper calling `data.Archive(id)` and `Archive` named only in `Work`'s `data:` list
- **WHEN** `Archive` is removed from that list and the project builds
- **THEN** the build fails at the call

#### Scenario: Cross-feature target without its file
- **GIVEN** `data: { queries: [Catalogue.StockByProduct] }` and no `catalogue.app.yaml` among the additional files
- **WHEN** the extension project builds
- **THEN** it fails with KARUG002 at `Catalogue.StockByProduct`, asking to supply that feature's file

### Requirement: Typed handler data calls keep the run-time grant
Each generated handler data method SHALL call the existing `Query`, `Run` or `Create` with the target's qualified name, so the runtime refuses a target that the running contract does not declare, with the same message as a string call.

#### Scenario: The grant is still checked at run time
- **GIVEN** `Other: { kind: commandHandler, input: Item }` with no `data:` list, whose handler calls `context.Data.Archive(id)` through a shared helper
- **WHEN** its command runs
- **THEN** the call fails with the same message as `context.Data.Run("Archive", id)`, and the write rolls back

### Requirement: Typed handler data queries
A generated query method SHALL take the query's `params` as typed parameters, required ones first and optional ones as nullable with a null default, each in declaration order, and SHALL return every row of the query as the `from` entity's typed view, reading all pages. A `ref:` parameter MUST be a record id (`long`). A null optional parameter MUST be left out of the call.

#### Scenario: Typed rows
- **GIVEN** `StockByProduct: { from: Stock, select: [id], params: { productId: { ref: Product, required: true } }, where: { product: { param: productId } } }` and a stock row with onHand 5 for product 3
- **WHEN** a handler calls `context.Data.StockByProduct(3)`
- **THEN** it gets one `Stock` with `OnHand` 5, and passing a string for `productId` fails compilation

#### Scenario: Every page
- **GIVEN** a query matching 230 rows
- **WHEN** a handler calls its generated method
- **THEN** it gets 230 rows in the query's order

#### Scenario: Renamed parameter
- **GIVEN** a handler calling `data.StockByProduct(productId: 3)`
- **WHEN** the parameter is renamed to `product` in YAML and the project builds
- **THEN** the build fails at the call

### Requirement: Typed handler data commands and creates
A generated command method SHALL take the record id and a generated `<Command>Args`; a generated create method SHALL take a generated `<Entity>Values` and return the new id. Their properties SHALL use the types of the entity views, with a reference as `long`, a value field as its `<ValueObject>Value` and a child collection as a list of `<Child>Values`. Computed fields MUST NOT appear.

#### Scenario: Run a command with typed input
- **GIVEN** the custom command `ReserveStock` on Stock with input `quantity: { type: int, required: true }`
- **WHEN** a handler calls `context.Data.ReserveStock(7, new() { Quantity = 2 })`
- **THEN** the runtime runs `ReserveStock` on stock 7 with quantity 2, as `Run("ReserveStock", 7, { quantity: 2 })` would

#### Scenario: Create a root with children and a value field
- **GIVEN** an aggregate `Order` with a value field `shipping: Address` and a collection `lines` of `OrderLine`
- **WHEN** a handler creates it with `Shipping = new AddressValue(...)` and two `OrderLineValues`
- **THEN** the order and both lines exist, and the order's shipping parts equal the value given

### Requirement: Required members of typed handler data writes
A field required in the model without a default, other than the ownership field and a snapshot field, MUST be a C# `required` member of its write class. Every other property MUST be nullable and SHALL be left out of the call when null.

#### Scenario: Missing required value
- **GIVEN** `Reservation` with required fields `order`, `stock` and `quantity`, and `status` with a default
- **WHEN** a handler calls `context.Data.CreateReservation(new() { Order = 1, Stock = 7 })`
- **THEN** the build fails because `Quantity` is required, and `Status` may be left out

#### Scenario: Platform fields are optional
- **GIVEN** `Order` with ownership field `owner` (required) and an `OrderLine` snapshot field `sku`
- **WHEN** the extension project builds
- **THEN** `OrderValues.Owner` and `OrderLineValues.Sku` are nullable and not required

### Requirement: Typed handler data name collisions
The generator MUST report KARUG003 when a generated handler data method, class, parameter or property name collides with another in the same scope, for example a custom command `CreateLog` next to the created entity `Log`.

#### Scenario: Create name collides with a command
- **GIVEN** a custom command `CreateLog` and the entity `Log`, both named in `data:` lists
- **WHEN** the extension project builds
- **THEN** it fails with KARUG003 at the second `data:` entry

### Requirement: Query all pages from handler data
The SDK SHALL provide `QueryAll` on `IHandlerData`, which returns every row of a handler data query by reading its pages in order until the rows reach the total or a page is empty. The string calls of `IHandlerData` MUST keep working unchanged.

#### Scenario: QueryAll against the fake
- **GIVEN** a `FakeHandlerData` answering `HeldReservations` with 150 rows
- **WHEN** a test calls `data.QueryAll("HeldReservations", { orderId: 4 })`
- **THEN** it gets the 150 rows in order, and the fake recorded two query calls, pages 1 and 2 of size 100

### Requirement: Record key type in the SDK
The SDK SHALL provide a dependency-free record key type with the canonical text, parsing and composite form of the
record-keys capability. It SHALL convert implicitly from a 64-bit integer, and to one, the latter throwing for a key
that is not a single integer. Two keys are equal when their part types and canonical texts are equal.

#### Scenario: From and to long
- **WHEN** an extension assigns `7L` to a record key and the key back to a `long`
- **THEN** the key's text is `7` and the `long` is 7

#### Scenario: Uuid key to long
- **WHEN** an extension converts a uuid key to `long`
- **THEN** an `InvalidCastException` names the key type uuid

#### Scenario: Composite key built from parts
- **WHEN** an extension builds a key from the parts `"A,B"` and `1`
- **THEN** its text is `A%2CB,1`

### Requirement: Record keys on records, events and handler data
An entity record SHALL expose `Key`, an event record `SourceKey`, a reference `Key` and a job row `Key`. Handler data
SHALL run a command on a record key and create a record returning its key. The existing `long` members and overloads
SHALL keep working for integer keys; reading a `long` id of a non-integer record MUST throw naming `Key`.

#### Scenario: Existing handler unchanged
- **GIVEN** the backoffice sample extensions, which use `long` ids, `SourceId` and `Run(string, long)`
- **WHEN** the solution is built and the sample tests run
- **THEN** they compile without change and pass

#### Scenario: Handler on a uuid entity
- **GIVEN** a handler on a uuid-keyed entity that creates a related record and runs a command on it
- **WHEN** the command runs
- **THEN** `Create` returns the new record's uuid key, `Run` with that key runs the command, and the event the command emits has `SourceKey` equal to that key

#### Scenario: Long id of a string record
- **WHEN** an extension reads `Id` of a record whose key is the string `EU/WEST`
- **THEN** an `InvalidOperationException` says the key is not an integer and names `Key`

### Requirement: Record keys in the JSON wire format
In the wire format between Karu and extensions, a record id, a reference id, an event source id and a job row id
SHALL follow the JSON key rule: a number for an integer key, a string for a uuid or string key. Wire messages of
integer-keyed records MUST stay byte-identical.

#### Scenario: Integer wire unchanged
- **GIVEN** a handler invocation on Product 7
- **WHEN** the request is serialized
- **THEN** it is byte-identical to before this change

#### Scenario: String key on the wire
- **GIVEN** a handler invocation on territory `EU/WEST`
- **WHEN** the extension reads the record
- **THEN** `Key` is `EU/WEST` and a reference to a uuid shipper has `Key` equal to its uuid

### Requirement: Typed views expose the key
Every generated entity view SHALL expose `Key`, unless a field of the entity already generates a property named `Key`. A view of an integer-keyed entity SHALL keep `Id` as `long?`. Generated
handler data calls SHALL take and return `RecordKey` for an entity whose key is not an integer, and a reference write
value SHALL be `RecordKey` when its target's key is not an integer; integer targets keep `long`.

#### Scenario: Uuid entity view
- **GIVEN** `Shipper` with `id: uuid` and `Territory` with `shipper: { ref: Shipper }` in a model compiled by the generator
- **WHEN** an extension uses the generated `Territory` view and the typed create of a `Territory`
- **THEN** `Key` returns the territory's key, the typed create takes the shipper reference as a `RecordKey`, and the solution builds

#### Scenario: Compiler and runtime agree on ids
- **GIVEN** a model with each `id:` form
- **WHEN** the generator's projection and the runtime metamodel read it
- **THEN** both give every entity the same key type and assignment

#### Scenario: Field named key
- **GIVEN** an entity with a field `key: string`
- **WHEN** the generator runs
- **THEN** the view's `Key` property is that field, no record-key `Key` is generated, and there is no diagnostic
