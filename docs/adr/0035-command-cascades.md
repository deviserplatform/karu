---
status: rejected
date: 2026-11-27
decision-makers: Karthick
---

# Command cascades in YAML

## Context and Problem Statement

The vocabulary plan's change 6 (add-command-cascades) proposed that a command may run other commands after it, in the same transaction:
- `then: [{ run: ReleaseReservation, forEach: HeldReservations, params: { orderId: $id } }]` on a custom command;
- `then: [{ run: Catalogue.ReleaseStock, on: stock, input: { quantity: $record.quantity } }]` on the command it runs.

The aim was to delete the ecommerce sample's `ReservationHandler` and its three subclasses (`ConsumeReservations`, `ReleaseReservations`, `ExpireReservations`), about 25 lines of C# behind `ConfirmOrder`, `CancelOrder` and `ExpireOrder`. `forEach` is a loop, so the change would have amended design principle 1 ("anything with a loop, a branch or an algorithm is a named C# extension").

Should command chaining be written in YAML?

## Decision Drivers

* Configuration in YAML, logic in code (design principle 1)
* A command's effects should be readable in one place, testable and debuggable
* One way to chain commands, not three
* The evidence from real models

## Considered Options

* Command cascades in YAML (`then:` with `run`, `on`, `forEach` and value bindings)
* Keep chaining in C# handlers, and make handlers cheaper with typed handler data (change 7, add-typed-handler-data)

## Decision Outcome

Chosen option: "Keep chaining in C# handlers". Command cascades are rejected, and change 6 is dropped from the vocabulary plan. Design principle 1 is unchanged.

### Consequences

* Good, because the model keeps one rule: loops and branches are C#, and no binding language (`$id`, `$record.quantity`) enters the YAML.
* Good, because a command's effects stay in one handler method, with unit tests and a debugger, instead of a chain of `then:` blocks up to five levels deep.
* Good, because handlers (`HandlerData.Run`) and same-transaction event subscribers (ADR-0028) remain the only two ways to chain work.
* Bad, because the sample keeps `ReservationHandler`. Change 7 makes it shorter and type-checked (typed commands and queries instead of strings and hand-built values).

## Pros and Cons of the Options

### Command cascades in YAML

* Good, because the stock and reservation wiring of an order is visible in the model.
* Bad, because the handler is not only wiring. The expiry check compares a field with the current time, which conditions cannot do. The replacement step ("if the order replaces another") is a branch. Either C# stays, or the grammar grows a clock and conditional cascades.
* Bad, because value bindings are an expression language in disguise (ADR-0002), and nested cascades hide the control flow.
* Bad, because it needs new rules for order, partial failure, depth limits and target checks, and adds a third way to chain commands.
* Bad, because the evidence is one handler family in one sample.

### Keep chaining in C# handlers, with typed handler data

* Good, because it adds nothing to the YAML, and the generator checks command and query names and values at compile time.
* Bad, because a developer still writes the handler.

## More Information

* Same reasoning as ADR-0037, which kept rules in C# and deferred field comparisons: grow the model only for configuration, and make small C# cheaper instead.
* Related: [ADR-0002](0002-structured-conditions.md), [ADR-0028](0028-same-transaction-event-subscribers.md), [ADR-0037](0037-row-filters-in-yaml.md).
