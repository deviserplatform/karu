# Spec Delta

## MODIFIED Requirements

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

### Requirement: Contract attribute and base classes
An implementation SHALL be a public, non-abstract class with a public parameterless constructor and a direct or inherited attribute naming its contract as `<Feature>.<Name>`. A calculation SHALL derive from the calculation base of its output type, a rule from the rule base, a command handler from the command handler base, and an event handler from the event subscriber base. Generated contract bases SHALL satisfy these rules without repeating an attribute on the concrete class.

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

## ADDED Requirements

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
- **THEN** typed entity views and all four contract kinds compile without missing-parser or generator-load diagnostics

#### Scenario: Missing dependency is caught
- **GIVEN** the same package with its parser DLL deliberately removed in an isolated test copy
- **WHEN** the consumer builds without shared compilation
- **THEN** the test detects the generator dependency failure and cannot pass on missing generated types alone

### Requirement: Sample proves compile-time rename safety
The sample SHALL implement all four contract kinds using generated bases, typed reads and generated field constants while keeping its existing results. An automated experiment SHALL build the sample against an isolated YAML copy, rename a field its implementation reads, require a C# missing-member build error, and restore a passing build. The tracked sample model MUST remain unchanged.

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
