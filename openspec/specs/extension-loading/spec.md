# extension-loading Specification

## Purpose
Declares extension contracts in the application model and finds their C# implementations under the model's
`extensions/` folder. Every mismatch between YAML and code is reported at load, with file and line, before the
runtime serves a request.

## Requirements

### Requirement: Contract declaration
A feature MAY declare `contracts`, keyed by PascalCase name; each SHALL declare `kind`: `calculation`, `rule`,
`commandHandler`, `eventHandler`, `approverResolver` or `rowFilter` (which declares `entity`). Calculations, rules
and approver resolvers declare `input`, a same-feature entity; approver resolvers declare no `event`. Only a
calculation declares `output`, and it MUST (string, int, decimal, bool, date or datetime). Names MUST be unique
within the feature. Violations use KARU901.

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
- **THEN** loading fails with a schema error at `handler` listing `calculation`, `rule`, `commandHandler`, `eventHandler`, `approverResolver` and `rowFilter`

#### Scenario: Contract named like an entity
- **GIVEN** an entity `Product` and a contract `Product` in the same feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the contract name saying `Product` is already an entity in this feature

### Requirement: Contract reads
A contract MAY declare `reads`, a list of entities (`Entity` or `<Feature>.<Entity>`) whose data the implementation
depends on. Each item MUST name an entity of the application model. A name that resolves to a query, command,
contract or page, or to nothing, MUST be KARU905, with a did-you-mean for a close entity name.

#### Scenario: Reads another feature's entity
- **GIVEN** feature `orders` with contract `StockIsAvailable: { kind: rule, input: Order, reads: [Inventory.StockItem] }` and feature `inventory` declaring `StockItem`
- **WHEN** the model is loaded
- **THEN** loading succeeds and the contract's reads hold `Inventory.StockItem`

#### Scenario: Reads a query
- **GIVEN** a contract with `reads: [AllProducts]`, where `AllProducts` is a query
- **WHEN** the model is loaded
- **THEN** loading fails with KARU905 at `AllProducts`, saying `reads` names entities only and `AllProducts` is a query

### Requirement: No feature cycles through reads
The validator SHALL build a feature graph with an edge from a contract's feature to the feature of each entity it
reads, other features only. A cycle MUST be KARU906 at the `reads` item that closes it, naming the features in cycle
order. Reference fields MUST NOT count as edges.

#### Scenario: Two features read each other
- **GIVEN** a contract in `orders` reading `Inventory.StockItem` and a contract in `inventory` reading `Orders.Order`
- **WHEN** the model is loaded
- **THEN** loading fails with one KARU906 error naming `orders → inventory → orders`

#### Scenario: Read of the own feature
- **GIVEN** a contract in `catalogue` with `reads: [Brand]`
- **WHEN** the model is loaded
- **THEN** loading succeeds with no cycle error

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

### Requirement: Extensions folder convention
Every folder `extensions/<Project>/` holding `<Project>.csproj` SHALL be an extension project. Folders whose name ends
in `.Tests` MUST be skipped. A folder without its project file, or a file directly under `extensions/`, MUST be a
KARU911 warning, and it is ignored. A model without an `extensions/` folder has no extension projects.

#### Scenario: Test project skipped
- **GIVEN** `extensions/Catalogue.Extensions/` and `extensions/Catalogue.Extensions.Tests/`, each with its project file
- **WHEN** extensions are discovered
- **THEN** only `Catalogue.Extensions` is an extension project

#### Scenario: Folder without project file
- **GIVEN** a folder `extensions/Scratch/` without `Scratch.csproj`
- **WHEN** extensions are discovered
- **THEN** a KARU911 warning names `extensions/Scratch` and says it is ignored

### Requirement: Built output is loaded, never built
Karu SHALL load `bin/Debug/net10.0/<Project>.dll` or `bin/Release/net10.0/<Project>.dll`, the newer if both exist, and
MUST NOT build. With no DLL it MUST be KARU912 at the project file. A DLL older than the project's newest source
file (`.cs` or `.csproj`, outside bin and obj) MUST be a KARU913 warning. Both say `dotnet build extensions/<Project>`.

#### Scenario: Not built
- **GIVEN** `extensions/Catalogue.Extensions/Catalogue.Extensions.csproj` and no build output
- **WHEN** the model is validated
- **THEN** validation fails with KARU912 at `extensions/Catalogue.Extensions/Catalogue.Extensions.csproj`, saying to run `dotnet build extensions/Catalogue.Extensions`

#### Scenario: Sources newer than the build
- **GIVEN** a built extension project whose `.cs` file was changed after the build
- **WHEN** the model is validated
- **THEN** validation reports a KARU913 warning at the project file with the same hint, and loads the existing DLL

#### Scenario: Release build is newer
- **GIVEN** a Debug and a newer Release build of the same project
- **WHEN** extensions are loaded
- **THEN** the Release DLL is loaded

### Requirement: Load failures are diagnostics
An extension DLL that cannot be loaded (not a .NET assembly, or a missing dependency) MUST be KARU914 at the DLL
path. Loading MUST NOT lock the DLL file, and the SDK MUST be shared with the host, so SDK types have one identity.

#### Scenario: Not an assembly
- **GIVEN** a `bin/Debug/net10.0/Catalogue.Extensions.dll` that is not a .NET assembly
- **WHEN** the model is validated
- **THEN** validation fails with KARU914 at that DLL path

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
line of the class's `Calculate`, `Check`, `Handle` or `Resolve` method, read from the project's portable PDB. Without a PDB it
MUST give the DLL path at line 1.

#### Scenario: Source line from the PDB
- **GIVEN** a built class `IsPremium` in `extensions/Catalogue.Extensions/IsPremium.cs` whose `Calculate` method starts on line 9, with the wrong output type
- **WHEN** the model is validated
- **THEN** the KARU918 diagnostic reads `extensions/Catalogue.Extensions/IsPremium.cs:9:1: error KARU918: ...`

### Requirement: Validate and startup match extensions
`karu validate` SHALL load and match extensions when the model has no errors, and print their diagnostics in the
existing format and order with the model's own. The runtime SHALL do the same at startup and MUST refuse to start
(exit 2) on any error, printing every diagnostic. `karu ui`, `karu migrations add` and `karu migrate` do not load extensions.

#### Scenario: Valid sample with extensions
- **GIVEN** the sample model with its extension project built
- **WHEN** `karu validate samples/backoffice` runs
- **THEN** it prints `model is valid` and exits 0

#### Scenario: Runtime refuses a contract without implementation
- **GIVEN** a model whose contract has no implementation
- **WHEN** the runtime starts
- **THEN** it exits 2 and prints the KARU915 diagnostic and the line saying to fix the model (see `karu validate`)

#### Scenario: Model errors come first
- **GIVEN** a model with a schema error and an unbuilt extension project
- **WHEN** `karu validate` runs
- **THEN** it reports the schema error only, and does not load extensions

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
