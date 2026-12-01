# Extensions

Some logic does not belong in YAML: a price threshold, a check against an outside registry, a nightly clean-up. Karu puts that logic in **extensions**, small C# classes in your application repository. The model declares what an extension is for (a calculation, a rule, a command handler and so on), and the C# class implements it. Karu loads the built DLL, matches every class to its declaration, and reports a mismatch as a model problem. This page shows how to set up extension projects against the NuGet packages of a Karu release, without the Karu source. The full API is in the [extension SDK reference](../../../src/Karu.Extensions.Sdk/README.md).

## What you need

- The .NET 10 SDK. Models without extensions do not need it.
- The `.nupkg` files of the Karu release you run. Each GitHub Release ships them next to the bundles:

  | Package | What it is | You reference it from |
  | --- | --- | --- |
  | `Karu.Extensions.Sdk` | The base classes, records and results extensions are written against | the extension project |
  | `Karu.Extensions.Generator` | An optional compiler add-on that writes typed classes from your `*.app.yaml` files | the extension project, as an analyzer |
  | `Karu.Extensions.Testing` | `ExtensionTestHost`, to unit-test extensions without a database | the test project |
  | `Karu.Model`, `Karu.Extensions`, `Karu.Metamodel` | Libraries the testing package depends on | nothing; they come in on their own |

From v0.1.2, the packages are also on nuget.org. With such a release, skip steps 1 and 2 below: the `PackageReference` lines restore from nuget.org like any other package. Earlier releases are only on their release pages, so you restore them from a folder, as shown below.

## Set up the repository

The finished layout, with the model at the repository root:

```text
my-app/
  app.yaml
  features/...
  infra/...
  migrations/...
  packages/                         the six Karu .nupkg files
  NuGet.Config
  Directory.Build.props
  extensions/
    Catalogue.Extensions/
      Catalogue.Extensions.csproj
      IsPremium.cs
    Catalogue.Extensions.Tests/     never loaded by Karu: the name ends in .Tests
      Catalogue.Extensions.Tests.csproj
      CatalogueExtensionTests.cs
```

Add `bin/` and `obj/` to `.gitignore` next to `data/`.

### 1. Download the packages

Download the six `.nupkg` files of your release into `packages/`, from the release page in a browser or with the GitHub CLI:

```bash
gh release download v0.1.0 --repo karthicksundararajan/karu --pattern '*.nupkg' --pattern SHA256SUMS.txt --dir packages
cd packages && sha256sum -c --ignore-missing SHA256SUMS.txt && cd ..
```

Use your release's version instead of `0.1.0` everywhere on this page. Commit the folder, or download it in CI before the build. Either way, every developer and every build uses the same files. If you prefer a folder outside the repository, such as `~/karu-packages`, put its absolute path in `NuGet.Config` below.

### 2. NuGet.Config

At the repository root, add the folder as a package source. The mapping takes every `Karu.*` package from that folder only, and everything else (test frameworks, for example) from nuget.org:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="karu" value="packages" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="karu">
      <package pattern="Karu.*" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
```

A relative `value` is relative to `NuGet.Config`.

### 3. Directory.Build.props

Settings every project in the repository shares. `KaruVersion` keeps the package version in one place:

```xml
<Project>
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <KaruVersion>0.1.0</KaruVersion>
  </PropertyGroup>
</Project>
```

The target framework must be `net10.0`: Karu loads only `bin/<Configuration>/net10.0/`.

### 4. The extension project

Each extension project lives in its own folder `extensions/<Project>/`, and the project file has the folder's name. One project per feature is a good default.

```xml
<!-- extensions/Catalogue.Extensions/Catalogue.Extensions.csproj -->
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <KaruModelRoot Condition="'$(KaruModelRoot)' == ''">$(MSBuildThisFileDirectory)../..</KaruModelRoot>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Karu.Extensions.Sdk" Version="$(KaruVersion)" />
    <PackageReference Include="Karu.Extensions.Generator" Version="$(KaruVersion)" PrivateAssets="all" />
    <AdditionalFiles Include="$(KaruModelRoot)/app.yaml;$(KaruModelRoot)/features/**/*.app.yaml" />
  </ItemGroup>

</Project>
```

- `KaruModelRoot` is the model folder, two levels above the project.
- `AdditionalFiles` hands `app.yaml` and every feature's `*.app.yaml` to the generator. Keep all features in it, so that a subscriber to another feature's event finds that event. `app.yaml` holds the application-wide types; without it, a field that uses one is KARUG002.
- Without the generator, drop its `PackageReference` and the `AdditionalFiles` line, and write untyped classes (see below).

### 5. The test project

```xml
<!-- extensions/Catalogue.Extensions.Tests/Catalogue.Extensions.Tests.csproj -->
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.11.0" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.5" />
    <PackageReference Include="Karu.Extensions.Testing" Version="$(KaruVersion)" />
    <ProjectReference Include="..\Catalogue.Extensions\Catalogue.Extensions.csproj" />
  </ItemGroup>

  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>

</Project>
```

The testing package works with any test framework; xunit is only an example.

## Declare, then implement

Every extension that the application model calls is a **contract**. You declare it under `contracts:` in a feature's `*.app.yaml`, use it from the model, and implement it in one C# class. From the sample's `catalogue.app.yaml`:

```yaml
entities:
  Product:
    fields:
      price:          { type: decimal, required: true, min: 0, precision: 12, scale: 2 }
      warrantyMonths: { type: int, required: true, min: 0, max: 120 }
      premium:        { type: bool, computed: IsPremium, stored: true }
    rules: [PremiumNeedsWarranty]

contracts:
  IsPremium:            { kind: calculation, input: Product, output: bool }
  PremiumNeedsWarranty: { kind: rule, input: Product }
```

With the generator, each contract has a generated base class to derive from:

```csharp
using Karu.Extensions.Sdk;
using Karu.Generated.Catalogue;

namespace Catalogue.Extensions;

public sealed class IsPremium : IsPremiumCalculation
{
    public override bool? Calculate(Product input) => input.Price >= 1000m;
}

public sealed class PremiumNeedsWarranty : PremiumNeedsWarrantyRule
{
    public override RuleResult Check(Product input) =>
        input.Price >= 1000m && input.WarrantyMonths < 12
            ? RuleResult.Fail(Product.Fields.WarrantyMonths, "Premium products need at least 12 warranty months.")
            : RuleResult.Ok;
}
```

The contract kinds:

| YAML `kind` | Declares | Used by | Generated base | Untyped base | Method |
| --- | --- | --- | --- | --- | --- |
| `calculation` | `input: <Entity>`, `output: <type>` | a field's `computed:` | `<Name>Calculation` | `Calculation<T>` | `Calculate` |
| `rule` | `input: <Entity>` | an entity's or command's `rules:` | `<Name>Rule` | `Rule` | `Check` |
| `commandHandler` | `input: <Entity>`, optional `uses: [<Port>]` | a command's `handler:` | `<Name>CommandHandler` | `CommandHandler` | `Handle` |
| `eventHandler` | `event: <Event>` | `subscribers:` | `<Name>EventSubscriber` | `EventSubscriber` | `Handle` |
| `approverResolver` | `input: <Entity>` | an approval step's `approvers: { resolver: ... }` | `<Name>ApproverResolver` | `ApproverResolver` | `Resolve` |
| `rowFilter` | `entity: <Entity>` | an entity's `rowFilter:` | `<Name>RowFilter` | `RowFilter` | `Filter` |

The pages on [entities and fields](entities-and-fields.md), [commands and states](commands-and-states.md), [events and notifications](events-and-notifications.md) and [approvals](approvals.md) show where each kind fits in the model.

A class implements one contract. It is public, not abstract, and has a public parameterless constructor. A generated base already carries the contract's name. An untyped class names its contract with `[KaruContract("<Feature>.<Name>")]`:

```csharp
[KaruContract("Catalogue.IsPremium")]
public sealed class IsPremium : Calculation<bool>
{
    public override bool Calculate(EntityRecord record) => record.Get<decimal>("price") >= 1000m;
}
```

### What extensions may do

- **Use the platform save pipeline.** A handler returns changes to its own record (`HandlerResult.Ok.Set(...)`) and may coordinate declared transaction data operations (below). A subscriber returns writes (`SubscriberResult.Ok.Create(...)` or `.Run(...)`). Karu applies these in the same transaction, with the usual validation and rules.
- **No outside calls,** except from a command handler through a declared port (see [Connectors and jobs](connectors-and-jobs.md)). Mail, HTTP and files cannot be rolled back.
- **Stay cheap.** A row filter runs on every read of its entity.
- An exception in extension code rolls the request back and answers 500 `extensionFailed`. The details go to the log only.

## Other extension points

Four kinds of class are not declared under `contracts:` in a feature. An infrastructure file names them by their simple class name:

| Class derives from | Named in | What it does |
| --- | --- | --- |
| `PortAdapter` | `infra/connectors.yaml`, `adapter:` | Talks to an outside service for a port. See [Connectors and jobs](connectors-and-jobs.md). |
| `ScheduledJob` | `infra/jobs.yaml`, under `contracts:` | Runs on a schedule. See [Connectors and jobs](connectors-and-jobs.md). |
| `NotificationChannel` | `infra/notifications.yaml`, `adapter:` | Delivers stored notifications after the commit, for example by mail. See [Events and notifications](events-and-notifications.md). |
| `IdentityAdapter` | `infra/identity.yaml`, `provider.claimMapping` | Maps the claims of an OpenID Connect sign-in to roles. See [Identity adapters](../../../src/Karu.Extensions.Sdk/README.md#identity-adapters). |

Each class must be the only class with that name in the model's extension projects.

## The typed generator

The generator reads your `*.app.yaml` files while C# compiles and adds typed classes to the compilation, in the namespace `Karu.Generated.<Feature>` (`catalogue.app.yaml` gives `Karu.Generated.Catalogue`):

- an entity view per entity, such as `Product`, with one property per field (`warrantyMonths` becomes `WarrantyMonths`) and `Product.Fields.WarrantyMonths` name constants;
- `<Command>Input` for each command's input, `<Event>Event` for each event, and `<ValueObject>Value` for each value object;
- the contract base classes in the table above.

Required fields are non-nullable, and optional fields are nullable. Calculation results and event fields are always nullable.

When a business analyst renames or removes a field in YAML, the build fails at every line that uses the old name, instead of failing at run time. A YAML problem the generator cannot read is a build error `KARUG001` to `KARUG003` in the `.app.yaml` file. `karu validate` still checks the whole model.

Generated code exists only inside the compilation; never commit it. To look at it, build with `-p:EmitCompilerGeneratedFiles=true -p:CompilerGeneratedFilesOutputPath=obj/generated`.

## Build before you validate or run

Karu never builds extensions. Build them yourself after every change to the C# code or to `*.app.yaml`:

```bash
dotnet build extensions/Catalogue.Extensions
```

`dotnet test extensions/Catalogue.Extensions.Tests` builds the extension project too. Then run `karu validate .`, `karu test .` or the runtime.

Karu looks for `extensions/<Project>/bin/Debug/net10.0/<Project>.dll` and `bin/Release/net10.0/<Project>.dll` and loads the newer of the two. It reads the DLL into memory, so you can rebuild while the runtime is running. Restart the runtime to pick up the new build.

| Code | Severity | Meaning | Fix |
| --- | --- | --- | --- |
| KARU911 | warning | A folder under `extensions/` has no `<Folder>.csproj`, or a file sits directly in `extensions/`. It is ignored. | Rename the folder or project to match. |
| KARU912 | error | The project is not built: no DLL in `bin/Debug` or `bin/Release`. | `dotnet build extensions/<Project>` |
| KARU913 | warning | The DLL is older than a `.cs` or `.csproj` file of the project. The old DLL is still loaded. | `dotnet build extensions/<Project>` |
| KARU914 | error | The DLL could not be loaded: it is not a .NET assembly, or a dependency is missing. | Rebuild the project and check its references. |
| KARU915 | error | A declared contract has no class. | Add the class, or remove the declaration. |
| KARU916 | error | `[KaruContract]` names a contract the model does not declare. | Fix the name. |
| KARU917 | error | The class implements another kind than the model declares. | Derive from the right base class. |
| KARU918 | error | A calculation returns another type than its `output`. | Match the type. |
| KARU919 | error | Two classes implement the same contract. | Keep one. |
| KARU920 | error | The class is unusable: no `[KaruContract]`, not public, or no public parameterless constructor. | Fix the class. |

For example, after a change to `IsPremium.cs` without a rebuild:

```text
extensions/Catalogue.Extensions/Catalogue.Extensions.csproj:1:1: warning KARU913: bin/Debug/net10.0/Catalogue.Extensions.dll is older than IsPremium.cs; run dotnet build extensions/Catalogue.Extensions
```

Diagnostics about a class point at the C# file and the line of its method. Any error stops `karu validate` (exit 1) and the runtime (exit 2). Adapter, job, channel and identity classes have their own codes, described on the pages linked above.

## Keep the package version equal to the runtime version

The runtime brings its own copy of `Karu.Extensions.Sdk`, and your DLL runs against it. Build extensions against the packages of the same release as the `karu` and `karu-runtime` you run. When you upgrade Karu, download the new packages, change `KaruVersion`, rebuild and run your tests.

## Unit tests

`ExtensionTestHost` loads the model and your extension assembly, and calls contracts the way the runtime does, through the same JSON format. It needs no database and no runtime. Load it once per test class. The helper below finds the model by walking up from the test output to `app.yaml`:

```csharp
using Karu.Extensions.Sdk;
using Karu.Extensions.Testing;

namespace Catalogue.Extensions.Tests;

public class CatalogueExtensionTests
{
    static readonly ExtensionTestHost Host = ExtensionTestHost.Load(FindModelFolder(), typeof(IsPremium).Assembly);

    static string FindModelFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "app.yaml"))) return dir.FullName;
        throw new InvalidOperationException($"No app.yaml above {AppContext.BaseDirectory}");
    }

    [Fact]
    public void Price_of_1000_is_premium() =>
        Assert.True(Host.Calculate<bool>("Catalogue.IsPremium",
            Host.Record("Catalogue.Product", new() { ["price"] = 1000.00m, ["warrantyMonths"] = 0 })));

    [Fact]
    public void Premium_product_needs_12_warranty_months()
    {
        var outcome = Host.Check("Catalogue.PremiumNeedsWarranty",
            Host.Record("Catalogue.Product", new() { ["price"] = 1500.00m, ["warrantyMonths"] = 6 }));
        Assert.False(outcome.Valid);
        Assert.Equal("warrantyMonths", Assert.Single(outcome.Errors).Field);
    }
}
```

Run them with `dotnet test extensions/Catalogue.Extensions.Tests`.

| Helper | Runs |
| --- | --- |
| `Record(entity, values)`, `Input(command, values)`, `Event(event, sourceId, values)` | Build the inputs. A misspelt field fails with a did-you-mean. |
| `Calculate<T>(contract, record)` | a calculation |
| `Check(contract, record)` | a rule; returns `Valid` and `Errors` |
| `Handle(command, record, input)` | the command's handler; returns `Valid`, `Changes` and `Errors` |
| `Dispatch(contract, event)` | an event subscriber; returns `Valid`, `Writes` and `Refusal` |
| `Resolve(contract, record)` | an approver resolver |
| `Filter(contract, user, roles...)` | a row filter; returns `Condition` and `IsUnrestricted` |
| `Fake(port)`, `Adapter(port, adapter, ...)` | a fake port for a handler, or a real adapter through the platform's checks |
| `JobContext(contract)`, `RunJob(job, context)` | a scheduled job against canned query rows |

Names are qualified: `Catalogue.IsPremium`, `Catalogue.RepriceProduct`. A failure inside the extension throws `ExtensionTestException` with the same text the runtime logs. The helpers check what the extension returns, not what the database does with it; use [scenario tests](scenario-tests.md) for the whole flow.

## Reference

The [extension SDK reference](../../../src/Karu.Extensions.Sdk/README.md) covers the record API and field types, value objects, handler and subscriber results and their limits, ports, jobs, notification channels, identity adapters and every test helper. The sample `samples/backoffice/extensions/` in the Karu repository implements every contract kind with tests.

## Transaction data capabilities

A command handler can coordinate related records without opening a database connection. Declare its service operations explicitly:

```yaml
contracts:
  PlaceOrder:
    kind: commandHandler
    input: Cart
    data:
      queries: [CartLines, Catalogue.StockByProduct]
      creates: [Order, Reservation]
      commands: [Catalogue.ReserveStock]
```

Override the three-argument `Handle(record, input, context)` method. The typed generator supplies context overloads when a contract declares `data` or `uses`.

**Typed calls.** For every target named in a `data:` list, the [typed generator](../../../src/Karu.Extensions.Generator/README.md#handler-data) emits an extension method on `context.Data`, in the target feature's class `<Feature>Data` (ADR-0038). Reserving stock in the ecommerce sample reads:

```csharp
using Karu.Generated.Catalogue;
using Karu.Generated.Sales;

foreach (var stock in context.Data.StockByProduct(productId))           // IReadOnlyList<Stock>, every page
{
    if (stock.OnHand - stock.Reserved < quantity) throw new HandlerDataException("Insufficient stock.");
    context.Data.ReserveStock(stock.Id!.Value, new() { Quantity = quantity });
    context.Data.CreateReservation(new() { Order = orderId, Stock = stock.Id.Value, Quantity = quantity });
}
```

- A query takes its `params` as typed arguments: required ones first, then optional ones, which default to null and are then left out. A `ref:` parameter takes a record id (`long`). The call returns every row as the `from` entity's view. Name the arguments when a query has two parameters of the same type, `data.Between(from: a, to: b)`, so reordering them in YAML breaks the build instead of swapping the values.
- A custom command takes the record id and a `<Command>Args`. A root entity is `Create<Entity>(<Entity>Values)` and returns the new id; a collection of the root takes a list of `<Child>Values`, and a value field its `<ValueObject>Value`.
- A field that is required in the model and has no default is a C# `required` member: leaving it out fails the build. The ownership field and snapshots may be left out; the platform fills them. Computed fields are not there.
- A misspelt name, a wrong type or a renamed field fails the build. When the last `data:` entry that names a target is removed, its method goes too.
- When two imported features have a target of the same name, the call is ambiguous: write `CatalogueData.StockByProduct(context.Data, id)`.

The lists are still the permission boundary, checked when the call runs. A shared helper that takes `HandlerContext` or `IHandlerData` may call any generated method. Under a contract that does not declare the target, the call is refused with the same message as the string call, and the command rolls back. A target in another feature needs that feature's `.app.yaml` among the extension project's `AdditionalFiles`, or the build fails with KARUG002 at the `data:` entry. A generated name that collides, such as a custom command `CreateLog` next to a created `Log`, is KARUG003. A collection command gets no typed method because it takes a collection item: call `Run` for it.

**String calls.** The typed methods call these, which stay available. `context.Data.Query(name, parameters, page, size)` returns `HandlerQueryResult`: typed source `EntityRecord` rows and a total. The named query must be YAML, select `id`, and target a root entity. Its selection chooses matching IDs; the handler receives each complete source record, including calculated fields. Pages contain at most 100 records. `context.Data.Create(entity, values)` returns the new ID; `context.Data.Run(command, id, input)` runs a custom command. Local and qualified names work. `context.Data.QueryAll(name, parameters)` reads every page of a query.

These are **service capabilities**: listed operations bypass caller roles and row filters, while still excluding deleted records and applying validation, rules, transitions, audit and events. The public root operation retains its permission, row-filter and ownership checks. The platform checks that references a user submits to an entity with `ownership` point at the user's own records (see [Owned records](commands-and-states.md#owned-records)). Validate any other rule about customer-supplied references in the handler. A handler of an [idempotent command](commands-and-states.md#idempotent-commands) needs no replay check: a retried request never reaches it. Keep sensitive operations `[System]` so clients cannot invoke them directly. Data access is available only to command handlers, not calculations or rules; `reads` remains a declaration only.

All operations reuse the root connection and transaction under the dialect's write gate. A failed nested operation prevents commit even when extension code catches its `HandlerDataException`. Nested operations stop at five levels, share the root clock source and are linked to the root audit entry. Existing subscriber restrictions on outside calls still apply. The host passes services explicitly per invocation; invoker decorators must forward `InvokeHandlerAsync` as well as `InvokeAsync`.

`context.User` is the initiating identity subject (falling back to the caller name for standalone callers); `context.UtcNow` is the platform clock. Row filters retain `context.User` as the display name and additionally expose `context.Subject` for stable ownership. Use the subject to distinguish OIDC users whose display names coincide.

For tests, `host.Data("Sales.PlaceOrder")` makes a `FakeHandlerData` limited to the contract's grants. Configure `OnQuery`, `OnCreate` and `OnRun`, then pass `new HandlerServices(data, userSubject, utcNow)` to `host.Handle`. The fake records query calls, creates and command calls; it performs no persistence. Typed calls reach it as string calls, so `data.Creates` holds enums by name and references as ids. Use scenarios and HTTP tests to verify rollback, authorization and concurrency.

## Child collections in handlers

A command handler on an aggregate root (`aggregate: true` with `children`) can read and replace the root's collections.

**Reading.** The handler's record carries every collection: `record.Children("lines")` returns child `EntityRecord`s, without the owner field.
- A create handler sees the submitted items, with null ids.
- An update handler sees the submitted items of the collections in the body, and the stored children of the others.
- A custom command or delete handler sees the stored children.
- A [collection command](commands-and-states.md#collection-commands) handler sees the collection with the action applied: a new item has a null id and only the fields the command takes, a merged or changed item has its new values, and a removed item is gone. The other collections are the stored ones.

Rows returned by `context.Data.Query` carry their children too. Records built for calculations, rules and other contracts carry none. There, `Children` throws instead of returning an empty list, so an unloaded collection is never mistaken for an empty one. `HasChildren` tells whether a record carries a collection.

**Replacing.** Return the new collection with `SetChildren`:

```csharp
var lines = record.Children("lines");
return HandlerResult.Ok.SetChildren("lines", lines
    .GroupBy(l => l.Ref("product")!.Id)
    .Select(g => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
    {
        ["id"] = g.First().Id,                         // keep the first line's id: it is updated in place
        ["product"] = g.Key,
        ["quantity"] = g.Sum(l => l.Get<int>("quantity")),
    }));
```

The semantics are those of saving a root with a collection array:
- An item with an `id` updates that live child.
- An item without an `id` adds a child.
- A child left out is deleted.
- An empty list deletes them all.

A collection with a `key` refuses two items with the same key, so the merge above only matters for a collection without one.

The items are validated like submitted items, then the child calculations and rules run and the children are written in the command's transaction. An id of another root's child, or a value that breaks a field rule, is an extension failure. A child rule error is a 422 at `lines[0].quantity`, and the whole command rolls back. The collection's `readonlyWhen` guards clients only: handlers may change it, as commands may change fields whose `readonlyWhen` holds. A delete handler cannot change collections.

**After a collection command.** When the handler of a collection command does not call `SetChildren`, the collection with the action applied is written. When it does, its items win. A command whose `fields:` leaves a required child field out relies on its handler to fill it: the new item has an id of null, so the handler sets the field and returns the collection:

```csharp
var lines = record.Children("lines").Select(l => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
{
    ["id"] = l.Id,
    ["product"] = l.Ref("product")!.Id,
    ["quantity"] = l.Get<int>("quantity"),
    // A new line (id null) takes the catalogue price; a stored line keeps its snapshot.
    ["unitPrice"] = l.Id is null ? PriceOf(l.Ref("product")!.Id) : l.Get<decimal>("unitPrice"),
});
return HandlerResult.Ok.SetChildren("lines", lines);
```

A handler that leaves such a field unset, without `SetChildren`, is an extension failure, and nothing is written.

**Creating.** `context.Data.Create("Order", values)` accepts collection arrays in `values`, such as `["lines"] = new[] { lineValues, ... }`, and inserts the root and its children in one call. `data.creates` lists only roots; a child is always created through its root.

**Tests.** `host.Record("Sales.Order", values)` takes a collection as a sequence of child value dictionaries. `HandlerOutcome.Children("lines")` returns the items a handler set with `SetChildren` (null when it did not replace the collection), with typed values and `id` as a `long`. The typed generator does not project collections: read them through the wrapper's `Record.Children`.
