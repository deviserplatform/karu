# Spec Delta

## MODIFIED Requirements

### Requirement: Contract declaration
A feature MAY declare `contracts`, keyed by PascalCase name. Each contract SHALL declare `kind`: `calculation`, `rule`,
`commandHandler` (with `input`, see command-handlers) or `eventHandler` (with `event`, see event-subscribers). A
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
- **THEN** loading fails with a schema error at `handler` listing `calculation`, `rule`, `commandHandler` and `eventHandler`

#### Scenario: Contract named like an entity
- **GIVEN** an entity `Product` and a contract `Product` in the same feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the contract name saying `Product` is already an entity in this feature

### Requirement: Unused contract warning
A contract that nothing uses SHALL be a KARU908 warning at its name. A calculation is used by a computed field, a rule
by a `rules` list, a command handler by a command's `handler`, and an event handler by a subscriber.

#### Scenario: Declared but unused
- **GIVEN** a contract `IsPremium` that no field uses
- **WHEN** the model is loaded
- **THEN** loading succeeds with a KARU908 warning at `IsPremium`

#### Scenario: Event handler without subscriber
- **GIVEN** a contract `RecordPriceChange: { kind: eventHandler, event: ProductRepriced }` that no subscriber names
- **WHEN** the model is loaded
- **THEN** loading succeeds with a KARU908 warning at `RecordPriceChange`

### Requirement: Contracts matched to implementations
At load, each declared contract SHALL have exactly one implementation across all extension projects. Every mismatch
MUST be reported in one run, at its own place: KARU915 contract without implementation (at the contract in YAML),
KARU916 undeclared contract, KARU917 wrong kind, KARU918 wrong output type, KARU919 second implementation, KARU920
unusable class (no contract attribute, not public, abstract, or no public parameterless constructor).

#### Scenario: Contract without implementation
- **GIVEN** the contract `PremiumNeedsWarranty` and an extension project that does not implement it
- **WHEN** the model is validated
- **THEN** validation fails with KARU915 at `PremiumNeedsWarranty` in `features/catalogue/catalogue.app.yaml`, naming the contract's kind and the extension projects searched

#### Scenario: Wrong kind
- **GIVEN** a class deriving from the rule base class with the attribute `Catalogue.IsPremium`, a calculation in the model
- **WHEN** the model is validated
- **THEN** validation fails with KARU917, saying the class implements `Catalogue.IsPremium` as a rule but the model declares a calculation

#### Scenario: Wrong output
- **GIVEN** a class with the attribute `Catalogue.IsPremium` that returns decimal, while the contract declares output bool
- **WHEN** the model is validated
- **THEN** validation fails with KARU918, saying the class returns decimal and the contract declares bool

#### Scenario: Misspelt contract name
- **GIVEN** a class with the attribute `Catalogue.IsPremum`
- **WHEN** the model is validated
- **THEN** validation fails with KARU916, saying the model declares no contract `Catalogue.IsPremum` and asking "did you mean 'Catalogue.IsPremium'?"

#### Scenario: Two implementations
- **GIVEN** two classes in different extension projects, both with the attribute `Catalogue.IsPremium`
- **WHEN** the model is validated
- **THEN** validation fails with KARU919 at the second class, naming the first

#### Scenario: All mismatches reported at once
- **GIVEN** an extension project with a wrong-kind class and a wrong-output class, and a contract without implementation
- **WHEN** the model is validated
- **THEN** all three errors are reported in one run

#### Scenario: Subscriber class for a command handler
- **GIVEN** a class deriving from the event subscriber base class with the attribute `Catalogue.ApplyPriceChange`, a command handler in the model
- **WHEN** the model is validated
- **THEN** validation fails with KARU917, saying the class implements `Catalogue.ApplyPriceChange` as an event handler but the model declares a command handler

### Requirement: Implementation diagnostics point at C# source
An implementation-side diagnostic SHALL give the C# source file, relative to the model root when inside it, and the
line of the class's `Calculate`, `Check` or `Handle` method, read from the project's portable PDB. Without a PDB it
MUST give the DLL path at line 1.

#### Scenario: Source line from the PDB
- **GIVEN** a built class `IsPremium` in `extensions/Catalogue.Extensions/IsPremium.cs` whose `Calculate` method starts on line 9, with the wrong output type
- **WHEN** the model is validated
- **THEN** the KARU918 diagnostic reads `extensions/Catalogue.Extensions/IsPremium.cs:9:1: error KARU918: ...`
