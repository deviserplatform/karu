## MODIFIED Requirements

### Requirement: Contract declaration
A feature MAY declare `contracts`, keyed by PascalCase name. Each contract SHALL declare `kind`: `calculation`, `rule`,
`commandHandler` (with `input`, see command-handlers), `eventHandler` (with `event`, see event-subscribers), or `approverResolver` (with same-feature entity `input`, no `output` or `event`). A
calculation and a rule declare `input`, an entity of the same feature. A calculation MUST declare `output` (string,
int, decimal, bool, date or datetime); no other kind may. Names MUST be unique among the feature's element names.
Violations use KARU901.

#### Scenario: Contracts load
- **GIVEN** contracts `IsPremium: { kind: calculation, input: Product, output: bool }` and `PremiumNeedsWarranty: { kind: rule, input: Product }`
- **WHEN** the model is loaded and the metamodel built
- **THEN** feature `catalogue` holds contracts `Catalogue.IsPremium` (calculation, input `Catalogue.Product`, output bool) and `Catalogue.PremiumNeedsWarranty` (rule) in that order

#### Scenario: Calculation without output
- **GIVEN** a contract `{ kind: calculation, input: Product }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU901 at the contract name, saying a calculation declares `output`

#### Scenario: Rule with output
- **GIVEN** a contract `{ kind: rule, input: Product, output: bool }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU901 at `output`, saying a rule has no output

#### Scenario: Input in another feature
- **GIVEN** a contract in feature `catalogue` with `input: Orders.Order`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU901 at `Orders.Order`, saying a contract's input is an entity of its own feature

#### Scenario: Unknown kind
- **GIVEN** a contract with `kind: handler`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `handler` listing `calculation`, `rule`, `commandHandler`, `eventHandler` and `approverResolver`

#### Scenario: Contract named like an entity
- **GIVEN** an entity `Product` and a contract `Product` in the same feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the contract name saying `Product` is already an entity in this feature

### Requirement: Unused contract warning
A contract that nothing uses SHALL be a KARU908 warning at its name. A calculation is used by a computed field, a rule
by a `rules` list, a command handler by a command's `handler`, an event handler by a subscriber, and an approver resolver by an approval step.

#### Scenario: Declared but unused
- **GIVEN** a contract `IsPremium` that no field uses
- **WHEN** the model is loaded
- **THEN** loading succeeds with a KARU908 warning at `IsPremium`

#### Scenario: Event handler without subscriber
- **GIVEN** a contract `RecordPriceChange: { kind: eventHandler, event: ProductRepriced }` that no subscriber names
- **WHEN** the model is loaded
- **THEN** loading succeeds with a KARU908 warning at `RecordPriceChange`

### Requirement: Implementation diagnostics point at C# source
An implementation-side diagnostic SHALL give the C# source file, relative to the model root when inside it, and the
line of the class's `Calculate`, `Check`, `Handle` or `Resolve` method, read from the project's portable PDB. Without a PDB it
MUST give the DLL path at line 1.

#### Scenario: Source line from the PDB
- **GIVEN** a built class `IsPremium` in `extensions/Catalogue.Extensions/IsPremium.cs` whose `Calculate` method starts on line 9, with the wrong output type
- **WHEN** the model is validated
- **THEN** the KARU918 diagnostic reads `extensions/Catalogue.Extensions/IsPremium.cs:9:1: error KARU918: ...`

## ADDED Requirements

### Requirement: Approver resolver matching
An approverResolver contract SHALL have exactly one resolver implementation with its declared input entity, using the existing missing, wrong-kind and duplicate implementation diagnostics. A resolver used by an approval step MUST count as used. A resolver MUST NOT require a new extension invocation channel.

#### Scenario: Resolver implementation and source diagnostic
- **GIVEN** an approval step names a resolver contract but its implementation derives from a rule base
- **WHEN** extensions are loaded
- **THEN** KARU917 names approverResolver as the expected kind and points to the implementation source when its portable PDB is present

#### Scenario: Used resolver has no unused warning
- **GIVEN** a correctly implemented resolver named by an approval step
- **WHEN** the model and extensions load
- **THEN** it produces no KARU908 warning for that resolver
