---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Untyped record API first, typed C# from a Roslyn source generator in Phase 3

## Context and Problem Statement

Extension code (calculations, rules, handlers) needs to read and write model data, but entities exist only as YAML, not as C# classes. Req 5 rejects maintaining generated or duplicated source code.

## Decision Drivers

* Req 5: no committed generated source; no duplicated model
* A renamed YAML field should break the extension build, not production
* Ship something simple first

## Considered Options

* Untyped record API (`order.Get<decimal>("total")`)
* Typed C# generated from the model for extension projects only, never committed (Roslyn source generator)
* Hand-written types the runtime maps by name and checks at load

## Decision Outcome

Chosen option: "Untyped record API first, typed C# from a Roslyn source generator on top in Phase 3". The untyped API is the runtime's own representation and ships first. The generator produces types at build time; they live only in the compiler, never in Git, so Req 5 holds.

The typed layer is a Roslyn incremental source generator reading `*.app.yaml` as AdditionalFiles. It emits typed views over the record and one abstract base class per contract, so contract name, kind, input and output are checked by the compiler. The Phase 0 spike proved it (about 200 lines plus a 130-line YAML reader shared with the runtime), so it is scheduled as soon as extension authors need it, no later than Phase 3. Generator and runtime share one model reader (one source file), so they cannot disagree about YAML.

### Consequences

* Good, because after Phase 3 a renamed YAML field breaks the extension build, not production
* Good, because no generated code in Git
* Bad, because untyped field names remain strings and are not checked by the compiler; opted-in typed extensions receive compiler checking
* Bad, because a source generator must be built and maintained
* Bad, because the generator must ship its YAML parser (YamlDotNet) next to it in `analyzers/dotnet/cs`; a missing dependency surfaces only as warning CS8785 and is hidden by the compiler server, so CI builds SDK consumers with `UseSharedCompilation=false`
* Bad, because until the typed layer is used, a misspelt field name fails only at call time and only on the code path that reads it

## Pros and Cons of the Options

### Untyped record API (`order.Get<decimal>("total")`)

* Good, because it is the runtime's own representation and is simplest
* Bad, because field names are not compile-time checked

### Typed C# generated from the model for extension projects only, never committed (Roslyn source generator)

* Good, because renames fail at build time
* Good, because nothing is committed
* Bad, because it costs a generator

### Hand-written types the runtime maps by name and checks at load

* Bad, because they duplicate the model and drift, the source-code upkeep Req 5 rejects

## More Information

* Source: design plan decision D4, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* Phase 0 spike: one calculation and one rule built each way (D4, D5): [spikes/extensions/FINDINGS.md](../../spikes/extensions/FINDINGS.md).
* Amended 2026-10-29 with the Phase 0 spike findings: decision outcome, consequences (generator cost and dependency bundling).
* Amended 2026-11-02: the untyped record API is built in change add-extension-sdk (`src/Karu.Extensions.Sdk`). The SDK type is named `EntityRecord`, not `Record`, because `Record` collides with `Xunit.Record` (spike surprise 3) and with `Karu.Data.Records.Record`. It keeps `Get<T>`, `IsNull`, `Ref` and `Id`, with did-you-mean errors for misspelt fields. At that point the typed source generator remained future work; the later implementation note records its completion.
* Implementation note (add-typed-records): the optional `Karu.Extensions.Generator` now supplies compiler-only typed entity/command/event views and attributed abstract contract bases from explicitly supplied application AdditionalFiles. The backoffice sample opts in for its four extension kinds. Generated code remains build output only; the SDK stays dependency-free, the untyped API remains supported, and runtime invocation/result/wire behavior is unchanged.
