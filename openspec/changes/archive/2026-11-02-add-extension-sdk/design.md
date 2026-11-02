# Design: add-extension-sdk

## Context

See proposal.md for the motivation. The current state that shapes the approach:

- The loader (`Karu.Model`) reads YAML into a position-carrying tree (`YamlTree`). It checks every file against an
  embedded JSON Schema (`schemas/app.schema.json`), then runs C# rules (`Rules/*.cs`, called from
  `ModelRules.Apply`). Each rule reports a `Diagnostic(file, line, col, severity, code, message)`. `MetamodelBuilder`
  builds the immutable `AppModel` (`Karu.Metamodel`) only when there are no errors, and throws
  `InvalidOperationException("Unvalidated ...")` on input the rules should have caught.
- `Karu.Metamodel` references no project. `LayerBoundaryTests` checks that its `Karu.Metamodel` namespace never uses
  `Karu.Metamodel.Ui` or `.Infra` types.
- Writes live in `Karu.Data`: `RecordService.Create/Update/Delete` and `CommandService.Run`. Each opens one
  connection and one transaction, validates with `FieldRules`, checks references, writes through `IDialectWrites`,
  commits, and reads back. Errors are `FieldError(field, code, message)`. The runtime (`ApiEndpoints`) maps them to
  400/404/409/422 with `{ errors: [...] }`. There is no 500 mapping today.
- Diagnostic codes are grouped by hundreds in `src/Karu.Model/Diagnostics/Codes.cs`. 1xx–8xx are in use, and 9xx is
  free.
- The extensions spike (`spikes/extensions/`) proved the record API, the loader (a collectible ALC, loading from
  bytes, the SDK shared with the default context), one invoker for both kinds, the JSON round trip, exact decimals, and
  field-error checking. It is reference only. Port its ideas, never its paths, and do not copy its diagnostic numbers.
- The migration generator writes alter scripts for added columns (add-alter-migrations), so a new nullable column
  needs no extra migration work.
- The sample (`samples/backoffice`) is read by many test projects (Model, Metamodel, Ui, Runtime, CLI, provider
  migration goldens, web e2e through `web/e2e/serve.sh`). `TestSupport.CopyBackoffice` copies every folder except
  `data/`.

User decisions for this change (clarify on 2026-11-02):
1. Karu never builds extensions. It loads the newer of the Debug and Release build output. A missing DLL is an error
   and a stale DLL is a warning.
2. `reads` is declaration-only. Extensions receive only their input record.
3. When a stored field is added, existing rows keep NULL until they are next saved. This is a stated limit.

Settled before this change: stored calculations recalculate on save, and staleness when a referenced record changes is
a stated limit.

## Goals / Non-Goals

**Goals:**
- Authors write a calculation or a rule as a small C# class against an untyped, read-only record. Karu finds it, checks
  it against the YAML contract at load and calls it through one invoker.
- Every YAML/code mismatch is a diagnostic with file and line, YAML side and C# side alike.
- Stored computed values are always fresh after a save of their own record, in the same transaction, on both dialects.
- Extension code can be unit-tested without a database or a running runtime.

**Non-Goals:**
- The typed Roslyn source generator (ADR-0004, later change).
- An out-of-process host or a second language (ADR-0005 keeps the door open, nothing more).
- Hot reload of extensions (ADR-0010) and unloading. A restart picks up a rebuilt DLL.
- Handlers, events, subscribers, approver resolvers, connector ports.
- A data-read API for `reads`, child collections, cascading recalculation, a recalculate command.
- NuGet packaging of the SDK. It is a project reference for now.
- Rules on `kind: delete`.

## Decisions

### D1. Projects and dependency direction

```text
Karu.Extensions.Sdk      (no references)          author API, wire format, IExtensionInvoker
        ^
Karu.Extensions          (Sdk, Metamodel)          SchemaMap, InProcessInvoker, ExtensionAssemblyLoader,
        ^      ^                                   ContractMatcher, SourceLocator
        |      |
Karu.Data      Karu.Model (adds ref to Karu.Extensions)   ExtensionLoader: discovery + Diagnostics
        ^      ^
Karu.Runtime, Karu.Cli                              composition
Karu.Extensions.Testing  (Karu.Model)               test helpers
```

- `src/Karu.Extensions.Sdk` holds what extension authors and every host share: `EntityRecord`, the schema
  descriptors, `[KaruContract]`, `Calculation<TOut>`, `Rule`, `RuleResult`, the JSON wire format, `IExtensionInvoker`
  and `InvocationResult`. It references nothing (a csproj-parsing test). The invoker interface lives here because it
  is the protocol (ADR-0005), and the test helpers and a future out-of-process host need it without platform internals.
- `src/Karu.Extensions` is the in-process host: it maps the metamodel to descriptors, loads assemblies, matches
  them, and invokes. It references only the SDK and `Karu.Metamodel`, so `Karu.Data` can use it without the YAML
  stack.
- Discovery and diagnostics live in `Karu.Model` (`src/Karu.Model/Extensions/ExtensionLoader.cs`). Only the loader
  knows YAML positions (needed for KARU915 at the contract name) and owns `Diagnostic` and `Codes`. `Karu.Model` gains
  a project reference to `Karu.Extensions`.
- `Karu.Metamodel` gains plain records only (`ContractDef`, etc.) and no reference. The application model therefore
  never sees UI, infrastructure or extension host types (the existing `LayerBoundaryTests` covers the new types).
- Rejected: one `Karu.Extensions` project for everything, referencing `Karu.Model`. That would make `Karu.Data` depend
  on YamlDotNet and NJsonSchema. Also rejected: the SDK referencing `Karu.Metamodel`, which would expose platform
  internals to authors.

### D2. YAML keywords (the only schema additions)

In `schemas/app.schema.json`:
- Top level `contracts`: `additionalProperties` of `definitions/contract`, so that a wrong-case name is a KARU305 naming
  error, not an unknown key. Each contract has `kind` (enum `calculation`, `rule`), `input` (the ref pattern
  `^([A-Z][A-Za-z0-9]*\.)?[A-Z][A-Za-z0-9]*$`), `output` (enum `string, int, decimal, bool, date, datetime`), and
  `reads` (array of ref-pattern strings, `minItems: 1`). `required: [kind, input]` and `additionalProperties: false`.
  Kind-dependent `output` is a C# rule (no `if/then`, `SchemaKeywordTests`).
- `definitions/field`: append `computed` (ref-pattern string) and `stored` (boolean) after `renamedFrom`, so the
  allowed-keys message keeps its current prefix (`ModelLoaderTests` asserts `type, ref, required, ..., scale` with
  `Contains`).
- Entity: append `rules` (array of ref-pattern strings, `minItems: 1`) after `readonlyWhen`.
- Command: append `rules` (same shape) after `sets`. The allowed-keys message becomes
  `Allowed keys: on, kind, transition, field, availableWhen, input, sets, rules`.
- The top-level allowed-keys message becomes `entities, queries, stateMachines, commands, permissions, contracts`.

YAML holds no logic. Thresholds, arithmetic and branches stay in C#. `reads` is a dependency declaration, not a query.

### D3. Metamodel shape

- `ContractKind { Calculation, Rule }`, plus `ContractDef(string Name, string Feature, ContractKind Kind, string Input,
  FieldType? Output, IReadOnlyList<string> Reads)`. `Input` and `Reads` are qualified entity names, and
  `QualifiedName => Feature.PascalCase + "." + Name`. The constructor throws when a calculation has no output, a rule
  has one, or the output is `Id`, `Ref` or `Enum`.
- `FeatureDef.Contracts` (init, default empty). `AppModel.Contracts` and `AppModel.FindContract(qualified)`.
- `FieldDef` gains optional last constructor parameters `computed: string?` (the qualified contract) and
  `stored: bool`, plus `IsComputed`, `Stored` and `HasColumn => !IsComputed || Stored`. The constructor throws on
  `stored` without `computed`, or `computed` with `required`. The builder passes `readOnly: true` for computed fields.
  Optional parameters keep every existing caller compiling.
- `EntityDef.Rules` and `CommandDef.Rules` (init, `IReadOnlyList<string>` of qualified rule contracts, default empty),
  plus `EntityDef.Columns` (the fields with `HasColumn`, in field order). `DisplayField` skips fields without a column.
- `MetamodelBuilder` builds contracts per feature, and qualifies `computed`, `rules` and `reads` names with
  `Qualify(feature, name)` like references.

### D4. Diagnostic codes and messages (all constants added in group 1)

Model side (YAML, group 3, `src/Karu.Model/Rules/ContractRules.cs` plus hooks):

| Code | Constant | Where | Message (pinned) |
| --- | --- | --- | --- |
| KARU901 | ContractShape | contract | `contract 'IsPremium' is a calculation and declares no output; add output: string, int, decimal, bool, date or datetime` / `contract 'X' is a rule; a rule has no output` (at `output`) / `contract 'X' has input 'Prodct', which is not an entity of feature 'catalogue'; did you mean 'Product'?` / `contract 'X' has input 'Orders.Order'; a contract's input is an entity of its own feature 'catalogue'` |
| KARU902 | ComputedTarget | `computed` value | `field 'premium' is computed by 'IsPremum', which feature 'catalogue' does not declare; did you mean 'IsPremium'?` / `field 'premium' is computed by 'PremiumNeedsWarranty', which is a rule; computed names a calculation` / `field 'premium' of 'Product' is computed by 'X', whose input is 'Catalogue.Brand'` / `calculation 'IsPremium' returns bool, but field 'premium' is string` |
| KARU903 | ComputedShape | offending key | `a computed field declares only type, computed, stored, precision, scale and renamedFrom (stored fields only); remove 'required'` / `'stored' needs 'computed': only computed fields are stored` / `a computed field's type is string, int, decimal, bool, date or datetime` / `renamedFrom applies to stored fields; 'label' is calculated on read and has no column` / `'computed' applies to entity fields only, not to command inputs` (same for `stored`) |
| KARU904 | RuleTarget | rules item / `rules` key | `'PremiumNeedsWarrnty' is not a contract of feature 'catalogue'; did you mean 'PremiumNeedsWarranty'?` / `'IsPremium' is a calculation; rules names rules only` / `rule 'PremiumNeedsWarranty' has input 'Catalogue.Product', not 'Catalogue.Brand'` / `rule 'X' is listed twice` / `delete commands take no rules yet` |
| KARU905 | ReadsTarget | reads item | `reads names entities only; 'AllProducts' is a query` (command, contract, page likewise) / `'StokItem' is not an entity of feature 'inventory'; did you mean 'StockItem'?` / `feature 'Inventry' is not listed in app.yaml` |
| KARU906 | ReadsCycle | closing reads item | `reads makes features depend on each other in a cycle: orders → inventory → orders` |
| KARU907 | NotStoredInQuery | path | `'label' is calculated on read and has no column; only stored fields can be used in queries, conditions, user filters and views` |
| KARU908 | UnusedContract (warning) | contract name | `contract 'IsPremium' is not used by any computed field or rules list` |

Existing codes are extended, not duplicated:
- KARU305 covers contract-name casing.
- KARU505 covers a contract named like an entity, query or command. `UiRules` also checks pages against contracts.
- KARU808 covers a `sets` target that is computed:
  `sets target 'premium' is computed; computed fields are calculated, not set`.

Implementation side (group 4, from `ExtensionLoader`):

| Code | Constant | Location | Message (pinned) |
| --- | --- | --- | --- |
| KARU911 | ExtensionFolder (warning) | the folder or file | `extensions/Scratch is ignored: an extension project folder holds Scratch.csproj` / `extensions/notes.txt is ignored: extensions/ holds project folders only` |
| KARU912 | ExtensionNotBuilt | `<Project>.csproj`:1:1 | `extension project Catalogue.Extensions is not built (no bin/Debug or bin/Release net10.0 Catalogue.Extensions.dll); run dotnet build extensions/Catalogue.Extensions` |
| KARU913 | ExtensionStale (warning) | `<Project>.csproj`:1:1 | `bin/Debug/net10.0/Catalogue.Extensions.dll is older than IsPremium.cs; run dotnet build extensions/Catalogue.Extensions` |
| KARU914 | ExtensionLoadFailed | the DLL:1:1 | `extensions/Catalogue.Extensions/bin/Debug/net10.0/Catalogue.Extensions.dll could not be loaded: <exception message>` |
| KARU915 | ContractNotImplemented | contract name in YAML | `contract 'Catalogue.PremiumNeedsWarranty' (rule) has no implementation in Catalogue.Extensions` (projects comma-separated, or `; the model has no extension projects`) |
| KARU916 | UnknownContract | class source | `IsPremum implements contract 'Catalogue.IsPremum', which the model does not declare; did you mean 'Catalogue.IsPremium'?` |
| KARU917 | ContractKind | class source | `IsPremium implements contract 'Catalogue.IsPremium' as a rule, but the model declares it as a calculation` |
| KARU918 | ContractOutput | class source | `IsPremium returns decimal, but contract 'Catalogue.IsPremium' declares output bool` |
| KARU919 | DuplicateImplementation | second class | `contract 'Catalogue.IsPremium' is already implemented by Catalogue.Extensions.IsPremium (extensions/Catalogue.Extensions/IsPremium.cs:9)` |
| KARU920 | UnusableImplementation | class source | `IsPremium derives from Calculation but has no [KaruContract] attribute` / `... is not public` / `... has no public parameterless constructor` (abstract classes are skipped silently) |

The `Codes.cs` summary comment gains `9xx contracts and extensions`.

### D5. SDK API (`src/Karu.Extensions.Sdk`)

- `enum FieldKind { Id, String, Int, Decimal, Bool, Date, DateTime, Enum, Ref }`, `FieldSchema(Name, Kind, IsComputed)`,
  `EntitySchema(QualifiedName, Fields)`, `ContractSchema(QualifiedName, ContractKind Kind, EntitySchema Input,
  FieldKind? Output)` and `enum ContractKind { Calculation, Rule }` (the SDK's own enum, apart from the metamodel's).
- `EntityRecord` (sealed, read-only):
  - `Entity` and `Id` (`long?`).
  - `Get<T>(field)`, with T one of string, int, decimal, bool, `DateOnly`, `DateTime`, their nullables, and `long` for
    the id.
  - `IsNull(field)`, and `Ref(field)` returning `RecordRef(long Id, string Display)?`.
  - `static FromJson(EntitySchema, JsonElement)`, `static Create(EntitySchema, IReadOnlyDictionary<string, object?>)`
    and `ToJson()`.
  - A record built for a calculation is flagged `forCalculation`, and reading a computed field from it throws
    `ComputedFieldException`.
- Errors are `UnknownFieldException` (did-you-mean by edit distance ≤ 2, known fields listed in declaration order) and
  `FieldTypeException` for a wrong type or a null read as a non-nullable type. The messages follow the spike:
  `Catalogue.Product.price is null; read it as Decimal? instead.`
- `[KaruContract(string qualifiedName)]` (`AttributeUsage(Class, Inherited = true)`).
- `abstract class Calculation<TOut> : ICalculation` with `abstract TOut Calculate(EntityRecord record)` and
  `Type OutputType => typeof(TOut)`.
- `abstract class Rule : IRule` with `abstract RuleResult Check(EntityRecord record)`.
- `RuleResult.Ok`, `RuleResult.Fail(string? field, string message)`, `RuleResult.Fail(params RuleError[])`, and
  `RuleError(string? Field, string Message)`.
- Wire format: `WireFormat.Write(Utf8JsonWriter, FieldKind, object?)` and `WireFormat.Read(FieldKind, JsonElement)`.
  - Decimals are written with `WriteNumberValue(decimal)` and read with `GetDecimal()`.
  - Dates are `yyyy-MM-dd`, datetimes UTC `yyyy-MM-dd'T'HH:mm:ss.fff'Z'`, references `{ "id", "display" }`.
  - This is the invocation format, different from the data API's string decimals (ADR-0005). The two never meet:
    `Karu.Data` converts typed values on both sides.
- `interface IExtensionInvoker { Task<InvocationResult> InvokeAsync(string contract, JsonElement input,
  CancellationToken ct = default); }`.
- `InvocationResult { Contract, Kind, Value (JsonElement?), Valid (bool?), Errors (IReadOnlyList<RuleError>),
  Failure (string?) }`. Exactly one of Value, Valid and Failure is set (a calculation that returns null has
  Value = JSON null). It also has `ToJson()` and `FromJson()`.

### D6. Discovery and loading

`ExtensionLoader.Load(LoadedModel loaded, AppModel model) → ExtensionLoadResult(IReadOnlyList<Diagnostic> Diagnostics,
IExtensionInvoker? Invoker)` lives in `Karu.Model.Extensions`. The invoker is null when there are errors.

1. Folders: `extensions/*` in ordinal order, skipping `*.Tests` (KARU911 for the rest, per D4).
2. Output: `bin/Debug/net10.0/<P>.dll` and `bin/Release/net10.0/<P>.dll`. The loader takes the one with the later
   `LastWriteTimeUtc` (Debug on a tie). None means KARU912. Staleness compares the newest `*.cs` or `*.csproj` under
   the project folder, skipping `bin/` and `obj/`, with the DLL's write time (KARU913).
3. Load (`ExtensionAssemblyLoader` in `Karu.Extensions`): one non-collectible `AssemblyLoadContext` per project.
   - The DLL and PDB are read into memory (`LoadFromStream`), so the file is never locked (Windows).
   - `Karu.Extensions.Sdk` resolves to the host's copy from the default context, which gives one type identity.
   - Other dependencies resolve through `AssemblyDependencyResolver` on the DLL path.
   - `BadImageFormatException`, `FileLoadException` and `ReflectionTypeLoadException` become KARU914.
   - Collectible contexts and unloading are hot-reload work (ADR-0010), not needed for start-once.
4. Match (`ContractMatcher` in `Karu.Extensions`): every public or non-public non-abstract class that implements
   `ICalculation` or `IRule`.
   - The attribute names the contract. The base class gives the kind, and `Calculation<TOut>`'s `TOut` (nullable
     unwrapped) gives the output: string → String, int → Int, decimal → Decimal, bool → Bool, DateOnly → Date and
     DateTime → DateTime.
   - The matcher returns neutral `MatchProblem(kind, contract, type, source location)` records. `ExtensionLoader` maps
     them to codes and adds YAML positions for KARU915 (the contract key node is found in `loaded`'s YAML tree; the
     model root is `loaded.Root`).
5. Source location (`SourceLocator` in `Karu.Extensions`): the portable PDB is read with
   `System.Reflection.Metadata.MetadataReaderProvider.FromPortablePdbStream`. The method is the `Calculate` or `Check`
   override; the location is its first non-hidden sequence point's document and start line, at column 1. The path is
   relative to the model root when inside it, with forward slashes. With no PDB, the location is the DLL at 1:1.
6. When there are no errors, the result holds an `InProcessInvoker` built from the matched instances (one instance
   per class, created once).

A model with no contracts and no `extensions/` folder gets no diagnostics and an invoker with no contracts. Rejected
alternatives: running `dotnet build` (slow, needs the SDK at runtime, hides build errors in startup logs); a publish
folder (one more command to forget). Rejected: scanning DLLs anywhere under `extensions/`, which would pick up test
projects and copies.

### D7. Invoker and schema mapping

- `SchemaMap.Entity(EntityDef)` (in `Karu.Extensions`) maps every field (platform `deletedAt` excluded) to
  `FieldSchema`, and `SchemaMap.Contract(ContractDef, AppModel)` maps a contract to `ContractSchema`.
- `InProcessInvoker(IEnumerable<BoundContract>)`, where `BoundContract(ContractSchema, object Implementation)`.
  `InvokeAsync`:
  - parses the input with `EntityRecord.FromJson` (strict; flagged for calculations);
  - calls `Calculate` or `Check`;
  - writes a calculation's value with `WireFormat.Write(output kind)`;
  - turns a rule error on a field the input schema lacks into `Failure`;
  - turns any exception into `Failure = "Contract 'X' failed: <message>"`;
  - returns a completed task.
- Engines call it synchronously (`.GetAwaiter().GetResult()`). `Karu.Data` is synchronous Dapper today. An
  out-of-process invoker would make the save pipeline async, which is a later change, noted in Risks.
- Rejected: a synchronous interface. ADR-0005 names `InvokeAsync`, and the wire host will need it.

### D8. Save pipeline (groups 6 and 8, `Karu.Data`: calculations, then rules)

`RecordService` and `CommandService` take an optional last constructor parameter `IExtensionInvoker? extensions`.
When an entity has computed fields or rules and no invoker was given, they throw `InvalidOperationException` on first
use. Without computed fields and rules the existing paths are untouched.

Order inside the existing transaction:
1. Live check, availability checks, field validation with defaults, and reference checks: unchanged. Any error
   returns as today, and no extension is called.
2. The proposed record:
   - create: the validated values plus defaults, id null;
   - update: the validated values plus the stored state fields, read in the transaction;
   - command: the stored record, read in the transaction, plus `sets` and the transition target.

   Reads inside the transaction pass `tx` (SQLite refuses a command without the pending transaction).
3. Stored computed fields, in declaration order: call the calculation with a record that holds only the non-computed
   fields (D5), convert the result (`WireFormat.Read`), and check it against the field. A decimal must fit the
   precision and scale, and `FieldRules.ValidateFields` is reused on a one-field body. A misfit is an extension
   failure.
4. Rules, when the entity or command has any:
   - computed fields that are not stored are calculated too, so rules see every field;
   - then the entity's rules run, then the command's rules (an explicit `kind: create|update` command's rules on
     create and update; a custom command's rules on run);
   - all rules run, and every `RuleError` becomes `FieldError(field, "rule", message)` in rule order;
   - any error rolls back: 422 for create and update (`CreateResult`/`UpdateResult` errors), `CommandStatus.Invalid`
     for commands.
5. The write includes the stored computed columns (insert values, update set list, and the command's guarded update).
6. Commit, then read back. A read returns computed fields that are not stored by calculating them (D9).

An `InvocationResult.Failure` at any step throws `ExtensionFailedException(contract, failure)` (new, in
`Karu.Data.Records`). The `using` blocks roll back.

### D9. Reads, storage and queries (groups 5 and 6)

- Group 5:
  - `ModelSnapshot.From` and both DDL generators use `EntityDef.Columns`. A stored computed field is an ordinary
    nullable column (`required: false`), and a field that is not stored is absent.
  - Snapshot format stays 2. The `computed` flag is not stored, so turning an optional field into a stored computed
    one of the same type is no migration.
  - `QueryResolver` selects `Columns` only, for ById, List, Lookup and Matching, and the `/api/data` sort and filter
    allow-lists exclude fields without a column. An unknown sort or filter field gets the existing 400 errors.
  - `FieldRules` reports a computed field present in a body as `readOnly` with
    `"<Label> is calculated and cannot be set."` (state fields keep their message, other read-only fields theirs).
- Group 6: `RecordService.Get`, `List` and the read-backs fill in fields that are not stored by invoking their
  calculation on the read record, row by row. That costs about 5 µs per call in process (spike Q7). Lookups never
  include them (the display field has a column, D3).

### D10. HTTP mapping and UI metadata (group 9)

- `ApiEndpoints` maps `ExtensionFailedException` to 500 `{ errors: [{ field: null, code: "extensionFailed", message:
  "<Contract> failed." }] }` for every data and command endpoint. It logs the failure text at Error with the contract
  and request path, and never returns it.
- Rule errors are ordinary 422 errors, already mapped.
- `EffectiveUi`:
  - detail page fields mark computed fields `ReadOnly = true` (beside the state-field case);
  - `CreateSections` drops computed fields like state fields;
  - computed list pages mark a computed column that is not stored as not sortable;
  - user filters never offer fields that are not stored (KARU907 already refuses them in YAML).
- The web renderer needs no change: it already disables and never sends `readOnly` fields.

### D11. Runtime and CLI composition (groups 4 and 9)

- `karu validate` (group 4): `ModelLoader.Load`; if there are errors, print and exit 1 as today. Otherwise
  `MetamodelBuilder.Build(loaded)`, then `ExtensionLoader.Load(loaded, model)`, then print all diagnostics
  sorted as `ModelLoader.Finish` does, with the summary line, and exit 1 on any error. The output format is
  unchanged.
- `RuntimeHost.Build` (group 9): after the model build and before data-source selection, it calls
  `ExtensionLoader.Load(loaded, model)`. It switches from `MetamodelBuilder.Build(root, ...)` to `ModelLoader.Load` plus
  `MetamodelBuilder.Build(loaded)` so it holds both. Errors throw `RuntimeStartupException(2, diagnostics + "model has errors; fix them (see
  karu validate) before starting the runtime")`, and warnings are logged like model warnings. The invoker is passed
  to `RecordService` and `CommandService` through their optional parameter (`RecordActions` evaluates conditions only
  and needs none).
- `karu ui`, `migrations add` and `migrate` do not load extensions. They work on a model whose extensions are not built
  yet, which keeps the BA flow free of the .NET build.

### D12. reads semantics and the cycle check (group 3)

- `reads` items resolve like `ref` targets (same feature, or `Feature.Entity` with the feature listed). A name that
  resolves to a query, command, contract or UI page of that feature is KARU905 with its kind. Any other unresolved
  name is KARU905 with a did-you-mean.
- Layer rules: a contract's `input` is an entity of its own feature (KARU901), and `reads` names application entities
  only (KARU905). So the application model never reaches UI or infrastructure elements through contracts.
- Cycle: there is a directed edge from feature A to feature B when a contract of A reads an entity of B, with B ≠ A.
  The check is a DFS in manifest order, and each cycle is reported once at the reads item whose edge closes it. The
  path is printed with folder names, `orders → inventory → orders`. Reference fields are not edges: mutual references
  between features are legal and are the migration generator's concern.
- Calculations cannot read computed fields (D5), so there is no cycle between calculations of one entity, and no
  ordering rule is needed.

### D13. Test helpers (`src/Karu.Extensions.Testing`, group 7)

```csharp
var host = ExtensionTestHost.Load("<model folder>", typeof(IsPremium).Assembly);
var product = host.Record("Catalogue.Product", new() { ["price"] = 1500m, ["warrantyMonths"] = 6 });
bool premium = host.Calculate<bool>("Catalogue.IsPremium", product);
RuleOutcome outcome = host.Check("Catalogue.PremiumNeedsWarranty", product); // Valid, Errors
```

- `Load` builds the metamodel (throwing `ExtensionTestException` with the diagnostics on model errors). It matches
  only the given assembly's classes: contracts it does not implement are fine, every other mismatch throws with the
  same message as `karu validate`. The assembly is already loaded in the test's context, so no ALC is used.
- `Record` validates field names (did-you-mean), converts values with `EntityRecord.Create`, and leaves unset fields
  null. Rules see computed values only when the test sets them; calculations reject them as at runtime.
- `Calculate` and `Check` go through `InProcessInvoker` and JSON, so serialisation is exercised. A `Failure` throws
  `ExtensionTestException` with the failure text.
- No test-framework reference. It references `Karu.Model`, and through it `Karu.Extensions` and the SDK.

### D14. Sample (group 10)

- `catalogue.app.yaml`:
  - Product gets `premium: { type: bool, computed: IsPremium, stored: true }` after `status`, and
    `rules: [PremiumNeedsWarranty]`.
  - Add `contracts: { IsPremium: { kind: calculation, input: Product, output: bool }, PremiumNeedsWarranty: { kind:
    rule, input: Product } }`.
  - `catalogue.ui.yaml` is unchanged, so `premium` lands in the final untitled section after `status`.
- `extensions/Catalogue.Extensions/`:
  - `IsPremium` returns `price >= 1000`.
  - `PremiumNeedsWarranty` returns `Fail("warrantyMonths", "Premium products need at least 12 warranty months.")`
    when price ≥ 1000 and warrantyMonths < 12. The rule computes from price itself. It may also read `premium`, but
    the explicit price check keeps it correct for rows whose `premium` is still NULL.
  - The thresholds are chosen so every existing sample-based test and e2e seed stays valid: seeds at 1299.00 use
    warrantyMonths 12 or 24, and the others are below 1000.
- `extensions/Catalogue.Extensions.Tests/`: xunit tests through the helpers.
- Both projects go in `Karu.slnx` under `/samples/`.
- Migration: `dotnet run --project src/Karu.Cli -- migrations add samples/backoffice add_premium` writes
  `0002_add_premium.sql` for both dialects (nullable `premium` column) and the snapshot. `0001_create_catalogue.sql`
  and its goldens stay byte-identical.
- `web/e2e/serve.sh` builds `samples/backoffice/extensions/Catalogue.Extensions` before copying the sample. The copy
  then carries `bin/`.

### D15. Sample-based test fixes (group 10 owns them)

Changing the sample moves sample-derived assertions:
- `PilotModelTests` field list;
- `SampleUiTests` sections and list columns;
- `DefaultUiTests` or `EffectiveUiTests` where they use the pilot;
- the CLI `ui` golden output, if one prints the pilot;
- provider `SampleMigrationTests` (scripts 0001 and 0002);
- `web/e2e/smoke.spec.ts` `FIELDS` and the detail section checks.

Group 10 greps for `warrantyMonths", "status"` and `"status"]` in `tests/` and `web/e2e/` and updates each match. No
earlier group touches the sample.

## Risks / Trade-offs

- [The untyped field names are strings, so a typo fails only when that code path runs] → Specific messages with
  did-you-mean (D5), test helpers that make unit tests cheap, and the typed generator in a later change (ADR-0004).
- [A stale stored value after a referenced record changes, and NULL in old rows] → Stated limits in the spec and the
  SDK README. Rules in the sample do not rely on the stored value.
- [No isolation: an extension can crash or hang the process] → Trusted code only (ADR-0005). Exceptions become a 500
  `extensionFailed` with rollback. Hangs are not handled (no timeout in process).
- [The sync-over-async invoker call] → The in-process invoker returns completed tasks, so there is no deadlock risk. An
  out-of-process invoker must first make the save pipeline async. Noted in the SDK README.
- [A stale DLL loaded after a source edit] → KARU913 warning, and the runtime logs it at startup.
- [Debug and Release builds of different ages] → The newer one wins, and the chosen path is printed in KARU913/914
  messages. Documented.
- [A sample copy in tests carries `bin/` and `obj/`] → Acceptable size. Tests that need a changed extension use their
  own fixtures.
- [Test fixture extension projects are built through `ProjectReference ReferenceOutputAssembly="false"`] → `dotnet
  test Karu.slnx` builds them before the tests run. Fixture folders live under `tests/Karu.Extensions.Tests/fixtures/`
  and are not in the solution.
- [`Microsoft.CodeAnalysis` is not available to compile failure cases at test time, as the spike did] → Real
  fixture projects instead, so no new package (D6, tasks group 4).

## Migration Plan

- A model without `contracts` and `extensions/` behaves exactly as before. No migration is needed.
- For the sample: rebuild (`dotnet build Karu.slnx` builds the extension project) and run `karu migrate
  samples/backoffice`. Script 0002 adds the nullable `premium` column. Existing products show `premium: null` until
  they are next saved. Nothing to roll back beyond restoring the previous database copy (SQLite) or schema
  (PostgreSQL). The column is nullable and unused by older code.
- Developers must build extension projects before `karu validate` or starting the runtime. Errors say so (KARU912).

## Open Questions

- NuGet packaging of `Karu.Extensions.Sdk` and `Karu.Extensions.Testing` (package ids, versioning) waits for the first
  extension outside this repository. It does not change the API.
- Whether `reads` should later scope a data-read API to the declared entities is for the change that adds that API.
