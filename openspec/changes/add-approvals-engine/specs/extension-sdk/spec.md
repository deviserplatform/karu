## MODIFIED Requirements

### Requirement: Contract attribute and base classes
An implementation SHALL be a public, non-abstract class with a public parameterless constructor and a direct or inherited attribute naming its contract as `<Feature>.<Name>`. A calculation SHALL derive from the calculation base of its output type, a rule from the rule base, a command handler from the command handler base, an event handler from the event subscriber base, and an approver resolver from the approver resolver base. Generated contract bases SHALL satisfy these rules without repeating an attribute on the concrete class.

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

## ADDED Requirements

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
