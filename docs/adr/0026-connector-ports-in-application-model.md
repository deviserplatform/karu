---
status: accepted
date: 2026-10-29
decision-makers: Karthick
---

# Connector contracts are declared in the application model; the infrastructure model binds adapters

## Context and Problem Statement

A command handler sometimes has to call an outside service: a carrier creates a shipment, a payment gateway issues a refund. The design plan's extension table put connector contracts in the infrastructure model, but design principle 2 says the application model references nothing in the infrastructure model, and the handler (application model) must name the service it calls. Where is the contract declared?

## Decision Drivers

* Principle 2: the application model never references the infrastructure model
* Principle 3: contracts in YAML, implementations in C#
* A BA reading a feature must see which outside services its commands use
* Adapters must be swappable (real, fake for development, fake for tests) without touching the application model

## Considered Options

* Declare the contract (a named port with its operations) in the application model; bind an adapter in the infrastructure model
* Declare the contract in the infrastructure model, and let handlers reference it
* No declared contract: handlers call adapters through untyped code

## Decision Outcome

Chosen option: "Declare the contract in the application model; bind an adapter in the infrastructure model".

* A feature declares a port: `ports: { PaymentGateway: { kind: connector, operations: { Refund: { input: {...}, output: {...} } } } }`. Inputs and outputs are JSON-serialisable (ADR-0005). The port belongs to the feature that uses it and is referenced as `Feature.Port` from elsewhere (ADR-0015).
* A handler contract lists the ports it uses: `uses: [PaymentGateway]`. The validator checks that the names exist.
* `infra/connectors.yaml` binds each port to an adapter, a C# class that implements the port's operations, with its settings (`{ setting: Name }` or `{ secret: Name }`). The validator checks that every used port is bound and that the adapter implements every operation with matching types.
* A handler obtains the port's client from the extension SDK by name; it never sees the adapter class.
* The infrastructure model may name only ports. It never declares a contract of its own for connectors.
* Contracts for infrastructure-only concerns stay in the infrastructure model: the identity adapter and scheduled jobs. Data providers (non-SQL sources) are expected to follow this decision because queries use them; confirm when the first one is built.

### Consequences

* Good, because the layer rule holds: application model to infrastructure model references run only through named ports
* Good, because a feature file shows every outside service its commands depend on
* Good, because real, fake and test adapters are interchangeable by changing one binding
* Good, because the same contract is the exit path for out-of-process adapters and other languages (ADR-0005)
* Bad, because a port declaration is extra YAML in the feature, even when only one adapter exists
* Bad, because the validator must check adapter classes against port contracts at load, which needs extension discovery to be in place

## Pros and Cons of the Options

### Declare the contract in the application model; bind an adapter in the infrastructure model

* Good, because layers stay separate and dependencies are visible
* Bad, because of the extra declaration

### Declare the contract in the infrastructure model, and let handlers reference it

* Good, because everything about connectors is in one place
* Bad, because the application model would reference the infrastructure model, which principle 2 forbids

### No declared contract

* Good, because least YAML
* Bad, because nothing is checked at load, and the model hides what its handlers depend on (principle 7)

## More Information

* Source: pilot-model review on 2026-10-29, design plan decision D26, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 3.
* Related: ADR-0005 (invoker and JSON-serialisable contracts), ADR-0015 (qualified names), ADR-0021 (database access is a different, built-in port), ADR-0027 (notification channels are a platform-owned port).
* Amends the extension table in the design plan, which listed external API connectors under the infrastructure model.
* Open: the settings syntax `{ setting: Name }` and `{ secret: Name }` (pilot-model README question 11).
