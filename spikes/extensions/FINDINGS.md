# FINDINGS: extensions spike (Phase 0)

Spike folder: `spikes/extensions/`. Brief: [BRIEF.md](BRIEF.md). Everything is untracked and throw-away.
Run on WSL2 (kernel 6.6.87.2), .NET SDK 10.0.403, runtime Microsoft.NETCore.App 10.0.14, SDK compiler (csc) 5.9.0-1.26523.112.
The source generator (question 2) was done first and worked on the first full build, well inside the 2-hour stop rule;
by the machine clock the whole spike ran from 00:23 to about 00:35 CET, far inside the 4-hour box (final build and test at 00:34).

## Verdicts

| # | Question | Verdict |
| --- | --- | --- |
| 1 | Untyped record API pleasant enough? Misspelt field? | **VALIDATED**: both extensions are one-liners. A misspelt field fails **only at call time, only on the code path that reads it**, with a clear message (below) |
| 2 | Incremental source generator reads `*.app.yaml`, emits typed wrappers, YAML parser bundled | **VALIDATED**: YamlDotNet 18.1.0 shipped next to the generator as a second `/analyzer` DLL (details below) |
| 3 | Rename in YAML breaks the typed build clearly; nothing generated on disk | **VALIDATED**: real CS1061 / CS0246 errors pasted below; `git status` shows no generated files |
| 4 | Load into an ALC, discover by contract name, fail at load for missing / wrong kind / wrong output | **VALIDATED**: each case has a test; all errors are reported in one exception |
| 5 | One invoker for calculation and rule; rule failures mapped to field errors | **VALIDATED** |
| 6 | JSON round-trip of all inputs/outputs; second, out-of-process invoker with no contract or extension change | **VALIDATED** (minimal stdin/stdout host) |
| 7 | Cost: 10,000 in-process vs 1,000 out-of-process calls | **VALIDATED**: ~4-6 µs vs ~145-185 µs per call (~30-37x); host start ~140-200 ms |
| 8 | Unload and reload after a rebuild (collectible ALC) | **VALIDATED** for the mechanism (unload collected, rebuilt DLL at the same path reloads); no file watcher or long-running host was built |

## What was built

```
model/features/orders/orders.app.yaml   copy of the yaml-validator sample + OrderLine.unitPrice (decimal), see Surprises
shared/ModelYaml.cs                     YamlDotNet-based model reader, linked into BOTH the generator and the runtime
src/Karu.Sdk                            Record (untyped), EntitySchema, [KaruContract], ICalculation/IRule,
                                        Calculation<TOut>/Rule (untyped) and Calculation<TIn,TOut>/Rule<TIn> (typed), IRecordView<T>
src/Karu.Sdk.Generator                  netstandard2.0 IIncrementalGenerator (AdditionalFiles *.app.yaml -> typed views + contract bases)
src/Karu.Runtime                        AppModel, ExtensionLoader (collectible ALC), IExtensionInvoker, InProcessInvoker, OutOfProcessInvoker
src/Karu.ExtensionHost                  console host for the out-of-process invoker (JSON lines on stdin/stdout)
extensions/Orders.Untyped               OrderTotal + HasAtLeastOneLine against Record
extensions/Orders.Typed                 OrderTotal + HasAtLeastOneLine against generated Order/OrderLine
tests/Karu.Extensions.Tests             31 xunit tests
scripts/rename-experiment.sh            question 3
```

The two versions side by side (complete source of each extension project):

```csharp
// Untyped
[KaruContract("OrderTotal")]
public sealed class OrderTotal : Calculation<decimal>
{
    public override decimal Calculate(Record order) =>
        order.Children("lines").Sum(line => line.Get<int>("quantity") * line.Get<decimal>("unitPrice"));
}
[KaruContract("HasAtLeastOneLine")]
public sealed class HasAtLeastOneLine : Rule
{
    public override RuleResult Check(Record order) =>
        order.Children("lines").Count > 0 ? RuleResult.Ok : RuleResult.Fail("lines", "An order needs at least one line.");
}

// Typed: contract name, kind, input entity and output type all come from the generated base class
public sealed class OrderTotal : OrderTotalCalculation
{
    public override decimal Calculate(Order order) => order.Lines.Sum(line => line.Quantity * line.UnitPrice);
}
public sealed class HasAtLeastOneLine : HasAtLeastOneLineRule
{
    public override RuleResult Check(Order order) =>
        order.Lines.Count > 0 ? RuleResult.Ok : RuleResult.Fail(Order.Fields.Lines, "An order needs at least one line.");
}
```

## What worked

### Q1 Untyped record API
- `Get<T>(field)`, `Children(name)`, `Set`, `FromJson`/`ToJson`. The record carries its `EntitySchema`, so every access is checked against the model.
- Writing both extensions untyped was easy; the cost is that `"quantity"`, `"unitPrice"`, `"lines"` are strings and the reader must know the YAML.
- Misspelt field (test `Misspelt_untyped_field_loads_fine_and_fails_only_when_called`): the assembly **loads without error**; an order with no lines returns 0 because the typo is never reached; an order with lines throws, real message:
  `Contract 'OrderTotal' failed: Entity 'OrderLine' has no field 'unitPrise'. Did you mean 'unitPrice'? Known: product, quantity, unitPrice.`
  (`ExtensionInvocationException` wrapping `UnknownFieldException`.) Other record errors are equally specific:
  `Order.number is string (String); it cannot be read as Int32.`, `Order.total is null; read it as Decimal? instead.`,
  `Entity 'Order' has no child collection 'line'. Did you mean 'lines'? Known: lines.`
- Strict JSON input: an unknown property is rejected before extension code runs (`Entity 'Order' has no field 'colour'.`).

### Q2 Source generator (the risky part)
- `ModelGenerator : IIncrementalGenerator` (netstandard2.0, Microsoft.CodeAnalysis.CSharp 4.14.0) filters `AdditionalTextsProvider` to `*.app.yaml`, parses with the **same** `shared/ModelYaml.cs` the runtime uses (linked source file, so generator and runtime cannot disagree on YAML), and emits per feature `Karu.Model.<Feature>`:
  - `readonly partial struct Order : IRecordView<Order>` over `Record`, with typed properties (`string Number`, `OrderStatus? Status`, `decimal? Total`, `IReadOnlyList<OrderLine> Lines`); required fields are non-nullable;
  - nested `Order.Fields` constants (`Order.Fields.Lines == "lines"`) so field errors are rename-safe too;
  - enums for enum fields; `OrdersContracts` name constants;
  - one abstract base per contract: `[KaruContract("OrderTotal")] abstract class OrderTotalCalculation : Calculation<Order, decimal>` and `HasAtLeastOneLineRule : Rule<Order>`.
  Because the base class fixes kind, input and output, **wrong kind / wrong input / wrong output are compile errors for typed extensions**; the load-time checks of Q4 only matter for untyped code.
- Consumer wiring (`Orders.Typed.csproj`):
  ```xml
  <ProjectReference Include="..\..\src\Karu.Sdk.Generator\Karu.Sdk.Generator.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  <AdditionalFiles Include="$(KaruModelRoot)\**\*.app.yaml" />
  ```
- **How the YAML parser dependency was bundled.** In the generator project: `PackageReference YamlDotNet 18.1.0` with `PrivateAssets="all" GeneratePathProperty="true"`, plus a target hooked into `GetTargetPathDependsOn` that adds `$(PKGYamlDotNet)\lib\netstandard2.0\YamlDotNet.dll` to `TargetPathWithTargetPlatformMoniker`. The consuming project then passes both DLLs to csc (checked in the `-v n` build log):
  ```
  /analyzer:/home/karthick/.nuget/packages/yamldotnet/18.1.0/lib/netstandard2.0/YamlDotNet.dll
  /analyzer:/mnt/d/Projects/Karu/karu/spikes/extensions/src/Karu.Sdk.Generator/bin/Debug/netstandard2.0/Karu.Sdk.Generator.dll
  ```
  YamlDotNet's netstandard2.0 build has no dependencies, so one extra DLL is enough. For the real NuGet SDK package, the equivalent is packing both DLLs into `analyzers/dotnet/cs/`.
- Without the bundling target (`-p:KaruSkipAnalyzerBundle=true -p:UseSharedCompilation=false`) the real result is a **warning** plus confusing downstream errors:
  ```
  CSC : warning CS8785: Generator 'ModelGenerator' failed to generate source. It will not contribute to the output and compilation errors may occur as a result. Exception was of type 'FileNotFoundException' with message 'Could not load file or assembly 'YamlDotNet, Version=18.0.0.0, Culture=neutral, PublicKeyToken=ec19458f3c15af5e'. The system cannot find the file specified.
  error CS0234: The type or namespace name 'Model' does not exist in the namespace 'Karu' (are you missing an assembly reference?)
  error CS0246: The type or namespace name 'OrderTotalCalculation' could not be found ...
  ```
- Invalid YAML is reported by the generator as diagnostic `KARU001` located in the `.app.yaml` file; bad references as `KARU002` (implemented, not separately tested).

### Q3 Rename experiment (`scripts/rename-experiment.sh`)
The script copies `model/` to `.rename-tmp/` (git-ignored, deleted on exit), applies the rename there, builds `Orders.Typed` with `-p:KaruModelRoot=<copy>`, then rebuilds against the real model and checks the YAML hash. The real model file is never edited. Real output (paths shortened by the script):

```
=== Field rename: OrderLine.quantity -> qty
extensions/Orders.Typed/OrdersExtensions.cs(10,38): error CS1061: 'OrderLine' does not contain a definition for 'Quantity' and no accessible extension method 'Quantity' accepting a first argument of type 'OrderLine' could be found (are you missing a using directive or an assembly reference?) [extensions/Orders.Typed/Orders.Typed.csproj]
--- exit code: 1
=== Field rename: OrderLine.unitPrice -> price
extensions/Orders.Typed/OrdersExtensions.cs(10,54): error CS1061: 'OrderLine' does not contain a definition for 'UnitPrice' and no accessible extension method 'UnitPrice' accepting a first argument of type 'OrderLine' could be found (are you missing a using directive or an assembly reference?) [extensions/Orders.Typed/Orders.Typed.csproj]
--- exit code: 1
=== Contract rename: OrderTotal -> OrderSum
extensions/Orders.Typed/OrdersExtensions.cs(7,34): error CS0246: The type or namespace name 'OrderTotalCalculation' could not be found (are you missing a using directive or an assembly reference?) [extensions/Orders.Typed/Orders.Typed.csproj]
--- exit code: 1
=== Restore: normal build against the real model
Build succeeded.
model YAML unchanged: aba5aca750db499c28acc2f8f78e4e37f3f355f0452db56118febd5cece0463b  model/features/orders/orders.app.yaml
=== Generated files on disk (expect none):
(none)
```

- The errors point at the extension line, not at the YAML; the message names the generated type (`OrderLine`) and the missing property, which is clear enough to act on.
- Incremental builds pick up YAML edits: `AdditionalFiles` are `CoreCompile` inputs, so no `--no-incremental` was needed.
- Nothing generated is on disk: generated source exists only inside the compilation unless `EmitCompilerGeneratedFiles=true` is set. `git status --porcelain --untracked-files=all spikes/extensions` lists only hand-written files; test `No_generated_source_file_exists_anywhere_in_the_spike` checks for `*Model*.g.cs`. (The only `*.g.cs` files are the SDK's own `GlobalUsings.g.cs` under the ignored `obj/`.)
- Untyped contrast: `Orders.Untyped` does not consume the YAML at build time, so it still builds after any rename; a field rename shows up at call time (Q1), and a contract rename at load time (`... implements contract 'OrderTotl', which the model does not declare.` / `Contract '...' has no implementation`).

### Q4 Loader
- `ExtensionLoader.Load(model, dll)` creates a collectible `AssemblyLoadContext`, loads the DLL **from bytes** (DLL and PDB read into memory, so the file is not locked), shares `Karu.Sdk` with the Default context (so `IExtension`/`Record` have one type identity), resolves other dependencies with `AssemblyDependencyResolver`, finds every non-abstract `IExtension` type, reads `[KaruContract]` (inherited from generated bases), creates instances and checks them against the model. All problems go into one `ExtensionLoadException`. Real messages asserted by tests:
  - no implementation: `Contract 'HasAtLeastOneLine' (rule) has no implementation in MissingImpl.`
  - wrong kind: `R implements contract 'HasAtLeastOneLine' as a calculation, but the model declares it as a rule.`
  - wrong output: `C returns Double, but contract 'OrderTotal' declares output 'decimal' (Decimal).`
  - plus: unknown contract, duplicate implementation, missing attribute, and typed input-entity mismatch (implemented; only the first two of these have dedicated tests).
- Failure fixtures are compiled at test time with Roslyn (`Spike.Compile`) rather than as extra projects.

### Q5 One invoker
`IExtensionInvoker.InvokeAsync(string contract, JsonElement input, CancellationToken)` returns `InvocationResult { contract, kind, value?, valid?, errors[] }`. Calculations fill `value` (JSON, serialised with the contract's output type); rules fill `valid` and `errors` of `FieldError(field, message)`. The invoker checks that every error field names a member of the input entity (or is null for an entity-level error), so the UI can place it; an unknown field is a contract violation (test `Rule_error_on_a_field_the_entity_does_not_have_is_rejected`). The same 12 theory cases pass for untyped and typed.

### Q6 JSON and the out-of-process exit path
- Round-trip test: input JSON -> Record -> JSON -> Record gives an identical result; `InvocationResult` -> JSON -> `InvocationResult` -> JSON is byte-identical, for every contract and case.
- Decimals: input is read with `JsonElement.GetDecimal()` (parses the JSON text, no double), output is written by System.Text.Json as exact text. Test total `3703703670370390.32` (not representable as double) arrives as raw JSON `3703703670370390.32`.
- `OutOfProcessInvoker` starts `dotnet Karu.ExtensionHost.dll <modelRoot> <extension.dll>`; the host prints a `ready` line (or the load errors), then answers one JSON line per request. The host reuses `InProcessInvoker`, and the **same extension DLLs, unchanged**, run there. Test `Same_results_out_of_process` (both projects) asserts the out-of-process JSON equals the in-process JSON; `Load_failure_surfaces_out_of_process_too` shows load errors cross the boundary as the same `ExtensionLoadException`.

### Q7 Timing (real numbers)
`TimingTests` warms up, then times `OrderTotal` (2-line order) through each invoker. Each in-process call includes JSON -> Record conversion and result serialisation. Runs on this WSL2 machine (22 logical CPUs), Debug build:

| Run | Project | 10,000 in-process | per call | 1,000 out-of-process | per call | host start | ratio |
| --- | --- | --- | --- | --- | --- | --- | --- |
| full suite (parallel) | Typed | 59.7 ms | 5.97 µs | 183.5 ms | 183.5 µs | 203 ms | 31x |
| full suite (parallel) | Untyped | 59.5 ms | 5.95 µs | 182.3 ms | 182.3 µs | 179 ms | 31x |
| filtered 1 | Typed | 46.6 ms | 4.66 µs | 148.2 ms | 148.2 µs | 155 ms | 32x |
| filtered 1 | Untyped | 40.5 ms | 4.05 µs | 143.8 ms | 143.8 µs | 139 ms | 36x |
| filtered 2 | Typed | 47.0 ms | 4.70 µs | 170.4 ms | 170.4 µs | 156 ms | 36x |
| filtered 2 | Untyped | 45.7 ms | 4.57 µs | 168.1 ms | 168.1 µs | 148 ms | 37x |
| filtered 3 | Typed | 49.9 ms | 4.99 µs | 168.3 ms | 168.3 µs | 159 ms | 34x |
| filtered 3 | Untyped | 55.8 ms | 5.58 µs | 151.5 ms | 151.5 µs | 147 ms | 27x |

Typed vs untyped makes no measurable difference. Out of process costs about 30-37x more per call (one pipe round trip, sequential), which is still sub-millisecond; host start is ~150 ms.

### Q8 Unload / reload
- `Rebuilt_assembly_at_the_same_path_reloads_and_the_old_one_is_collected`: compile v1 to a path, load, invoke (total = T), unload; **overwrite the same DLL path** with v2 (doubles the total), load, invoke (2T), unload; both `WeakReference`s to the load contexts are collected after `GC.Collect`. The second load-validate-call-unload cycle (after the "rebuild") took 1.6 ms (printed by the test); the whole test takes about 1 s, mostly the two Roslyn compilations.
- `Real_extension_assemblies_unload`: the built `Orders.Untyped.dll` and `Orders.Typed.dll` load, run and are collected after unload.
- Loading from bytes is what allows overwriting the file while loaded; `LoadFromAssemblyPath` would lock the file on Windows.

## What didn't work / limits
- Nothing in scope failed. Limits of what was proven:
  - Hot reload was proven with an in-test Roslyn "rebuild" to the same path, not with `dotnet build` while a long-running host watched the folder. A file watcher, debounce and swapping the `ExtensionSet` under live requests were not built.
  - Unload works here because nothing outside the ALC keeps a reference to extension types. Real hazards not tested: extension types cached by System.Text.Json (if a contract ever outputs an extension-defined type), static event subscriptions, timers or threads started by extensions, and `Karu.Sdk` caches keyed by `Type`.
  - Untyped field names cannot be checked at load: the loader only sees types, not the string literals inside method bodies. A Roslyn analyzer on `Get<T>("...")` literals (using the same AdditionalFiles) could make them build errors, but that is close to the cost of the generator itself.
  - Generator emits refs as `string` keys and supports only `decimal`/`int`/`string`/`bool` calculation outputs; cross-feature children and qualified `Feature.Element` names in contracts were not exercised.
  - IDE (VS / C# Dev Kit) experience with the generator was not tested; only command-line builds.
  - The out-of-process invoker is deliberately minimal: one request at a time, no restart or timeout, and it relies on the host keeping stdout clean (the host redirects `Console.Out` to stderr so an extension's `Console.WriteLine` cannot corrupt the protocol).

## Surprises
1. **The compiler server can hide a missing analyzer dependency.** With the bundling target switched off, the first build *succeeded* while the shared compiler server (VBCSCompiler) was still running from earlier builds that had loaded YamlDotNet. Only after `dotnet build-server shutdown` and `-p:UseSharedCompilation=false` did it fail with CS8785. A packaging mistake could pass on a developer machine and fail in CI: CI for the SDK package should build consumers with `UseSharedCompilation=false`.
2. **A generator crash is only a warning** (CS8785); the build then fails with unrelated-looking CS0234/CS0246 errors. The SDK docs should say "if you see CS8785, the generator could not load".
3. **`Record` collides with `Xunit.Record`** (xunit 2 has a static class `Record`): CS0104 in every test file that imports both namespaces. Extension authors will hit this in their unit tests; consider a less common name (`EntityRecord`, `ModelRecord`) for the SDK type.
4. The sample `orders.app.yaml` has no price anywhere (`OrderLine` has `product` and `quantity` only; the price would come from `Catalogue.Product`, which is in another feature). Added `unitPrice: { type: decimal, required: true }` to `OrderLine` in the spike's copy so `OrderTotal` has something to sum. This hints that calculations will need data from referenced entities, which the record API does not cover yet.
5. Generated contract base classes (`OrderTotalCalculation`) turned out more useful than the typed entity wrappers alone: they move contract name, kind, input and output checks from load time to compile time.
6. The generator's YamlDotNet must stay at a version compatible with any other analyzer in the same compilation that also ships YamlDotNet (analyzers share load contexts per directory in some hosts); not hit here, but a risk for a public SDK.
7. In-process cost (~5 µs per call) is dominated by JSON -> Record conversion, not by the extension. A runtime that already holds a `Record` would call extensions directly and pay less; the JSON boundary is cheap enough to keep on every call anyway.

## ADR impact

- **ADR-0004 (untyped record API first, typed generator in Phase 3): AMEND.** The decision holds, but the spike shows the generator is small (~200 lines plus a 130-line YAML reader shared with the runtime) and low-risk, so "Phase 3" is no longer forced by cost. Proposed changes:
  - Decision outcome: *"Untyped record API first; the typed layer is a Roslyn incremental source generator reading `*.app.yaml` as AdditionalFiles. It emits typed views over the record and one abstract base class per contract, so contract name, kind, input and output are checked by the compiler. Proven in the Phase 0 spike; schedule it as soon as extension authors need it (no later than Phase 3)."*
  - Add to Consequences: *"Bad, because the generator must ship its YAML parser (YamlDotNet) next to it in `analyzers/dotnet/cs`; a missing dependency surfaces only as warning CS8785 and is hidden by the compiler server, so CI builds SDK consumers with `UseSharedCompilation=false`."* and *"Bad, because until the typed layer is used, a misspelt field name fails only at call time and only on the code path that reads it."*
  - Add: *"Generator and runtime share one model reader (one source file), so they cannot disagree about YAML."*
- **ADR-0005 (in-process behind one invoker, JSON-serialisable contracts): KEEP, with one clarifying addition.** One invoker served both kinds; the out-of-process path ran the same DLLs unchanged at ~150-185 µs per call vs ~5 µs in-process. Proposed addition to More Information: *"Invoker shape: `InvokeAsync(contract, JsonElement input) -> InvocationResult { value | valid + errors[{field, message}] }`. Decimals travel as JSON numbers read with `GetDecimal()`, never through double. A future non-.NET host must also avoid binary floating point for decimals (for example JavaScript `Number`); the wire protocol may need decimals as strings. Spike: spikes/extensions/FINDINGS.md."*
- **ADR-0010 (hot reload in development): AMEND (add the extension mechanism).** Proposed addition to Decision outcome: *"In development, extension assemblies are loaded from bytes into a collectible AssemblyLoadContext per extension project, with Karu.Sdk shared from the default context. Reload is: validate the rebuilt assembly in a new context, swap, then unload the old one. Extensions must not leave their types in process-wide caches (static events, timers, serializer caches), or the old context cannot be collected."* The production half (restart) is unaffected.
- **ADR-0014 (.NET 10 LTS): KEEP.** Everything ran on net10.0 (SDK 10.0.403, runtime 10.0.14): static abstract interface members (`IRecordView<T>`), collectible ALCs and load-from-stream all worked. The one constraint, generators targeting netstandard2.0 built against Microsoft.CodeAnalysis 4.14.0 and running inside the SDK's 5.9 compiler, caused no issue. Optional note: *"Source generators and analyzers target netstandard2.0 regardless of the runtime target."*

## Packages (all open source, no paid tier; licences checked on nuget.org nuspec)

| Package | Version | Licence | Used in |
| --- | --- | --- | --- |
| Microsoft.CodeAnalysis.CSharp | 4.14.0 | MIT | generator (PrivateAssets), tests (fixture compilation) |
| Microsoft.CodeAnalysis.Analyzers | 4.14.0 (3.11.0 transitively in tests) | MIT | generator |
| YamlDotNet | 18.1.0 (assembly version 18.0.0.0) | MIT | generator (bundled as analyzer), runtime |
| xunit | 2.9.3 | Apache-2.0 | tests |
| xunit.runner.visualstudio | 3.1.5 | Apache-2.0 | tests |
| Microsoft.NET.Test.Sdk | 18.11.0 | MIT | tests |
| transitive: Microsoft.CodeAnalysis.Common 4.14.0, Microsoft.CodeCoverage / Microsoft.TestPlatform.ObjectModel / Microsoft.TestPlatform.TestHost 18.11.0 | | MIT | |
| transitive: xunit.assert / xunit.core / xunit.extensibility.* 2.9.3, xunit.analyzers 1.18.0, xunit.abstractions 2.0.3 | | Apache-2.0 (abstractions: licence URL to xunit's Apache-2.0 licence.txt) | |

No FluentAssertions.

## How to reproduce

```bash
cd spikes/extensions
export PATH=$HOME/.dotnet:$PATH            # .NET SDK 10.0.403
dotnet build                               # builds Karu.Extensions.Spike.slnx (7 projects)
dotnet test                                # 31 tests
bash scripts/rename-experiment.sh          # question 3; leaves model/ untouched (prints its hash)
dotnet test --no-build --filter "FullyQualifiedName~TimingTests" --logger "console;verbosity=detailed" | grep TIMING   # question 7
# Generator dependency failure mode (question 2):
dotnet build-server shutdown
dotnet build extensions/Orders.Typed/Orders.Typed.csproj --no-incremental -p:KaruSkipAnalyzerBundle=true -p:UseSharedCompilation=false
dotnet build extensions/Orders.Typed/Orders.Typed.csproj --no-incremental   # restore
# See the generated source (written to a git-ignored temp folder, then delete it):
dotnet build extensions/Orders.Typed/Orders.Typed.csproj --no-incremental -p:EmitCompilerGeneratedFiles=true -p:CompilerGeneratedFilesOutputPath=$PWD/.rename-tmp/gen
```

Final run (from `spikes/extensions`):

```
$ rm -rf */*/bin */*/obj && dotnet build
Build succeeded.
    0 Warning(s)
    0 Error(s)
Time Elapsed 00:00:04.25            (exit 0)

$ dotnet test
Passed!  - Failed:     0, Passed:    31, Skipped:     0, Total:    31, Duration: 2 s - Karu.Extensions.Tests.dll (net10.0)   (exit 0)
```
