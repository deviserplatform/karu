# Spike: extensions

## Goal

Build one calculation (OrderTotal) and one rule (HasAtLeastOneLine) both ways the ADRs
describe, untyped record API and source-generated typed C#, and run them in-process
behind one invoker interface whose inputs and outputs are JSON-serialisable.

## ADRs tested

- ADR-0004 Untyped record API first, typed C# from a Roslyn source generator later (primary)
- ADR-0005 In-process extensions behind one invoker interface, JSON-serialisable contracts (primary)
- ADR-0010 Hot reload in development (secondary: can extension assemblies be reloaded?)
- ADR-0014 .NET 10 (generator and AssemblyLoadContext on net10.0)

## Questions to answer

1. Untyped: is a record API such as `order.Get<decimal>("total")` and
   `order.Children("lines")` pleasant enough to write OrderTotal and HasAtLeastOneLine, and
   what happens on a misspelt field name (error message, when it fires)?
2. Typed: can a Roslyn incremental source generator read `*.app.yaml` passed as
   AdditionalFiles and emit typed wrappers (`Order`, `OrderLine`) over the untyped record, so
   the same two extensions compile against typed properties? Main risk: the generator needs
   a YAML parser, and analyzer dependencies must be bundled. Record exactly how that was solved.
3. Does renaming a field in the YAML break the typed extension's build with a clear error,
   and does nothing generated end up on disk under source control?
4. Can the runtime load an extension assembly into an AssemblyLoadContext, discover
   implementations by contract name, and fail at load (not at call) for: a contract with no
   implementation, an implementation of the wrong kind, a wrong output type?
5. Does one invoker interface (e.g. `IExtensionInvoker.InvokeAsync(contract, JsonElement)`)
   serve both calculation and rule, with rule failures mapped to field errors?
6. JSON-serialisability: round-trip every input and output through System.Text.Json and
   prove a second, out-of-process invoker (child process over stdin/stdout JSON) can call the
   same extension without changing contract or extension code. Keep this minimal; it exists
   only to prove ADR-0005's exit path.
7. Cost: rough timing of 10,000 in-process calls vs 1,000 out-of-process calls.
8. Can the extension assembly be unloaded and reloaded (collectible ALC) after a rebuild, as
   hot reload in development needs?

## Scope

In: a small runtime-side library (record type, contract registry, invoker, loader), an SDK
library (interfaces and attributes), two extension projects (untyped, typed), the source
generator project, an orders.app.yaml with the two contracts copied into the spike, and a
test project.

Out: the YAML validator, database, HTTP, event handlers, data providers.

## Setup and allowed dependencies

This brief allows, inside this spike only: Microsoft.CodeAnalysis.CSharp and
Microsoft.CodeAnalysis.Analyzers (generator), YamlDotNet (generator and runtime), xunit + test
SDK. Verify licences. No FluentAssertions v8+.

## Done means

- `dotnet build` and `dotnet test` in spikes/extensions are green.
- Both versions of OrderTotal and HasAtLeastOneLine pass the same tests through the invoker,
  in-process; at least one test also passes through the out-of-process invoker.
- A scripted or documented rename experiment shows the typed build failing; the error text is
  pasted into FINDINGS.md.
- Each load-time failure in question 4 has a test.
- FINDINGS.md written (format below).

## Time box

4 hours of wall-clock work; the source generator is the riskiest part, so do question 2 first.
If the generator is not working after 2 hours, stop it, record why and finish the rest.

## Rules

- Work only inside spikes/extensions/. Add a local .gitignore for bin/ and obj/.
- Never edit openspec/, docs/ or anything outside this folder. Do not commit.
- Throwaway code: hard-code freely.

## FINDINGS.md format

Verdict (VALIDATED / PARTIAL / INVALIDATED) per question; What worked; What didn't;
Surprises; ADR impact (for each ADR above: keep, amend or supersede, with the reason and
proposed wording); How to reproduce (exact commands, versions of SDK and packages).
