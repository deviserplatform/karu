---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Run extension code in-process behind one invoker interface

## Context and Problem Statement

C# extension libraries implement contracts declared in YAML. They can be loaded into the runtime process or hosted out of process. Future languages (Node, Python, Java) should be able to talk to the core over a wire protocol, Playwright-style.

## Decision Drivers

* MVP code is trusted, internal and C#-only
* Performance and simple debugging
* Keep the path open for out-of-process hosts and other languages

## Considered Options

* In-process, behind one invoker interface with JSON-serialisable contracts
* Out-of-process hosting

## Decision Outcome

Chosen option: "In-process, behind one invoker interface with JSON-serialisable contracts". Trusted C# code runs fastest and debugs simplest in one process. All calls go through one invoker interface and contract inputs/outputs are JSON-serialisable from day one, so an out-of-process host slots in later.

### Consequences

* Good, because fastest execution and simplest debugging
* Good, because no serialisation or process-lifecycle work in MVP
* Bad, because no isolation: a faulty extension can affect the runtime process
* Bad, because contracts must stay JSON-serialisable even though MVP does not need it

## Pros and Cons of the Options

### In-process, behind one invoker interface with JSON-serialisable contracts

* Good, because it is fast and simple to debug
* Bad, because it offers no isolation

### Out-of-process hosting

* Good, because it isolates extensions and is the path future languages use
* Bad, because serialisation, process lifecycle and cross-process debugging cost effort before anyone needs isolation

## More Information

* Source: design plan decision D5, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* Revisit when open-sourcing or adding a second extension language.
* Invoker shape: `InvokeAsync(contract, JsonElement input) -> InvocationResult { value | valid + errors[{field, message}] }`. Decimals travel as JSON numbers read with `GetDecimal()`, never through double. A future non-.NET host must also avoid binary floating point for decimals (for example JavaScript `Number`); the wire protocol may need decimals as strings.
* The spike ran the same extension DLLs out of process, unchanged, at about 150 to 185 µs per call against about 5 µs in-process.
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/extensions/FINDINGS.md](../../spikes/extensions/FINDINGS.md).
