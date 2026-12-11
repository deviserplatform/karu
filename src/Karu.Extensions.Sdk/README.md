# Karu.Extensions.Sdk

The API that extension authors write calculations, rules, command handlers, event subscribers, approver resolvers and row filters against. It references no NuGet package and no other
project (a test checks the project file), so an extension project depends only on this SDK and the .NET shared
framework. Inside this repository it is a project reference; application repositories use the `Karu.Extensions.Sdk`
NuGet package attached to each GitHub Release (see [docs/guide/build/extensions.md](../../docs/guide/build/extensions.md)).

Namespace: `Karu.Extensions.Sdk`. The in-process host (`InProcessInvoker`, `BoundContract`) lives in the separate
`Karu.Extensions` project, which extension code never needs.

## Authoring API

The SDK remains the dependency-free runtime API. Extension projects may opt into the
separate `Karu.Extensions.Generator` analyzer to compile against read-only views and
generated contract bases; existing untyped implementations below remain supported.
The generator reads only `app.yaml` and `*.app.yaml` files supplied as compiler `AdditionalFiles`.

### Opt-in typed authoring

The sample project demonstrates the complete setup (the model root defaults to the
backoffice directory, two levels above the extension project):

```xml
<PropertyGroup>
  <KaruModelRoot Condition="'$(KaruModelRoot)' == ''">$(MSBuildThisFileDirectory)../..</KaruModelRoot>
</PropertyGroup>
<ItemGroup>
  <ProjectReference Include=".../Karu.Extensions.Sdk.csproj" />
  <ProjectReference Include=".../Karu.Extensions.Generator.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  <AdditionalFiles Include="$(KaruModelRoot)/app.yaml;$(KaruModelRoot)/features/**/*.app.yaml" />
</ItemGroup>
```

The generated API exposes entity field constants and nullable ids. Required entity
properties are non-nullable; optional properties remain nullable even with defaults.
Calculation outputs are nullable (including `bool?`), and every event payload field
is nullable because an `EventRecord` may omit values. These views wrap the original
records: computed-field read restrictions and runtime result/write validation remain
unchanged. Do not coalesce absent event fields unless changing the intended behavior.

```csharp
using Karu.Generated.Catalogue;
using Karu.Extensions.Sdk;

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

public sealed class ApplyPriceChange : ApplyPriceChangeCommandHandler
{
    public override HandlerResult Handle(Product record, RepriceProductInput input) =>
        HandlerResult.Ok.Set(Product.Fields.Price,
            Math.Round(record.Price * (100 + input.Percent) / 100, 2, MidpointRounding.AwayFromZero));
}

public sealed class RecordPriceChange : RecordPriceChangeEventSubscriber
{
    public override SubscriberResult Handle(ProductRepricedEvent e) =>
        SubscriberResult.Ok.Create(PriceChange.EntityName, new Dictionary<string, object?>
        {
            [PriceChange.Fields.Product] = e.SourceId,
            // Preserve this subscriber's previous failure on missing amounts.
            [PriceChange.Fields.Price] = e.Price ?? e.Record.Get<decimal>(ProductRepricedEvent.Fields.Price),
            [PriceChange.Fields.Percent] = e.Percent ?? e.Record.Get<decimal>(ProductRepricedEvent.Fields.Percent),
        });
}
```

Contract name and kind are inherited from the generated base; do not add
`[KaruContract]` to the implementation. The project-reference option shown above
uses an analyzer-only generator reference. When consuming its local NuGet package,
replace that generator `ProjectReference` with the package reference below (retain
`AdditionalFiles` and the SDK reference):

```xml
<PackageReference Include="Karu.Extensions.Generator" Version="<version>" PrivateAssets="all" />
```

The runtime SDK remains the only API/reference needed for untyped extensions.

Source is generated into the compilation, not maintained or committed. To inspect
it, pass `-p:EmitCompilerGeneratedFiles=true` and set
`-p:CompilerGeneratedFilesOutputPath=obj/generated` so output stays ignored.
The isolated field-rename proof is runnable with:

```sh
dotnet test tests/Karu.Extensions.Generator.Tests -p:UseSharedCompilation=false --filter FullyQualifiedName~SampleRenameTests
```

It builds the sample from a scratch copy, renames `warrantyMonths`, checks for the
missing `WarrantyMonths` compiler member, restores the input and builds again.
Tracked model YAML is never changed.

A contract is declared in YAML (`contracts:` in a feature's `*.app.yaml`) and implemented by one public, non-abstract
C# class with a public parameterless constructor and the `[KaruContract("<Feature>.<Name>")]` attribute.

```csharp
using Karu.Extensions.Sdk;

[KaruContract("Catalogue.IsPremium")]
public sealed class IsPremium : Calculation<bool>
{
    public override bool Calculate(EntityRecord record) => record.Get<decimal>("price") >= 1000m;
}

[KaruContract("Catalogue.PremiumNeedsWarranty")]
public sealed class PremiumNeedsWarranty : Rule
{
    public override RuleResult Check(EntityRecord record) =>
        record.Get<decimal>("price") >= 1000m && record.Get<int>("warrantyMonths") < 12
            ? RuleResult.Fail("warrantyMonths", "Premium products need at least 12 warranty months.")
            : RuleResult.Ok;
}
```

- `Calculation<TOut>`: override `TOut Calculate(EntityRecord record)`. `TOut` matches the contract's `output` (table
  below), or its nullable form; returning null is allowed.
- `Rule`: override `RuleResult Check(EntityRecord record)`. Return `RuleResult.Ok`, `RuleResult.Fail(field, message)`
  (field null for an error on the whole record) or `RuleResult.Fail(params RuleError[])` for several errors. Every
  error field must be a field of the input entity, otherwise the call is an extension failure.
- `CommandHandler`: override `HandlerResult Handle(EntityRecord record, EntityRecord input)` (see Command handlers).
- `EventSubscriber`: override `SubscriberResult Handle(EventRecord e)` (see Event subscribers). It is not named
  `EventHandler`, which clashes with `System.EventHandler` under implicit usings.
- `ApproverResolver`: override `IReadOnlyList<string> Resolve(EntityRecord record)` (see Approver resolvers).
- `RowFilter`: override `Condition? Filter(RowFilterContext context)` (see Row filters).
- `ICalculation`, `IRule`, `ICommandHandler`, `IEventSubscriber`, `IApproverResolver` and `IRowFilter` are the untyped interfaces behind the base classes;
  derive from the base classes.

The contract's `kind` in YAML decides which base class implements it:

| YAML `kind` | Declares | Base class | Method |
| --- | --- | --- | --- |
| `calculation` | `input: <Entity>`, `output: <type>` | `Calculation<TOut>` | `Calculate` |
| `rule` | `input: <Entity>` | `Rule` | `Check` |
| `commandHandler` | `input: <Entity>`, no `output` | `CommandHandler` | `Handle` |
| `eventHandler` | `event: <Event>`, no `input` or `output` | `EventSubscriber` | `Handle` |
| `approverResolver` | `input: <Entity>`, no `output` or `event` | `ApproverResolver` | `Resolve` |
| `rowFilter` | `entity: <Entity>`, no `input`, `output` or `event` | `RowFilter` | `Filter` |

Every kind may declare `reads: [<Entity>, ...]`, which is a declaration only. Command handlers may additionally declare transaction data capabilities (see below).

### The record

`EntityRecord` is read-only and untyped (ADR-0004):

| Member | Meaning |
| --- | --- |
| `Entity` | the qualified entity name, e.g. `Catalogue.Product` |
| `Key` | the record key (`RecordKey?`), null before the first save; an integer, uuid or string key |
| `Id` | the record id (`long?`) of an integer-keyed entity, null before the first save; for a uuid or string key it throws `InvalidOperationException` ("The key of Logistics.Territory is string, not an integer; use Key.") |
| `Get<T>(field)` | a typed read; T as in the table below, or its nullable form |
| `IsNull(field)` | true when the value is null |
| `Ref(field)` | a reference as `RecordRef(RecordKey Key, string Display)` (with `long Id` for an integer target), or null |
| `GetValueObject(field)` | a value field as a read-only `ValueRecord`, or null when it has no value |

Field types map to CLR types as follows (D5):

| Model type | `Get<T>` type | Wire format |
| --- | --- | --- |
| id | `long` (`RecordKey` for a uuid or string key) | JSON integer (JSON string for a uuid or string key) |
| string | `string` | JSON string |
| int | `int` | JSON integer |
| decimal | `decimal` | JSON number, exact (never through double) |
| bool | `bool` | JSON boolean |
| date | `DateOnly` | `"yyyy-MM-dd"` |
| datetime | `DateTime` (UTC) | `"yyyy-MM-dd'T'HH:mm:ss.fff'Z'"` |
| enum | `string` (the value name) | JSON string |
| ref | `RecordRef` via `Ref(field)` | `{ "id": 3, "display": "Lumina" }` (`"id"` a string for a uuid or string target) |
| value | `ValueRecord` via `GetValueObject(field)` | nested object of its parts, see below |

Null is JSON null. A null read as a type that cannot be null fails; read it as the nullable type instead.

### Record keys

A record's key is an integer (the default), a uuid or a string, and `RecordKey` holds any of them (`RecordKey.Of(7)`,
`RecordKey.Of(guid)`, `RecordKey.Of("EU/WEST")`). It converts implicitly from and to `long`; the conversion to `long`
throws for a key that is not an integer. The members that carry keys:

| Member | Integer keys | Other keys |
| --- | --- | --- |
| `EntityRecord.Key`, `Id` | both work | `Key` works, `Id` throws `InvalidOperationException` naming `Key` |
| `EventRecord.SourceKey`, `SourceId` | both work | `SourceKey` works, `SourceId` throws |
| `RecordRef(RecordKey Key, string Display)`, `.Id` | `new RecordRef(3, "Lumina")` and `.Id` work | `.Key` works, `.Id` throws |
| `JobRow.Key`, `.Id`; `JobContext.Run(string, RecordKey, ...)` | the `long` forms work | `Key` and the `RecordKey` overload |
| `IHandlerData.Create(...)` returns `RecordKey` | `long id = data.Create(...)` still compiles | read it as `RecordKey` |
| `IHandlerData.Run(string, RecordKey, ...)` | `Run(string, long, ...)` forwards to it | pass the `RecordKey` |
| `SubscriberResult.Run(string, RecordKey, ...)`, `RunWrite.Key`, `WriteRequest.Run.Key` | `long` forms work | pass the key |

On the wire an id, a reference id, an event source id and a job row id follow one rule: a JSON number for an integer key,
a JSON string for a uuid (lowercase) or string key, so messages of integer-keyed records are byte-for-byte what they
were. Read without the schema of the target (an event's source, a write's id), a string that is a canonical uuid reads
as a uuid key and any other string as a string key; the key's `Text` is the same either way. The schema an extension
gets (`EntitySchema.ToJson()`) marks a non-integer key with `"key": "uuid"` or `"key": "string"` on the id field and on
a reference field, and nothing for an integer key (`FieldSchema.Key`).

An `int` argument to the id overloads (`Run(command, 7)`) binds to its own `int` overload, so `RecordKey`'s conversions
never make a call ambiguous.

**Rebuild your extensions.** `IHandlerData.Create` now returns `RecordKey`, which changes its binary signature: an extension
assembly built against an older SDK must be rebuilt (source stays the same). The same holds for code that reads
`RecordRef.Id`, `EventRecord.SourceId` and `JobRow.Id`, which are still there.

Errors are specific:
- a misspelt field: `UnknownFieldException`, e.g.
  `Entity 'Catalogue.Product' has no field 'prise'. Did you mean 'price'? Known fields: id, sku, name, price, ...`;
- a null read as a value type: `FieldTypeException`, `Catalogue.Product.price is null; read it as Decimal? instead.`;
- a wrong type: `FieldTypeException`, `Catalogue.Product.price is decimal; read it as Decimal, not as Int32.`;
- a computed field read inside a calculation: `ComputedFieldException`,
  `Catalogue.Product.premium is calculated; calculations cannot read it.` A calculation's input holds every field
  that is not computed; a rule's input holds every field, computed ones included.

An exception thrown by extension code is caught by the invoker and becomes an extension failure: the save is rolled
back and the client gets a 500 `extensionFailed` (the details go to the log only).

### Value fields

A value field (`billing: { value: Address }`) reaches extensions as a nested object of its parts in the JSON wire
record, or as `null` (an optional value field with no value; it is never an empty object):

```json
{ "id": 7, "name": "Ada", "billing": { "line1": "Main 1", "city": "Berlin", "country": "DE" }, "shipping": null }
```

Part values use the formats of the table above. A rule, calculation or handler reads them through the untyped record:

```csharp
var billing = record.GetValueObject("billing");          // ValueRecord?, null when the field has no value
string? country = billing?.Get<string>("country");       // typed reads and IsNull(part) as on EntityRecord
```

`ValueRecord` has `Get<T>(part)`, `IsNull(part)`, `ValueObject` (the qualified value object, e.g. `Customers.Address`),
`Parts`, `ToDictionary()` and `ToJson()`. Reading a part the value object does not have fails like a misspelt field,
naming the value object: `Value object 'Customers.Address' has no field 'town'. Did you mean 'city'? Known fields:
line1, city, country.` A wrong type or a null read as a value type gives the same `FieldTypeException` messages as for
a field (`Customers.Address.floor is null; read it as Int32? instead.`). `Get<string>("billing")` on a value field
fails and names `GetValueObject`.

- **Errors:** a rule or handler error may name the field (`billing`) or one of its parts (`billing.country`); a part
  the value object lacks is an extension failure.
- **Handler changes and subscriber writes** give a value field as a whole nested object: a `ValueRecord`, a
  `Dictionary<string, object?>` of part values, or `null`. A part left out is null. The engine validates the whole object
  with the field rules (errors at `billing.city`, an unknown part is `unknownField`) and writes every part column; a
  change that fails is an extension failure naming the part, e.g. `the handler set 'billing' to {...}: billing.city:
  City is required.`, and a subscriber write that fails validation refuses the event like any refused write.
- **Child entities:** a rule or calculation of a child entity (`CustomerAddress` in `Customer.addresses`) receives the
  child record without its owner field. The root's contracts receive the root's fields only, without its collections.
- **Typed API:** with the generator, every value object becomes `public sealed record <ValueObject>Value(...)` in the
  feature's namespace (`Karu.Generated.Customers.AddressValue`), one property per part, `Fields` constants for the part
  names, `From(ValueRecord)` and `ToParts()` (a dictionary for `HandlerResult.Set` and `SubscriberResult.Create`). A
  value property of an entity view is nullable unless the field is `required`. A part is non-nullable only when it is
  `required` in the value object **and** the value object is used by required value fields only; as soon as one
  optional value field uses it, all its parts are nullable, because an optional value field may hold a partial value.

```csharp
public sealed class NoShippingToXx : NoShippingToXxRule
{
    public override RuleResult Check(Customer input) =>
        input.Billing.Country == "XX"
            ? RuleResult.Fail(Customer.Fields.Billing + "." + AddressValue.Fields.Country, "We do not ship to XX.")
            : RuleResult.Ok;
}

public sealed class MoveBilling : MoveBillingCommandHandler
{
    public override HandlerResult Handle(Customer record, MoveCustomerInput input) =>
        HandlerResult.Ok.Set(Customer.Fields.Billing, (record.Billing with { City = input.City }).ToParts());
}
```

`ExtensionTestHost` takes a nested dictionary for a value field (`new() { ["billing"] = new Dictionary<string, object?>
{ ["city"] = "Berlin", ... } }`) and returns handler changes and subscriber writes with a `ValueRecord`.


## Approver resolvers

Declare a resolver on an entity of its own feature, then reference it from an approval step:

```yaml
contracts:
  AccountManagerOf: { kind: approverResolver, input: Product }
# Within an approval's steps:
# - name: Review
#   approvers: { resolver: AccountManagerOf }
#   rule: any
```

```csharp
[KaruContract("Catalogue.AccountManagerOf")]
public sealed class AccountManagerOf : ApproverResolver
{
    public override IReadOnlyList<string> Resolve(EntityRecord record) =>
        record.Get<decimal>("price") >= 5000m
            ? ["dev:manager.dev", "dev:finance.dev"]
            : ["dev:manager.dev"];
}
```

The interface and abstract base both expose exactly
`IReadOnlyList<string> Resolve(EntityRecord record)`. The resolver reads the live record inside the
transaction, including calculated readable fields. It is pure selection: return stable identity subjects,
not database user IDs, display names, roles, changes or writes. Do not make external calls inside the
transaction. Bindings may be inherited from an attributed abstract base; abstract bases are ignored by
implementation discovery. Typed resolver generation and the `ExtensionTestHost.Resolve` helper are
introduced separately; the untyped API and existing JSON channel are the runtime boundary.

Invoke through `IExtensionInvoker.InvokeAsync(contract, record.ToJson(), ct)`, never reflection from the
engine. The input uses the ordinary entity-record wire format, not a new envelope. Successful results
contain **only** these three keys, in this canonical order:

```json
{"contract":"Catalogue.AccountManagerOf","kind":"approverResolver","approvers":["dev:manager.dev","dev:finance.dev"]}
```

- Construct with `InvocationResult.ForApprovers(string contract, IReadOnlyList<string> approvers)`;
  consume `Contract`, `Kind`, `Approvers` (`IReadOnlyList<string>`) and `Failure` (`string?`).
  `Approvers` is a defensive read-only copy; order, case, exact non-blank text and duplicates are preserved.
  `Value` and `Valid` are null and `Errors`, `Changes`, `Writes` are empty on success.
- `ToJson()`, `WriteTo(Utf8JsonWriter)`, `FromJson(string)` and `FromJson(JsonElement)` use the same strict
  variant. `FromJson` throws `WireFormatException` on missing/non-array approvers, null/non-string/blank
  items, duplicate/unknown properties, a wrong kind, or any conflicting `value`, `valid`, `errors`,
  `changes`, `writes` or `failure` property. `ForApprovers` rejects a null list with
  `ArgumentNullException` and null/empty/whitespace-only items with `ArgumentException`.
- In-process exceptions, invalid input and invalid resolver output become an ordinary invocation failure;
  they do not escape the invoker. For example:

  ```json
  {"contract":"Catalogue.AccountManagerOf","kind":"approverResolver","failure":"Contract 'Catalogue.AccountManagerOf' failed: boom"}
  ```

  A failure has no `approvers`; `Approvers` is empty on the result object. Log the internal failure text,
  but do not expose extension exception details to API callers (500 `extensionFailed`). Cancellation
  requested before invocation remains task cancellation, as for other contracts.
- An empty array is valid at this boundary. Activation must reject an empty/insufficient eligible set as
  `approvalUnavailable`. The engine deduplicates subjects with ordinal comparison before thresholds,
  checks currently configured identities and already-persisted sign-ins, and treats unknown, removed or
  unprovisioned subjects as `extensionFailed`. Neither this SDK nor the invoker provisions users or knows
  infrastructure identity/database types.
- Matching uses existing KARU915 (missing), KARU917 (wrong kind), KARU919 (duplicate) and KARU920
  (unusable) diagnostics. The kind is named `approverResolver`; implementation diagnostics use the
  `Resolve` portable-PDB sequence point, or the DLL at 1:1 without a PDB. A resolver referenced by an
  approval step counts as used for KARU908.

Runtime/wire coverage lives in `tests/Karu.Extensions.Tests/ApproverResolverTests.cs` and
`ApproverResolverWireTests.cs`. Loader and source-location coverage is in `ApproverResolverMatchingTests.cs`,
with isolated `fixtures/resolvers` (inherited binding) and `fixtures/resolvers-mismatch` (missing, wrong-kind,
duplicate and unusable implementations). No shared sample model is changed by this SDK addition.

## Row filters

A row filter narrows which live records of one entity a caller can see. Declare it in the entity's feature and name it on
the entity; the query engine then ANDs its condition into every compiled read of that entity (lists, lookups, totals, the
read by id) and hides matching records from writes, so no request can widen it.

```yaml
entities:
  Product:
    rowFilter: ProductsForRole       # names a rowFilter contract for Product
contracts:
  ProductsForRole: { kind: rowFilter, entity: Product }
```

```csharp
using Karu.Extensions.Sdk;

[KaruContract("Catalogue.ProductsForRole")]
public sealed class ProductsForRole : RowFilter
{
    // Managers see every product; everyone else sees no Draft products.
    public override Condition? Filter(RowFilterContext context) =>
        context.HasRole("Manager") ? null : Condition.Ne("status", "Draft");
}
```

With `Karu.Extensions.Generator` the class derives from the generated `ProductsForRoleRowFilter` instead (no attribute
needed) and takes field names from the entity view: `Condition.Ne(Product.Fields.Status, "Draft")`.

- `RowFilterContext(string Entity, string? User, IReadOnlySet<string> Roles)` holds the filtered entity's qualified name,
  the caller's user name (null when there is none) and roles; `HasRole(role)` compares ordinally. A platform caller
  with no identity has no user and no roles.
- Return `null` for no restriction, otherwise a `Condition` built with `Condition.Eq`, `Ne`, `Lt`, `Le`, `Gt`, `Ge`,
  `In`, `Contains`, `StartsWith`, `IsNull`, `All`, `Any` and `Not`. Values are string, int, long, decimal, bool,
  `DateOnly` or `DateTime` (UTC). The field is a field path of the entity (`status`, `brand.name`, `billing.city`). The
  platform checks the condition against the model; an unknown or computed-not-stored field, an operator that does not
  fit the field or a value of the wrong type fails the request (500 `extensionFailed`), as does an exception in the
  filter. A failing filter never returns unfiltered rows.
- `Condition.ToJson()` writes the explicit form of the condition grammar: `{"field":"status","op":"ne","value":"Draft"}`,
  `{"all":[…]}`, `{"any":[…]}`, `{"not":{…}}`; `isNull` has no value and `in` takes an array. Decimals are invariant
  strings (`"10.5"`), dates `yyyy-MM-dd`, datetimes ISO 8601 with `Z`.
- **Cost:** the filter runs on every request that reads the entity, with no caching between calls. Keep it cheap: no I/O
  and no slow computation; derive the condition from the context only.
- Wire: input `{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","entity":"Catalogue.Product","user":"sales.dev","roles":["Sales"]}`
  (`user` is `null` for none; roles sorted ordinally); result `{"contract":"…","kind":"rowFilter","condition":{…}}`, with
  `"condition":null` for no restriction, or the usual `failure` result. Matching uses KARU915, KARU917, KARU919 and
  KARU920; the kind is named `rowFilter`.
- Test it with `host.Filter("Catalogue.ProductsForRole", user, roles)` (see Testing extensions).

The example above is compiled in `tests/Karu.Extensions.Tests/RowFilterTests.cs`.

## Command handlers

A command handler runs C# logic when a command saves its record. A custom command, or the explicit
`kind: create | update | delete` form of a standard command, names one `commandHandler` contract whose `input` is the
command's entity:

```yaml
contracts:
  ApplyPriceChange: { kind: commandHandler, input: Product }

commands:
  RepriceProduct:
    on: Product
    availableWhen: { status: Active }
    input: { percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 } }
    handler: ApplyPriceChange
    emits: ProductRepriced
```

A custom command with a `handler` and no `transition` or `sets` is valid. Several commands may share one handler; each
call tells it which command runs.

The untyped equivalent of the sample's typed handler (shown above):

```csharp
[KaruContract("Catalogue.ApplyPriceChange")]
public sealed class ApplyPriceChange : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input)
    {
        var price = record.Get<decimal>("price");
        var percent = input.Get<decimal>("percent");
        return HandlerResult.Ok.Set("price", Math.Round(price * (100 + percent) / 100, 2, MidpointRounding.AwayFromZero));
    }
}
```

- `record` is the record as the command would store it: the stored record (or the create's values) with `sets` and the
  transition applied, every field readable, computed ones included (as for rules). Its `Id` is null on a create.
- `input` holds the command's validated input values. Its `Entity` is the command's qualified name, e.g.
  `Catalogue.RepriceProduct`, and it has no id. The input of an explicit standard command has no fields. Reading an
  input the command does not declare throws `UnknownFieldException` with a did-you-mean.
- `HandlerResult` is immutable:
  - `HandlerResult.Ok` accepts with no changes;
  - `result.Set(field, value)` returns a new result with one more change; setting a field again replaces its value and
    keeps its first position;
  - `HandlerResult.Fail(field, message)` (field null for the whole record) or `HandlerResult.Fail(params RuleError[])`
    refuses. A failed result has no changes, and `Set` on it throws `InvalidOperationException`;
  - `Valid`, `Changes` (in order) and `Errors` read it back.
- Change values are string, int, decimal, bool, `DateOnly`, `DateTime` (UTC), a reference as `long`, `RecordKey` or `RecordRef` (its
  key is used), an enum value as string, or null.

What the platform does with the result, inside the command's transaction:

1. The command's and the entity's rules run first, as guards. If they fail, the handler is not called.
2. A refusal answers 422 with one error per handler error, code `handler`, in the handler's order. Nothing is written.
3. Each change is checked. Changing a field the entity does not have, the id, a computed field or a state field
   (state fields change only through `transition`), a value that breaks the field's rules (`the handler set 'price'
   to -1: Price must be at least 0.`), a reference to a record that does not exist, a value of the wrong type, and any
   change from a delete handler are extension failures: 500 `extensionFailed`, rolled back.
4. The changes are applied to the record, stored calculations are recalculated, and, when there was at least one
   change, the entity's rules run again on the changed record (422 code `rule`). The command's rules are not run again.
5. The record is written, then the events in `emits` fire (see Event subscribers).

A delete handler may only accept or refuse; a refused delete answers 422.

## Event subscribers

A feature declares events with typed fields, a command lists the events it fires in `emits` (one name or a list, events
of its own feature), and any feature may subscribe an `eventHandler` contract to an event:

```yaml
events:
  ProductRepriced: { fields: { sku: string, price: decimal, percent: decimal } }

subscribers:
  - { on: ProductRepriced, handler: RecordPriceChange }

contracts:
  RecordPriceChange: { kind: eventHandler, event: ProductRepriced }
```

Event field types are string, int, decimal, bool, date and datetime. Events fire only when listed in `emits`; implicit
create, update and delete never emit. When an event fires, each field is filled by name from the command's input first,
then from the record as written (after the handler's changes and the stored calculations; for a delete, the record
before the delete). An enum field fills a string event field as its value name. A field that matches neither, or
whose type differs, is a load error (KARU924), so a fired event is always complete. Every event also carries its source
entity and record id.

The untyped equivalent of the sample's typed subscriber (shown above):

```csharp
[KaruContract("Catalogue.RecordPriceChange")]
public sealed class RecordPriceChange : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok.Create("PriceChange", new Dictionary<string, object?>
        {
            ["product"] = e.SourceId,
            ["price"] = e.Get<decimal>("price"),
            ["percent"] = e.Get<decimal>("percent"),
        });
}
```

- `EventRecord` is read-only: `Event` (the qualified event name), `SourceEntity` (e.g. `Catalogue.Product`), `SourceId`
  (`long`), `Get<T>(field)` and `IsNull(field)`, with the record API's did-you-mean and type errors.
- `SubscriberResult` is immutable:
  - `SubscriberResult.Ok` accepts with no writes;
  - `result.Create(entity, values)` appends a create of a record;
  - `result.Run(command, id, input)` appends a run of a custom command on record `id` (input optional);
  - `SubscriberResult.Fail(message)` refuses. A refused result has no writes;
  - `Valid`, `Writes` (`CreateWrite(Entity, Values)` and `RunWrite(Command, Id, Input)`, in order) and `Refusal` read
    it back.
- Names may be unqualified (the subscriber's own feature) or qualified. Values take the types of handler changes.

### The effects model

Extensions never write to the database. A handler returns changes to its own record, and a subscriber returns writes;
the platform applies them:

- Subscribers run synchronously in the emitting command's transaction, after its write, in model order (features in
  manifest order, then declaration order). Each subscriber's writes are applied before the next subscriber runs.
- Each write goes through the same pipeline as a client's request: validation, availability, rules, computed fields,
  the command's handler and its `emits`. Writes run as the system, with no role check, so an entity with no create
  permission (the sample's `PriceChange`) can still be written by its subscriber.
- Events fired by a write are dispatched depth-first: their subscribers run before the outer subscriber's next write.
- The response is sent after every subscriber has finished and the transaction commits.

### Limits

- **Own feature only.** A subscriber creates records of its own feature's entities and runs its own feature's custom
  commands. Writing another feature's element (`a subscriber writes in its own feature 'catalogue' only; it wrote
  'Orders.Order'.`), an unknown entity or command, or a standard-kind command is an extension failure. Updates and
  deletes of other records wait for a data-access change. A handler changes only its own record.
- **No external calls.** Handlers and subscribers must not call systems outside the database (mail, HTTP, files):
  their effects cannot be rolled back. A command handler can call a declared port (see [Ports](#ports)), within the limits stated there. External effects go to notifications (ADR-0027) or, later, the outbox
  ([ADR-0028](../../docs/adr/0028-same-transaction-event-subscribers.md)).
- **5 levels.** The command's own events are level 1. An event at level 6 is an extension failure (500) whose log
  message names the subscriber whose write fired it and the chain, e.g. `Contract 'Catalogue.OnPing' failed: events
  nest deeper than 5 levels: Catalogue.Ping → Catalogue.Pong → Catalogue.Ping → Catalogue.Pong → Catalogue.Ping →
  Catalogue.Pong`.
- **Rollback.** Any failure rolls back the whole request, the emitting command included:
  - a refusal answers 422 `{ "field": null, "code": "subscriber", "message": "<the refusal>" }`;
  - a refused write answers 422 code `subscriber`, e.g. `Catalogue.RecordPriceChange could not create Price change:
    Price is required.`;
  - an exception, or a nesting too deep, answers 500 `extensionFailed` (details in the log).
- **Deleting a repriced product is refused.** In the sample, every reprice leaves a `PriceChange` row that references
  the product, so deleting a repriced product answers 409 (referenced). This is intended: the price history keeps its
  product.

## Notification channels

A channel adapter carries a stored notification to a place people read it (mail, chat, a log). The platform stores the
notification and one delivery per default channel in the business transaction, then calls the adapter **after the
commit** from a background worker; a failing or slow adapter never changes the business change.

```csharp
using Karu.Extensions.Sdk;

public sealed class OutboxChannel : NotificationChannel
{
    public override async Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        if (message.Recipient.Email is not { } address)
            return ChannelResult.Failed("The recipient has no email address.");
        try
        {
            var line = $"{address}\t{message.Subject}\t{message.Link}{Environment.NewLine}";
            await File.AppendAllTextAsync("outbox.tsv", line, cancellationToken);
            return ChannelResult.Sent();
        }
        catch (IOException e)
        {
            return ChannelResult.Failed(e.Message);
        }
    }
}
```

Bind it in `infra/notifications.yaml` by its simple class name (the application model never names a channel):

```yaml
channels:
  inApp:  { adapter: InAppChannel }
  outbox: { adapter: OutboxChannel }
defaults: { channels: [inApp, outbox] }
```

- The contract is `INotificationChannel.SendAsync(ChannelMessage, CancellationToken)` returning a `ChannelResult`;
  derive from `NotificationChannel` or implement the interface. The class is non-abstract and public, with a public
  parameterless constructor, and is the only class of the model's extension projects with that name that implements the
  contract. `InAppChannel` and `LogChannel` are built in, need no assembly and are reserved names. A missing, ambiguous
  or abstract class, one without a usable constructor, or one reusing a built-in name is a KARU928 error at the
  `adapter` value, found by `karu validate`.
- `ChannelMessage(Channel, NotificationId, Definition, Recipient, Subject, Body, MessageKey, Link)`: `Recipient` is
  `ChannelRecipient(Subject, DisplayName, Email)` (`Email` is null when the user has none); `Subject` is the message text
  cut to 120 characters (the last one `…` when cut), `Body` the full text, `MessageKey` the label key of the text and
  `Link` the app-relative route of the record's detail page (for example `/catalogue/product/7`), null when there is none.
- Answer `ChannelResult.Sent()` or `ChannelResult.Failed(error)` (the error text is required and stored as the delivery's
  last error); `IsSent` and `Error` read them back. An exception counts as failed: the stored text is
  `<ExceptionType>: <message>`, without a stack, cut to 1000 characters. A send that takes longer than 30 s is cut off
  (`Timed out after 30 s.`); honour the `CancellationToken` to stop early.
- Delivery is **at-least-once**: a failed send is retried after 30 s, 2 min, 10 min and 1 h and the fifth failure ends
  the delivery; a crash between the send and the bookkeeping repeats the send after a lease of 5 minutes. Make the adapter
  tolerate a repeated `NotificationId`. Adapters get a copy of the message made through JSON and share no platform object.
- Wire (camelCase, every property always written): `{"channel":"outbox","notificationId":12,"definition":"Catalogue.ProductAwaitsApproval",
  "recipient":{"subject":"dev:manager.dev","displayName":"manager.dev","email":null},"subject":"…","body":"…","messageKey":"…","link":"/catalogue/product/7"}`;
  result `{"sent":true}` or `{"sent":false,"error":"Mailbox full"}`. `ToJson()`/`FromJson(JsonElement)` round-trip both.
- The adapter classes are not contracts: they have no `[KaruContract]` attribute and never raise KARU920.

The example above is compiled in `tests/Karu.Extensions.Tests/ChannelContractTests.cs`.

## The extensions folder and building

Extension projects live next to the model, one folder per project:

```text
<model>/
  app.yaml
  features/...
  extensions/
    Catalogue.Extensions/
      Catalogue.Extensions.csproj   references src/Karu.Extensions.Sdk
      IsPremium.cs
    Catalogue.Extensions.Tests/     skipped: folders ending in .Tests are never loaded
```

- Every `extensions/<Project>/` that holds `<Project>.csproj` is an extension project. Any other folder, and any file
  directly under `extensions/`, is ignored with a warning (KARU911).
- Karu never builds extensions. Build them yourself, e.g. `dotnet build extensions/Catalogue.Extensions` (or
  `dotnet build Karu.slnx` when the project is in the solution), before `karu validate` or starting the runtime.
- Karu loads the newer of `bin/Debug/net10.0/<Project>.dll` and `bin/Release/net10.0/<Project>.dll` (Debug on a tie).
  The DLL and its PDB are read into memory, so the files stay unlocked and can be rebuilt while the runtime runs; a
  restart picks up the new build. The SDK is shared with the host, so SDK types have one identity.
- A DLL older than the newest `.cs` or `.csproj` of its project (outside `bin/` and `obj/`) is still loaded, with a
  warning (KARU913).
- `karu validate` loads and matches extensions only when the model itself has no errors. `karu ui`, `karu migrations
  add` and `karu migrate` never load them. Implementation-side diagnostics point at the C# file and the line of the
  class's `Calculate`, `Check`, `Handle` or `Resolve` method, read from the portable PDB (the DLL at line 1 without a PDB).

### Diagnostics KARU911–920

| Code | Severity | Where | Meaning |
| --- | --- | --- | --- |
| KARU911 | warning | the folder or file | `extensions/Scratch is ignored: an extension project folder holds Scratch.csproj`; a file under `extensions/` is ignored too |
| KARU912 | error | `<Project>.csproj`:1:1 | not built: no bin/Debug or bin/Release net10.0 DLL; run `dotnet build extensions/<Project>` |
| KARU913 | warning | `<Project>.csproj`:1:1 | the DLL is older than a source file; run `dotnet build extensions/<Project>` |
| KARU914 | error | the DLL:1:1 | the DLL could not be loaded (not a .NET assembly, a missing dependency) |
| KARU915 | error | the contract name in YAML | a declared contract has no implementation in any extension project |
| KARU916 | error | the class | the class's `[KaruContract]` names a contract the model does not declare (with did-you-mean) |
| KARU917 | error | the class | the class implements another kind than the model declares, e.g. `ApplyPriceChange implements contract 'Catalogue.ApplyPriceChange' as an event handler, but the model declares it as a command handler` |
| KARU918 | error | the class | the calculation returns another type than the contract's `output` |
| KARU919 | error | the second class | the contract is already implemented by another class (named with its file and line) |
| KARU920 | error | the class | unusable: no `[KaruContract]` attribute, not public, or no public parameterless constructor (the message names its base class, e.g. `CommandHandler`, `EventSubscriber`, `ApproverResolver` or `RowFilter`) |

Abstract classes are skipped. When a project is not built (KARU912) or cannot be loaded (KARU914), KARU915 is not
reported, because that project may hold the missing implementations. Any error stops `karu validate` (exit 1) and the
runtime (exit 2); warnings do not.

## Wire format

Every call goes through one interface (ADR-0005):

```csharp
public interface IExtensionInvoker
{
    Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default);
}
```

The input is a JSON object with one property per field of the input record, written in the formats of the table above
(`EntityRecord.ToJson()`, `WireFormat.Write`). A property the entity does not have is rejected before extension code
runs. A missing property reads as null. A calculation's input may not carry a non-null value for a computed field.

```json
{"id":7,"sku":"TV-55","name":"OLED","price":1299.00,"warrantyMonths":24,"status":"Active","brand":{"id":3,"display":"Lumina"}}
```

The result (`InvocationResult`) holds exactly one of a calculation value, an outcome, an approver subject list or a failure, and survives a
JSON round trip (`ToJson()`, `FromJson()`) byte for byte:

```json
{"contract":"Catalogue.IsPremium","kind":"calculation","value":true}
{"contract":"Catalogue.PremiumNeedsWarranty","kind":"rule","valid":false,"errors":[{"field":"warrantyMonths","message":"Premium products need at least 12 warranty months."}]}
{"contract":"Catalogue.IsPremium","kind":"calculation","failure":"Contract 'Catalogue.IsPremium' failed: boom"}
```

A calculation that returns null has `"value":null`. A failure for a contract the invoker does not know has no `kind`.

### Command handler calls

The input names the command and carries the record (every field, computed ones included) and the command's input:

```json
{"command":"Catalogue.RepriceProduct","record":{"id":7,"sku":"TV-55","name":"OLED","price":100.00,"warrantyMonths":24,"status":"Active","brand":{"id":3,"display":"Lumina"},"premium":false},"input":{"percent":10}}
```

A valid outcome always has `changes` (maybe `{}`), in the handler's order; an invalid one has none:

```json
{"contract":"Catalogue.ApplyPriceChange","kind":"commandHandler","valid":true,"errors":[],"changes":{"price":110.00}}
{"contract":"Catalogue.ApplyPriceChange","kind":"commandHandler","valid":false,"errors":[{"field":"price","message":"..."}]}
```

A command that does not name the contract as its handler is a failure:
`Contract 'X' was called for command 'C', which does not name it as its handler.`

### Event subscriber calls

The input is the event, its source and every field of the event (`EventRecord.ToJson()`):

```json
{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"sku":"TV-55","price":110.00,"percent":10}}
```

A valid outcome always has `writes` (maybe `[]`), in order, with qualified names; a refusal has exactly one error with
field null and no writes:

```json
{"contract":"Catalogue.RecordPriceChange","kind":"eventHandler","valid":true,"errors":[],"writes":[{"create":"Catalogue.PriceChange","values":{"product":7,"price":110.00,"percent":10}}]}
{"contract":"Catalogue.X","kind":"eventHandler","valid":true,"errors":[],"writes":[{"run":"Catalogue.DiscontinueProduct","id":7,"input":{}}]}
{"contract":"Catalogue.RecordPriceChange","kind":"eventHandler","valid":false,"errors":[{"field":null,"message":"Prices are frozen."}]}
```

In `changes`, `values` and `input`, a reference is the target's key as a JSON integer (a string for a uuid or string
key), not `{id, display}`; a run's `"id"` is the same (`{"run":"Logistics.X","id":"EU/WEST","input":{}}`); decimals are
exact JSON numbers. `InvocationResult.FromJson` rejects `changes` or `writes` on another kind or on an invalid outcome,
and a valid handler or subscriber outcome without them. The engine reads only this JSON (`InvocationResult.Changes`,
`InvocationResult.Writes`), never the extension's objects, so an out-of-process host can produce the same results.

This invocation format is not the data API's format: the data API sends decimals as strings, the invocation format
as exact JSON numbers. The two never meet; `Karu.Data` converts typed values on both sides.

### Row filter calls

Input `{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","entity":"Catalogue.Product","user":"sales.dev","roles":["Sales"]}`
(`RowFilterInput`); result `InvocationResult.ForRowFilter(contract, condition)` with `Condition` (explicit-form JSON, null for
no restriction): `{"contract":"…","kind":"rowFilter","condition":{"field":"status","op":"ne","value":"Draft"}}`.

## Synchronous calls

`InvokeAsync` is asynchronous because ADR-0005 names it so and a future out-of-process host needs it. The in-process
invoker always returns a completed task, so the engines (`Karu.Data` is synchronous Dapper) call it with
`.GetAwaiter().GetResult()` without deadlock risk. An out-of-process invoker must first make the save pipeline
asynchronous; that is a later change.

## Ports

A port is a typed call to an outside service (a tax registry, a payment provider). The model declares it under `ports:`
and a contract lists the ones it calls in `uses:`; an infrastructure binding (`infra/connectors.yaml`) picks the adapter
that talks to the service. Extension code sees three things: the handler context, the port client and, on the adapter
side, the call context.

### A handler with a context

A command handler overrides the three-argument `Handle` to get a `HandlerContext`. The two-argument form keeps working
unchanged (the base class calls it from the context form), so existing handlers need no edit. A class overrides one of
the two; overriding neither throws `NotImplementedException("<Type> overrides neither Handle method.")`.

```csharp
[KaruContract("Customers.VerifyTaxNumber")]
public sealed class VerifyTaxNumber : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
    {
        try
        {
            var answer = context.Port("TaxRegistry").Call("Verify", new Dictionary<string, object?>
            {
                ["taxNumber"] = record.Get<string>("taxNumber"),
                ["country"] = "DE",
            });
            return answer.Get<bool>("valid")
                ? HandlerResult.Ok.Set("taxNumber", answer.Get<string>("taxNumber"))
                : HandlerResult.Fail("taxNumber", "The tax registry does not know this number.");
        }
        catch (PortException e)   // a failed or timed-out call; the message is safe to show
        {
            return HandlerResult.Fail("taxNumber", e.Message);
        }
    }
}
```

- `context.RequestId` is the id of the root write; `context.Port(name)` takes the name as written in `uses:` or the
  qualified name (`Customers.TaxRegistry`). A port the contract does not declare is an extension failure naming the
  declared ones. `HandlerContext.None` has no request id and no ports.
- `IPortClient.Call(operation, input)` takes values by field name (unset fields are null) and returns `PortValues`.
  Values follow the wire format per field kind: decimals exact, dates `yyyy-MM-dd`, datetimes UTC; a value field takes
  a `ValueRecord` or a dictionary of its parts. Read the answer like a record: `Get<T>(name)`, `IsNull(name)`,
  `GetValue(name)` for a value field (a `ValueRecord`), `this[name]`, `Names`, `ToJson()`. A misspelt name throws
  `UnknownFieldException` (`... Did you mean 'taxNumber'?`), a wrong type `FieldTypeException`.
- A failed call throws `PortException` with `Port`, `Operation` and `Kind`. The message is safe:
  `Customers.TaxRegistry.Verify timed out after 5 s.` (`TimedOut`) or `Customers.TaxRegistry.Verify failed.`
  (`AdapterFailed`). `Detail` is the adapter's redacted text, for the platform's log; do not show it to users. A
  handler that does not catch it fails the request with 502 `portFailed` and nothing is saved.

### An adapter

An adapter derives from `PortAdapter`, declares each setting it reads with `[PortSetting("key")]` (the binding must
list it; the adapter cannot read any other) and implements each operation as a public method taking its input type and
a `PortCallContext` and returning a task of its output type. Input and output types are plain classes or records whose
properties match the port's fields by PascalCase name. The class needs a public parameterless constructor.

```csharp
public sealed record TaxNumberQuery(string? TaxNumber, string? Country);
public sealed record TaxNumberCheck(bool? Valid, string? TaxNumber);

[PortSetting("baseUrl")]
[PortSetting("apiKey")]
public sealed class HttpTaxRegistry : PortAdapter
{
    public async Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, context.Settings["baseUrl"] + "/verify")
        {
            Content = JsonContent.Create(input),
        };
        request.Headers.Authorization = new("Bearer", context.Settings["apiKey"]);
        request.Headers.Add("Idempotency-Key", context.IdempotencyKey);
        using var response = await context.Http.SendAsync(request, context.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TaxNumberCheck>(context.CancellationToken))!;
    }
}
```

`PortCallContext` holds `Port`, `Operation`, `RequestId`, `IdempotencyKey`, `Settings`, `Http` and `CancellationToken`.
`Http` has the binding's timeout (1 to 30 s, default 5 s) and the token is cancelled when the call outlasts it. Reading
an undeclared key from `Settings` throws `KeyNotFoundException` naming the declared keys, and
`Settings.ToString()` prints names only (`PortSettings(apiKey, baseUrl)`), never values. Do not log values.

### Idempotency keys

Every root write (a record or command request, an approval decision) gets a request id; nested writes share it. The
idempotency key of a call is `<requestId>-<invocation>-<call>`: `invocation` counts the handler runs of the root write,
`call` the port calls of that run, both from 1. It is unique per call, so send it to the service in the idempotency
header. The platform never retries a call; if the adapter retries one itself it reuses the same key.

### The transaction limit

A handler runs inside the write's database transaction, and the call blocks until it returns (the SQLite write lock is
held meanwhile, hence the short timeout). If the transaction later rolls back (a later handler refuses, a rule fails, a
port fails), the outside effect of an earlier call **stays**: Karu cannot undo it. So make a port call idempotent with
the key, prefer calls that only read or check, and do the irreversible call last. A port call while handling a write
an event subscriber returned is an extension failure (ADR-0028).

### Wire format of a call

`HandlerInput` JSON gains three optional properties, written only when set: `requestId`, `invocation` (1 or more) and
`subscriber` (the qualified event handler contract). Without them the JSON is unchanged.

```json
{"command":"Customers.VerifyTaxNumber","record":{...},"input":{},"requestId":"0192f5c8a3b07a2b9d7e5a1c4f3e8b60","invocation":1}
```

A failed port call comes back as an ordinary failure with the failed port's name; nothing else carries `port`:

```json
{"contract":"Customers.VerifyTaxNumber","kind":"commandHandler","failure":"Customers.TaxRegistry.Verify timed out after 5 s.","port":"Customers.TaxRegistry"}
```

### Testing a handler that calls a port

`Karu.Extensions.Testing` runs a handler with fake or real ports; no network is involved unless you ask for it.

```csharp
var host = ExtensionTestHost.Load(modelFolder, typeof(CheckTaxNumber).Assembly);
var customer = host.Record("Customers.Customer", new() { ["name"] = "Acme", ["taxNumber"] = "de 123 456 789" });
var command = host.Input("Customers.VerifyTaxNumber", new());
var registry = host.Fake("Customers.TaxRegistry")
    .On("Verify", input => new() { ["valid"] = true, ["taxNumber"] = "DE123456789" });

var outcome = host.Handle("Customers.VerifyTaxNumber", customer, command,
    new Dictionary<string, IPortClient> { ["Customers.TaxRegistry"] = registry });

Assert.Equal("DE123456789", Assert.Single(outcome.Changes).Value);
Assert.Equal("DE", Assert.Single(registry.Calls).Input.Get<string>("country"));
```

- `host.Fake(port)` returns a `FakePort`; the key in the dictionary is the qualified port, the handler uses it by the
  name in `uses` or qualified. `On(operation, input => answer)` answers with output values by field name,
  `Fails(operation, PortFailureKind.TimedOut)` throws the runtime's `PortException` (a handler may catch it), `Calls` lists
  `(Operation, PortValues Input)` in call order. Input and answer go through the same `PortValues` conversion as at
  runtime, so a wrong type or a misspelt name fails with the runtime's message.
- A `PortException` the handler does not catch, like every other handler failure, makes `Handle` throw
  `ExtensionTestException` with the failure text (`Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify timed out after 5 s.`).
- `host.Adapter(port, adapter, settings, timeout, http, requestId)` returns a port client that runs a real adapter
  instance through the platform's gateway: only the settings it declares are passed, `Http` has the timeout (default 5 s,
  or your own `HttpClient`, for example one aimed at a local stub server), the idempotency key is `<requestId>-1-<call>`
  (request id `test` unless given). An adapter that does not match the port throws `ExtensionTestException` with the
  KARU931/KARU932 text of `karu validate`. Dispose the client when you are done. Use a made-up key in tests, never a
  real secret.

## Jobs

A scheduled job is a class that derives from `ScheduledJob`. It is public, non-abstract, has a public parameterless
constructor and is named like its contract in `infra/jobs.yaml`; the platform creates a new instance for every run and
calls `Run(JobContext)` once.

```csharp
using Karu.Extensions.Sdk;

public sealed class RefreshPremiumFlags : ScheduledJob
{
    public override Task Run(JobContext context)
    {
        for (var page = 1; ; page++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var rows = context.Query("Catalogue.ActiveProducts", page, 100);
            foreach (var row in rows.Rows)
            {
                var result = context.Run("Catalogue.RefreshPremium", row.Id);
                if (!result.Ok)
                    throw new InvalidOperationException($"{row.Get<string>("sku")}: {result.Status}");
            }
            if (page * rows.Size >= rows.Total) break;
        }
        return Task.CompletedTask;
    }
}
```

`JobContext` gives `Job` (the job's name), `Contract`, `RunId`, `UtcNow` (the platform clock, UTC),
`CancellationToken` (it fires when the host stops), `Query(name, page, size)` and `Run(command, id, input)`. It exposes
no connection, service or model.

- **Listed names only.** A contract lists the queries it may read and the commands it may run. Any other name throws
  `JobUsageException`, for example `RefreshPremiumFlags may not run Catalogue.PublishProduct; its contract lists the
  commands Catalogue.RefreshPremium.` A page size outside 1 to 100 throws `Page size must be from 1 to 100.`
- **Rows.** `JobRow` has `Id`, `Paths` (in select order), `this[path]` and `Get<T>(path)`. Values use the wire format's
  CLR types: exact `decimal`, `DateOnly`, UTC `DateTime`, references as the target's `long` id, and paths such as
  `brand.name` as selected. An unknown path throws `UnknownFieldException` with a did-you-mean; the wrong type throws
  `FieldTypeException`.
- **Commands run as System.** A command run by a job needs exactly `[System]` permission and is a custom command;
  the row filters of System apply. Each command runs in **one transaction** of its own, with availability, rules,
  calculations, handlers, audit, events and notifications as for any command. A refused command is a result, not an
  exception: `Ok` is true only for status `ok`; the other statuses are `invalid` (with `Errors`), `notAvailable`,
  `notFound` and `approvalUnavailable`.
- **Schedule.** A job's `cron` is a Quartz expression **with a seconds field**, read in **UTC**
  (`0 0 2 * * ?` is 02:00:00 UTC every day). There is **no catch-up**: a run missed while the host was down is not made
  up, and a job never overlaps itself (a firing that finds the previous run still going is skipped).
- **Failure.** An exception from `Run` ends the run as failed with a short summary on the run's row; the next firing
  runs as usual.

### Testing a job

`ExtensionTestHost.JobContext(contract)` (in `Karu.Extensions.Testing`) returns a `FakeJobContext` for a job contract of
the model's `infra/jobs.yaml`, and `RunJob(job, context)` runs a job against it. The job class is any `ScheduledJob`:
a test needs no extension assembly for it.

```csharp
var host = ExtensionTestHost.Load("<model folder>", typeof(IsPremium).Assembly);
var context = host.JobContext("RefreshPremiumFlags");
context.Clock = new DateTime(2026, 3, 1, 2, 0, 0, DateTimeKind.Utc);
context.OnQuery("Catalogue.ActiveProducts",
    new Dictionary<string, object?> { ["id"] = 7L, ["sku"] = "TV-55" },
    new Dictionary<string, object?> { ["id"] = 8L, ["sku"] = "TV-65" });
context.OnRun("Catalogue.RefreshPremium", (id, input) => id == 8
    ? new JobCommandResult(JobCommandStatus.Invalid, [new JobFieldError(null, "rule", "Not available.")])
    : JobCommandResult.Success());

await host.RunJob(new RefreshPremiumFlags(), context);   // a failing job throws ExtensionTestException
// context.Calls is [("Catalogue.RefreshPremium", 7, null), ("Catalogue.RefreshPremium", 8, null)]
```

- `OnQuery(name, rows)` sets the canned rows of a listed query; each row is a dictionary of path to value, where `id`
  is the record id (rows without one are numbered from 1). `OnQuery(name, IEnumerable<JobRow>)` takes ready rows. The
  fake pages them: `Query(name, page, size)` returns the slice and the total, and a bad page or size throws
  `JobUsageException`, as at runtime. A listed query without canned rows is empty.
- `OnRun(name, answer)` answers a listed command from its id and input; without it the command is ok. `Calls` holds
  `(Command, Id, Input)` of every run in order; `QueryCalls` holds `(Query, Page, Size)` of every page read.
- `Clock` (UTC, default 2026-01-01T00:00:00Z), `Cancellation` (a token, default none) and `Id` (the run id, default 0)
  are settable; the job sees them as `UtcNow`, `CancellationToken` and `RunId`. `Job` is the first job bound to the
  contract in `infra/jobs.yaml`.
- A name the contract does not list throws `JobUsageException` with the runtime's text, also from `OnQuery` and
  `OnRun`. An unknown contract name throws `ExtensionTestException` naming the declared job contracts.
- `RunJob` awaits the job. An exception becomes `ExtensionTestException` whose message is the run summary of the
  platform: `TypeName: message` of the exception (the first inner one of an `AggregateException`), cut to 1000
  characters. The fake runs no model, command or database: commands and queries are only what the test sets.

## Identity adapters

With `claimMapping: MapGroups` under the model's `provider`, the runtime calls an identity adapter at every OIDC
sign-in. It is a public, non-abstract class deriving from `IdentityAdapter` with a public parameterless constructor and
the name given in `claimMapping`. The runtime makes one instance per process.

```csharp
using Karu.Extensions.Sdk;

public sealed class MapGroups : IdentityAdapter
{
    public override IdentityMapping Map(IdentityClaims claims)
    {
        var roles = new List<string>();
        foreach (var group in claims.ValuesOf("groups"))
            if (group == "g-42") roles.Add("Manager");
        return new IdentityMapping(roles);
    }
}
```

`IdentityClaims` has `Issuer`, `Subject`, `Claims` (each claim value as an `IdentityClaim(Type, Value)` pair, in token
order), `DeclaredRoles` (the roles the model declares) and `ValuesOf(type)` (the values of that claim type, compared
ordinally, in token order; empty when the type is absent). `IdentityMapping` has `Roles`, an optional `DisplayName` and an
optional `Email`. The lists are copied read-only, so neither the runtime nor the adapter can change the other's list.

- **Pure and synchronous.** `Map` returns a result from its arguments and does nothing else. It has no settings, no
  services, no connection and no model, and makes no outside calls.
- **Roles are filtered after mapping.** The runtime keeps only the declared roles (`System` and undeclared names are
  dropped and logged), exactly as for roles read from a claim.
- **A failure fails the sign-in.** An exception from `Map` ends the sign-in with no session and no stored change; the
  browser goes to `/?signInError=1` and the log names the adapter class, not the token values.

## Testing extensions

`src/Karu.Extensions.Testing` holds test helpers that work with any test framework (it references no test framework).
A test project references `Karu.Extensions.Testing` and the extension project as a normal project reference, then:

```csharp
using Karu.Extensions.Testing;

var host = ExtensionTestHost.Load("<model folder>", typeof(IsPremium).Assembly);
var product = host.Record("Catalogue.Product", new() { ["price"] = 1500m, ["warrantyMonths"] = 6 });
bool premium = host.Calculate<bool>("Catalogue.IsPremium", product);
RuleOutcome outcome = host.Check("Catalogue.PremiumNeedsWarranty", product); // Valid, Errors
```

- `Load` builds the metamodel of the model folder; model errors throw `ExtensionTestException` with the diagnostics
  (also in its `Diagnostics` property). It matches only the given assembly's classes, which are already loaded in the
  test's context: contracts the assembly does not implement are fine, every other mismatch (KARU916–920) throws with
  the same message as `karu validate`.
- `Record` builds the record with `EntityRecord.Create`: unset fields are null, a misspelt field throws the
  `UnknownFieldException` above (did-you-mean), a value of the wrong type a `FieldTypeException`. Rules see computed
  values only when the test sets them; calculations reject them, as at runtime.
- `Calculate<T>` and `Check` go through `InProcessInvoker` and the wire format, so serialisation is exercised. A failure
  (an exception in the extension, a computed value in a calculation's input) throws `ExtensionTestException` with the
  failure text, e.g. `Contract 'Catalogue.IsPremium' failed: Catalogue.Product.price is null; read it as Decimal?
  instead.` So does an unknown or unimplemented contract, the wrong kind (`Check` on a calculation), a record of
  another entity, or a `T` other than the output's type (or its nullable form).

Command handlers and event subscribers have two helpers each, from the sample's `Catalogue.Extensions.Tests`:

```csharp
var product = host.Record("Catalogue.Product", new() { ["price"] = 200.00m });
var input = host.Input("Catalogue.RepriceProduct", new() { ["percent"] = -12.5m });
HandlerOutcome h = host.Handle("Catalogue.RepriceProduct", product, input); // Valid, Changes, Errors
// h.Changes is [price = 175.00m]

var e = host.Event("Catalogue.ProductRepriced", sourceId: 7,
    new() { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m });
SubscriberOutcome s = host.Dispatch("Catalogue.RecordPriceChange", e);      // Valid, Writes, Refusal
// s.Writes is [CreateWrite("Catalogue.PriceChange", { product = 7L, price = 110.00m, percent = 10m })]
```

- `Input(command, values)` builds the input record of a command (qualified name), with the did-you-mean and type
  errors of `Record`.
- `Handle(command, record, input)` runs the command's handler as the engine calls it. A command without a handler, a
  record of another entity, an input of another command, or a failure throws `ExtensionTestException`. `Changes` holds
  typed values (decimal, `long` for references), read back from the JSON.
- `Event(event, sourceId, values, sourceEntity)` builds an event. `sourceEntity` is optional when exactly one entity's
  commands emit the event.
- `Dispatch(contract, event)` runs an event handler. `Writes` are `CreateWrite` and `RunWrite` with qualified names
  and typed values; a refusal sets `Refusal` and leaves `Writes` empty. An event the contract does not handle, or a
  failure, throws `ExtensionTestException`.
- The helpers check what the invoker checks (unknown fields, foreign-feature writes, wrong types), not what the engine
  checks inside the transaction: field rules on changes, state fields, rules run again, and the subscriber's writes
  through the pipeline. Those are covered by the data and runtime tests.

Row filters have one helper, `Filter`:

```csharp
RowFilterOutcome sales = host.Filter("Catalogue.ProductsForRole", "sales.dev", "Sales");
// sales.Condition is {"field":"status","op":"ne","value":"Draft"}; sales.IsUnrestricted is false
RowFilterOutcome manager = host.Filter("Catalogue.ProductsForRole", "manager.dev", "Manager", "Sales");
// manager.IsUnrestricted is true (Condition is null)
```

`Filter(contract, user, params roles)` runs the filter through the invoker and the wire format. `Condition` is the explicit
form as a `JsonNode`. A throwing filter, another kind of contract or an unimplemented contract throws
`ExtensionTestException` (a failure with its text, which names the contract).

## Walkthrough: the sample

`samples/backoffice` (add-extension-sdk D14) has one stored calculation and one rule on `Catalogue.Product`, and
(add-handlers-and-events D10) a command handler and an event subscriber (step 6).

1. **Declare the contracts and use them** in `features/catalogue/catalogue.app.yaml`:

   ```yaml
   entities:
     Product:
       fields:
         # ... sku, name, brand, category, price, warrantyMonths, status
         premium:        { type: bool, computed: IsPremium, stored: true }
       rules: [PremiumNeedsWarranty]

   contracts:
     IsPremium:            { kind: calculation, input: Product, output: bool }
     PremiumNeedsWarranty: { kind: rule, input: Product }
   ```

   `premium` is stored, so it is a nullable column that is recalculated on every save of the product, and lists can
   sort and filter on it. The YAML holds no threshold: the logic is C#.

2. **Implement them** in `extensions/Catalogue.Extensions/` (a class library with a runtime reference to
   `src/Karu.Extensions.Sdk` and an analyzer-only reference to `Karu.Extensions.Generator`): `IsPremium.cs` returns `price >= 1000`, and `PremiumNeedsWarranty.cs` fails with
   `Premium products need at least 12 warranty months.` on `warrantyMonths` when the price is 1000 or more and the
   warranty is below 12 (the classes are shown under Authoring API above). The rule decides from the price, not from
   `premium`, so it also holds for rows whose `premium` is still NULL.

3. **Unit-test them** in `extensions/Catalogue.Extensions.Tests/` (xunit, referencing `Karu.Extensions.Testing` and the
   extension project). The tests find the model folder by walking up from the test output to `Karu.slnx` and cover
   the boundary prices 999.99 and 1000.00:

   ```csharp
   static readonly ExtensionTestHost Host = ExtensionTestHost.Load(FindModelFolder(), typeof(IsPremium).Assembly);

   [Fact]
   public void Price_of_1000_is_premium() =>
       Assert.True(Host.Calculate<bool>("Catalogue.IsPremium",
           Host.Record("Catalogue.Product", new() { ["price"] = 1000.00m, ["warrantyMonths"] = 0 })));
   ```

   Folders ending in `.Tests` are never loaded as extension projects.

4. **Generate the migration.** `dotnet run --project src/Karu.Cli -- migrations add samples/backoffice add_premium`
   wrote `migrations/<dialect>/0002_add_premium.sql` for SQLite and PostgreSQL (the nullable `premium` column only)
   and updated `migrations/model-snapshot.json`. Existing products keep `premium` NULL until they are next saved.

5. **Build, validate and run.** Both projects are in `Karu.slnx` (folder `/samples/`), so `dotnet build Karu.slnx`
   builds them. Then `karu validate samples/backoffice` prints `model is valid`, and the runtime logs
   `Extension project Catalogue.Extensions loaded from <dll>` at startup. Over HTTP, a product posted with price
   `1500.00` and warranty 6 is a 422
   `{"errors":[{"field":"warrantyMonths","code":"rule","message":"Premium products need at least 12 warranty months."}]}`
   and nothing is stored; with price `1299.00` (and 12 months) it is a 201 with `premium: true`. The web app shows
   `premium` read-only on the product's detail page and leaves it off the create page.

6. **Reprice (add-handlers-and-events).** The sample adds the `PriceChange` entity (product, price, percent), the
   command `RepriceProduct` (Active products, Manager, `input: { percent }`, handler `ApplyPriceChange`, emits
   `ProductRepriced`) and the subscriber `RecordPriceChange`, shown under Command handlers and Event subscribers above.
   `migrations/<dialect>/0003_add_price_change.sql` adds the table. A Manager who reprices an Active product of price
   `100.00` by 10 percent gets a 200 with price `110.00`, and a `PriceChange` for that product with price `110.00` and
   percent `10.00` is stored in the same transaction. `PriceChange` has no create, update or delete permission, so
   only the subscriber writes it; Managers read it through its default pages and the data API.

## Transaction-scoped handler data

Command-handler contracts may declare `data: { queries: [...], creates: [...], commands: [...] }`.
`HandlerContext.Data` implements `IHandlerData`: `Query` returns paged full source records plus a total, `Create` returns the new ID, and `Run` executes a custom command. Names must be declared; queries must be YAML queries selecting `id`. All operations share the root transaction, and a failed operation marks it for rollback. Nesting is limited to five levels. Listed operations are service capabilities that bypass public roles and row filters; validate ownership in the root handler. Business checks, soft-delete handling and auditing still apply.

`HandlerDataExtensions.QueryAll(query, parameters)` returns every row of a query: it reads pages of 100 in order and stops when the rows reach the total or a page is empty. The generated typed calls (ADR-0038; see [the generator README](../Karu.Extensions.Generator/README.md#handler-data)) use it for their queries, and helpers may call it directly. Use `Query` with a page and size to read one page.

`HandlerContext.User` is the stable caller subject, `UtcNow` is the platform clock and `Services` carries invocation-local dependencies. `IExtensionInvoker.InvokeHandlerAsync` carries these services explicitly; decorators must forward it. The original invocation method remains supported. Row-filter context additionally exposes optional `Subject`; its `User` retains the display name.

See [the guide](../../docs/guide/build/extensions.md#transaction-data-capabilities) for declaration examples, authorization semantics and `ExtensionTestHost.Data` test fakes.

## Child collections

`EntitySchema.Collections` maps an aggregate root's collection names to the child schemas, which have no owner field. `EntityRecord.Children(name)` returns the child records a record carries:
- Command-handler records and `IHandlerData.Query` rows carry all their collections.
- Other records carry none. On those, `Children` throws `InvalidOperationException`; `HasChildren` tests first.
- An unknown name throws `UnknownFieldException`.

In JSON, a collection follows the fields as an array of child objects.

`HandlerResult.SetChildren(name, items)` replaces a collection, and `CollectionChanges` lists the replaced collections. Each item holds child field values as for `Set`, plus `id` to update a live child. Children left out are deleted. The invoker checks every item against the child schema, and the change travels in the result's `changes` under the collection name as a JSON array (`ChildEffects`). `IHandlerData.Create` accepts collection arrays in `values`. In tests, `ExtensionTestHost.Record` takes collections as sequences of dictionaries, and `HandlerOutcome.Children(name)` returns the items a handler set. See [the guide](../../docs/guide/build/extensions.md#child-collections-in-handlers).
