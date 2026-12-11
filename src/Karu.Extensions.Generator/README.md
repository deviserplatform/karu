# Typed extension generator

This optional, netstandard2.0 incremental generator reads only `*.app.yaml` supplied
as compiler `AdditionalFiles`, plus `app.yaml` for its application-wide `types:` (a feature
field that names an application type without `app.yaml` among the files is KARUG002). It does not discover folders, read UI/infrastructure
files or reference the runtime model assemblies. The same linked
`src/Shared/ModelYamlReader.cs` parses application YAML for both compiler and runtime;
schema/layer validation remains the runtime loader's responsibility.

The generator implements entity/command-input/event views and all five contract
kinds: calculation, rule, commandHandler, eventHandler and approverResolver. Both analyzer project
references and locally packed consumers are verified without compiler-server state.
The existing sample's typed implementations remain unchanged in this slice.

## Analyzer distribution

For a source checkout, reference the SDK normally and the generator as an analyzer,
and supply application files explicitly (paths below are relative to the consumer):

```xml
<ItemGroup>
  <ProjectReference Include="../../src/Karu.Extensions.Sdk/Karu.Extensions.Sdk.csproj" />
  <ProjectReference Include="../../src/Karu.Extensions.Generator/Karu.Extensions.Generator.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  <AdditionalFiles Include="catalogue.app.yaml" />
</ItemGroup>
```

The generator's target-path dependency target passes both its own DLL and YamlDotNet
to csc as analyzers. YamlDotNet is not a runtime dependency of the consumer.

To create a local package from the repository root:

```sh
dotnet pack src/Karu.Extensions.Generator/Karu.Extensions.Generator.csproj -c Release -o src/Karu.Extensions.Generator/obj/local-feed -p:PackageVersion=0.0.0-local -p:UseSharedCompilation=false
```

Add that absolute feed path as a package source in the consumer's NuGet.Config, and
replace the analyzer ProjectReference with the following (retain the normal SDK
reference and AdditionalFiles):

```xml
<PackageReference Include="Karu.Extensions.Generator" Version="0.0.0-local" PrivateAssets="all" />
```

The package contains the generator and YamlDotNet DLLs only under
`analyzers/dotnet/cs`, never under `lib/` or `ref/`, and contains no Roslyn DLLs or
runtime dependency groups. `SuppressDependenciesWhenPacking` removes inappropriate
framework dependency groups for this analyzer-only payload; warning policies remain
enabled. All compiler package references remain private.

For the reproducible cold-consumer recipe, run:

```sh
dotnet build-server shutdown
dotnet test tests/Karu.Extensions.Generator.Tests -p:UseSharedCompilation=false --filter 'FullyQualifiedName~ConsumerBuildTests|FullyQualifiedName~AnalyzerPackageTests' --logger 'console;verbosity=detailed'
```

The serialized tests use unique source trees, bin/obj artifacts, local feeds, package
versions and NuGet caches. Both positive consumers implement and invoke all five
contract kinds. A separate parser-stripped package must fail with a real missing
YamlDotNet generator diagnostic, not just missing generated declarations. ZIP/nuspec,
actual csc analyzer arguments, restored assets and consumer assembly references are
checked. Every child build explicitly disables shared compilation; load/crash
diagnostics CS8784/CS8785/CS8032 are errors. Scratch directories are deleted in
teardown; actual commands, exits and logs remain under the ignored
`tests/Karu.Extensions.Generator.Tests/TestResults/consumers/` evidence directory.

`.github/workflows/sdk-consumers.yml` runs the same nonshared consumer gates on push
and pull requests using .NET 10. It does not introduce a frontend or database pipeline.

## Generated API

The feature filename determines its qualifier using `Naming.PascalCase` semantics:
`order-management.app.yaml` becomes `Karu.Generated.OrderManagement`.
Entity and contract declarations keep their model names; field properties uppercase
only the first character (`warrantyMonths` becomes `WarrantyMonths`). C# keywords
are escaped, never silently renamed. Generated hint names use qualified declaration
identities, not workspace paths or process-dependent hashes.

For entities `Product` and `Brand`, and contracts
`IsPremium: { kind: calculation, input: Product, output: bool }` and
`CheckProduct: { kind: rule, input: Product }`:

```csharp
using Karu.Generated.Catalogue;
using Karu.Extensions.Sdk;

public class Premium : IsPremiumCalculation
{
    public override bool? Calculate(Product input) => input.Price > 1000m;
}

public class CheckImplementation : CheckProductRule
{
    public override RuleResult Check(Product input) => RuleResult.Ok;
}
```

These signatures are compiled and invoked in `ContractGenerationTests`. A generated
base inherits its qualified `[KaruContract("Catalogue.IsPremium")]` binding;
implementations do not repeat attributes. `ContractName` is a qualified string
constant on each generated base. The existing runtime matcher skips abstract bases,
reads inherited attributes and checks outputs through the original base chain.

Each entity is a `readonly partial struct` implementing `IRecordView<TSelf>`:
`Product.Wrap(record)`/`new Product(record)` validate `record.Entity`, retain the exact
record (no value copies), and expose `Record`, qualified `EntityName`, nullable `Id`,
typed read-only properties and nested `Fields` constants such as
`Product.Fields.WarrantyMonths`. The hidden `deletedAt` platform field is not exposed;
the implicit id is read through `record.Id`, not treated as a declared field.
Every view also has `Key` (a nullable `RecordKey`); `Id` exists only for an int-keyed
entity, so a view of an entity with `id: uuid` or an assigned string id has `Key` alone.
An entity with a field named `key` keeps its own property and gets no generated `Key`.
Typed handler data follows the key type of the target: `Create` and the `Run` id are
`RecordKey` for a uuid or string entity and `long` for an int one, a `ref` write value or
query parameter is a `RecordKey` for a non-int target, and an assigned key is the
required `Id` of the entity's `...Values`.

## Types and nulls

| YAML | CLR |
| --- | --- |
| string | string |
| int | int |
| decimal | decimal (no conversion through floating point) |
| bool | bool |
| date | System.DateOnly |
| datetime | System.DateTime (existing UTC validation applies) |
| enum | `<Entity><Property>` enum, exact declared names only |
| ref | SDK RecordRef (id and display, never a target-entity load) |

Required fields are non-nullable and throw a field-specific error when an underlying
record is missing a value. Optional fields remain nullable even with YAML defaults.
Computed fields appear in the view but preserve the record's existing
`ComputedFieldException` when read from calculation input. Default/unpopulated
struct instances do not create an entity record; use `Wrap` on a real record.

Calculation outputs are always nullable (`bool?`, `decimal?`, `DateOnly?`, etc., or
`string?`), because null is already a valid runtime calculation result. Rules return
the existing `RuleResult`. Sealed untyped bridges prevent overriding the wrapping
path. Untyped SDK implementations and typed implementations coexist, with no new
runtime SDK dependencies or changed wire/result formats. Dynamic writes and stale
assemblies still require runtime validation.

## Command handlers

Every declared command has a distinct `<Command>Input` read-only view over its
existing input EntityRecord. It exposes `CommandName`, `Record`, `Wrap`, typed input
properties and `Fields` constants, but no entity id. Explicit standard commands
(`kind: create`, `update`, `delete`) have no business input fields. Custom commands
omit `kind` and declare input fields directly under `input:` (not `input.fields`).
Required/optional input semantics match entity fields, including enums and refs;
command enum names use `<Command>Input<Property>`.

A commandHandler contract generates `<Contract>CommandHandler`, with one typed
abstract overload per command bound to it. For the `Stock` contract and commands
`ReceiveStock` (required quantity), `AdjustStock` (required quantity/reason) and
`ClearStock` (explicit update), the implementation is:

```csharp
public sealed class StockImpl : StockCommandHandler
{
    public override HandlerResult Handle(Product record, ReceiveStockInput input) =>
        HandlerResult.Ok.Set(Product.Fields.Count, input.Quantity);
    public override HandlerResult Handle(Product record, AdjustStockInput input) =>
        HandlerResult.Ok.Set(Product.Fields.Count, input.Quantity + input.Reason.Length);
    public override HandlerResult Handle(Product record, ClearStockInput input) => HandlerResult.Ok;
}
```

The sealed `Handle(EntityRecord, EntityRecord)` dispatcher selects the overload by
qualified `input.Entity`, then wraps both records. Unlike input schemas are never
merged: `ReceiveStockInput.Reason` does not exist. Qualified handler bindings and
commands from other supplied features are supported. Wrong command/record identities
fail before entering typed business code. An unused contract still has an attributed
abstract base; its sealed dispatcher rejects every invocation. Return the original
`HandlerResult`; generated `ContractName`/`CommandName` constants are qualified names.
These cases are compiled/invoked in `HandlerGenerationTests` and `ProjectionParityTests`.

## Events and subscribers

An event is declared as `ProductRepriced: { fields: { price: decimal } }`, and an
event handler contract as `RecordChange: { kind: eventHandler, event: ProductRepriced }`.
It generates `ProductRepricedEvent` and `RecordChangeEventSubscriber`:

```csharp
public sealed class Subscriber : RecordChangeEventSubscriber
{
    public override SubscriberResult Handle(ProductRepricedEvent e) =>
        SubscriberResult.Ok.Create("PriceChange", new System.Collections.Generic.Dictionary<string, object?>
        { ["price"] = e.Price, ["product"] = e.SourceId });
}
```

The event view's `Record` is the exact original EventRecord, `Event` is the qualified
event name, `SourceEntity`/`SourceId`/`SourceKey` retain source metadata, and `EventName` is a
qualified constant. Its checked constructor/`Wrap` rejects the wrong event. Field
properties are nullable for all six scalar types because event fields can be absent;
events have no required flag, enum/ref fields or implicit id. `Fields` contains the
payload field-name constants. The subscriber's sealed `Handle(EventRecord)` wraps
before calling the typed overload, returning the original `SubscriberResult`.

Cross-feature `event: Catalogue.ProductRepriced` uses
`Karu.Generated.Catalogue.ProductRepricedEvent`, not an inferred entity type. Supply
both the subscriber feature and `catalogue.app.yaml` as AdditionalFiles. A missing
event feature is KARUG002 on the YAML reference, with a request to include its file.
`EventGenerationTests` compiles/invokes both same-feature and cross-feature cases.

Typed reads do not turn result dictionaries into typed writes. Handler change types,
subscriber permitted targets, payload validation, permission checks and transactional
rollback remain the existing runtime's responsibility. No write builders, serializers,
reference navigation or new invocation protocol are generated, except the handler data
write classes of [Handler data](#handler-data) (ADR-0038).

## Approver resolvers

`AccountManagerOf: { kind: approverResolver, input: Product }` generates
`AccountManagerOfApproverResolver`. The suffix is always appended to the contract
name; for example, `PickApprover` generates `PickApproverApproverResolver`.
The base carries the inherited qualified contract binding, and its sealed
`Resolve(EntityRecord)` bridge wraps the existing entity view before calling:

```csharp
public sealed class ManagerResolver : AccountManagerOfApproverResolver
{
    public override System.Collections.Generic.IReadOnlyList<string> Resolve(Product record) =>
        record.Price > 1000m ? new[] { "dev:manager.dev" } : System.Array.Empty<string>();
}
```

Return stable identity subjects, never IDs, roles or writes. The SDK keeps ordering,
case and duplicates; the approval engine later checks persisted/current eligibility
and deduplicates ordinally. Empty selections are valid resolver results, not a
promise that a required approval step can activate. No identity is provisioned by
selection. Resolver code must remain pure and must not perform external calls.

In extension unit tests, use the existing JSON invocation channel through:

```csharp
var host = ExtensionTestHost.Load(modelFolder, typeof(ManagerResolver).Assembly);
var product = host.Record("Catalogue.Product", new() { ["price"] = 1500m });
var subjects = host.Resolve("Catalogue.AccountManagerOf", product);
```

Typed and untyped implementations use the same helper and wire format. Failures
throw ExtensionTestException; wrong entity/helper/contract inputs retain qualified
diagnostics. `ResolverGenerationTests`, `ResolverHelperTests`, and
`ResolverConsumerRenameTests` exercise typed bridging, inherited binding, malformed
output, input/collision diagnostics, isolated field rename failure/restoration and
an explicit rebuild inspecting generated sources only in ignored obj artifacts.
Both cold consumer modes compile and invoke all five contract kinds with shared
compilation disabled. The shared sample model is not edited by these experiments.

## Handlers with ports

A `commandHandler` contract with a non-empty `uses` list generates abstract
`Handle(<Record> record, <Command>Input input, HandlerContext context)` methods and a sealed
context-form `Handle(EntityRecord, EntityRecord, HandlerContext)` override that dispatches to them;
the sealed two-argument form throws `InvalidOperationException` ("<Contract> uses ports and
runs with a context."). Contracts without `uses` generate the same source as before.

## Handler data

A command handler reads queries, creates root records and runs custom commands through
`context.Data` (`IHandlerData`), for the targets named in its contract's `data:` lists.
For every query, root entity and custom command named in a `data:` list of any supplied
contract, the generator emits one extension method on `IHandlerData` in the target
feature's static class `<Feature>Data` (namespace `Karu.Generated.<Feature>`, ADR-0038):

```csharp
using Karu.Generated.Catalogue;
using Karu.Generated.Sales;

foreach (var stock in context.Data.StockByProduct(productId))      // IReadOnlyList<Stock>
{
    if (stock.OnHand - stock.Reserved < quantity) throw new HandlerDataException("Insufficient stock.");
    context.Data.ReserveStock(stock.Id!.Value, new() { Quantity = quantity });
    context.Data.CreateReservation(new() { Order = orderId, Stock = stock.Id.Value, Quantity = quantity });
}
```

* A query keeps its name. Its `params` are typed parameters, required ones first and
  optional ones as nullable `= null`, each in declaration order: `string`, `int`,
  `decimal`, `bool`, `DateOnly` (`date`), `DateTime` (`datetime`) and `long` for a
  `ref:` parameter (a record id). A null optional parameter is left out. The method
  returns every row as the `from` entity's view, read page by page with
  `HandlerDataExtensions.QueryAll`. Use `data.Query(...)` to read one page.
* A custom command keeps its name and takes the record id and a `<Command>Args`; the
  `args` parameter is optional when no input field is required, and absent when the
  command has no input fields.
* A root entity is `Create<Entity>(<Entity>Values)` and returns the new id.

`<Command>Args` and `<Entity>Values` are sealed classes with `init` properties typed as
in the views, except that a reference is a record id (`long`). A value field takes its
`<ValueObject>Value`, and a collection of an aggregate root takes
`IReadOnlyList<<Child>Values>`. A field that is required in the model and has no default
is a C# `required` member, so leaving it out fails the build (CS9035). The ownership
field and snapshot fields are nullable even when required, because the platform fills
them. Every other property is nullable too, and a null one is left out of the call, so
the platform's default applies. Computed fields are not there. Enums are sent by their
declared names, references as ids and value fields as their parts.

The `data:` lists stay the permission boundary. Each method calls the string `Query`,
`Run` or `Create` with the target's qualified name, so the runtime still refuses a
target that the running contract does not declare, with the same message. A shared
helper may call a method that another contract declares: that compiles, and is refused
at run time under a contract that does not declare it. When the last `data:` entry that
names a target is removed, its method is removed too, and a call to it fails the build.
The string calls, `FakeHandlerData` and the test helpers are unchanged; the typed calls
reach a fake as the string calls would.

Name parameters in a call to a query that has two parameters of the same type
(`data.Between(from: a, to: b)`): reordering them in YAML then breaks the build instead of
swapping values. When two imported features both have a target of the same name, the
call is ambiguous. Name the class instead: `CatalogueData.StockByProduct(context.Data, id)`.

Targets that handler data cannot use get no method; the model loader reports them. These
are a query with `sql:`, without `id` in `select` or with an unknown `from`, a child
entity, and a standard command. A collection command (ADR-0033) gets no method either,
because it takes a collection item: use `Run`. A target in another feature whose
`.app.yaml` is not supplied is KARUG002 at the `data:` entry. A generated name that
collides is KARUG003 at the later `data:` entry. Examples: a custom command `CreateLog`
next to a created `Log`, a write class named like an existing generated type, a field
named `toValues` or like its class, a query parameter named `data`, or a query named
`Parameters` or `Rows`. `HandlerDataGenerationTests` compiles and invokes these cases.

## Diagnostics and incremental behavior

All diagnostics are errors located in the supplied additional file:

* KARUG001: unreadable or invalid YAML, including the shared reader's original code,
  message and location for parser failures.
* KARUG002: unsupported projection shape/type or unresolved required reference,
  including a `data:` target in a feature that is not supplied.
* KARUG003: duplicate feature identity or generated member/type name collision,
  including the handler data names of [Handler data](#handler-data).

An invalid feature does not emit its declarations. Other application sections remain
the runtime validator's responsibility; this is not full model validation.
Per-file text/projection value equality caches unchanged parsing, including a new
AdditionalText instance with identical contents. Changing/removing a file updates or
removes generated members and types; input enumeration order does not affect output.
The pipeline never combines with the entire C# compilation and honors cancellation.

Generated declarations exist only in the compilation by default and must never be
committed or maintained. Future explicit source inspection must target ignored `obj/`.

## API verification

```sh
dotnet test tests/Karu.Extensions.Generator.Tests -p:UseSharedCompilation=false
dotnet test tests/Karu.Extensions.Tests -p:UseSharedCompilation=false
```

Tests compile and execute generated code against the real SDK, compare naming and
YAML diagnostics with the runtime, exercise all scalar/ref/enum/null/computed cases,
verify inherited matching, assert signature/field rename compiler errors, and track
cached parsing plus changed/added/reordered/removed additional inputs.
