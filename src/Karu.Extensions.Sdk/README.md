# Karu.Extensions.Sdk

The API that extension authors write calculations and rules against. It references no NuGet package and no other
project (a test checks the project file), so an extension project depends only on this SDK and the .NET shared
framework. It is a project reference for now; NuGet packaging comes later.

Namespace: `Karu.Extensions.Sdk`. The in-process host (`InProcessInvoker`, `BoundContract`) lives in the separate
`Karu.Extensions` project, which extension code never needs.

## Authoring API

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
- `ICalculation` and `IRule` are the untyped interfaces behind the base classes; derive from the base classes.

### The record

`EntityRecord` is read-only and untyped (ADR-0004):

| Member | Meaning |
| --- | --- |
| `Entity` | the qualified entity name, e.g. `Catalogue.Product` |
| `Id` | the record id (`long?`), null before the first save |
| `Get<T>(field)` | a typed read; T as in the table below, or its nullable form |
| `IsNull(field)` | true when the value is null |
| `Ref(field)` | a reference as `RecordRef(long Id, string Display)`, or null |

Field types map to CLR types as follows (D5):

| Model type | `Get<T>` type | Wire format |
| --- | --- | --- |
| id | `long` | JSON integer |
| string | `string` | JSON string |
| int | `int` | JSON integer |
| decimal | `decimal` | JSON number, exact (never through double) |
| bool | `bool` | JSON boolean |
| date | `DateOnly` | `"yyyy-MM-dd"` |
| datetime | `DateTime` (UTC) | `"yyyy-MM-dd'T'HH:mm:ss.fff'Z'"` |
| enum | `string` (the value name) | JSON string |
| ref | `RecordRef` via `Ref(field)` | `{ "id": 3, "display": "Lumina" }` |

Null is JSON null. A null read as a type that cannot be null fails; read it as the nullable type instead.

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
  class's `Calculate` or `Check` method, read from the portable PDB (the DLL at line 1 without a PDB).

### Diagnostics KARU911–920

| Code | Severity | Where | Meaning |
| --- | --- | --- | --- |
| KARU911 | warning | the folder or file | `extensions/Scratch is ignored: an extension project folder holds Scratch.csproj`; a file under `extensions/` is ignored too |
| KARU912 | error | `<Project>.csproj`:1:1 | not built: no bin/Debug or bin/Release net10.0 DLL; run `dotnet build extensions/<Project>` |
| KARU913 | warning | `<Project>.csproj`:1:1 | the DLL is older than a source file; run `dotnet build extensions/<Project>` |
| KARU914 | error | the DLL:1:1 | the DLL could not be loaded (not a .NET assembly, a missing dependency) |
| KARU915 | error | the contract name in YAML | a declared contract has no implementation in any extension project |
| KARU916 | error | the class | the class's `[KaruContract]` names a contract the model does not declare (with did-you-mean) |
| KARU917 | error | the class | the class implements the contract as a rule but the model declares a calculation, or the reverse |
| KARU918 | error | the class | the calculation returns another type than the contract's `output` |
| KARU919 | error | the second class | the contract is already implemented by another class (named with its file and line) |
| KARU920 | error | the class | unusable: no `[KaruContract]` attribute, not public, or no public parameterless constructor |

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

The result (`InvocationResult`) holds exactly one of a calculation value, a rule outcome or a failure, and survives a
JSON round trip (`ToJson()`, `FromJson()`) byte for byte:

```json
{"contract":"Catalogue.IsPremium","kind":"calculation","value":true}
{"contract":"Catalogue.PremiumNeedsWarranty","kind":"rule","valid":false,"errors":[{"field":"warrantyMonths","message":"Premium products need at least 12 warranty months."}]}
{"contract":"Catalogue.IsPremium","kind":"calculation","failure":"Contract 'Catalogue.IsPremium' failed: boom"}
```

A calculation that returns null has `"value":null`. A failure for a contract the invoker does not know has no `kind`.

This invocation format is not the data API's format: the data API sends decimals as strings, the invocation format
as exact JSON numbers. The two never meet; `Karu.Data` converts typed values on both sides.

## Synchronous calls

`InvokeAsync` is asynchronous because ADR-0005 names it so and a future out-of-process host needs it. The in-process
invoker always returns a completed task, so the engines (`Karu.Data` is synchronous Dapper) call it with
`.GetAwaiter().GetResult()` without deadlock risk. An out-of-process invoker must first make the save pipeline
asynchronous; that is a later change.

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

## Walkthrough: the sample

`samples/backoffice` (add-extension-sdk D14) has one stored calculation and one rule on `Catalogue.Product`.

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

2. **Implement them** in `extensions/Catalogue.Extensions/` (a class library whose `.csproj` references only
   `src/Karu.Extensions.Sdk`): `IsPremium.cs` returns `price >= 1000`, and `PremiumNeedsWarranty.cs` fails with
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
