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

### Consequences

* Good, because after Phase 3 a renamed YAML field breaks the extension build, not production
* Good, because no generated code in Git
* Bad, because until Phase 3, field names in extension code are strings and are not checked by the compiler
* Bad, because a source generator must be built and maintained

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
* Phase 0 spike: one calculation and one rule built each way (D4, D5).
