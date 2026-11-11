---
status: accepted
date: 2026-10-29
decision-makers: Karthick
---

# Implicit create, update and delete; transitions on commands; conditions enforced on the server

## Context and Problem Statement

Writing the pilot's full model (docs/design/pilot-model) raised four linked questions about commands:

1. Must every create, update and delete be declared as a command?
2. Do they emit domain events?
3. Who binds a state change to a command: the command or the state machine?
4. How are "can this command run now" and "can this record be edited now" expressed and enforced, so that a plain update cannot skip the state machine?

## Decision Drivers

* Convention first (design principle 4): simple entities need no YAML for standard operations
* Rules, handlers and events must still be attachable where needed
* The state machine must not be bypassable
* One condition grammar (ADR-0002), no scripts
* A condition that only the browser enforces is not a rule

## Considered Options

* Standard commands implicit, with an optional explicit form
* Every create, update and delete declared as a command
* Generic CRUD only, with no attachment point for rules or events
* Transition declared on the command, versus bound in the state machine
* Conditions enforced on the server, versus enforced only by the UI

## Decision Outcome

Chosen options: implicit standard commands with an optional explicit form; transitions declared on commands; conditions enforced on the server.

**Standard commands.** Create, update and delete exist for every entity and use the entity's `permissions` entries `create`, `update` and `delete`. A feature may declare an explicit command with `kind: create | update | delete` to attach `rules`, `handler`, `emits` or `availableWhen`; it keeps the same permission entries. Without it, the built-in command applies. Delete is a soft delete (ADR-0022).

**Events.** Create, update and delete emit an event only when the command lists it in `emits`. The audit trail records every change regardless (ADR-0018).

**State.** A field with a state machine changes only through a command that declares `transition: { from, to }` (`from` may be a list). The state machine lists the allowed moves only (`Draft: [Submitted, Cancelled]`). The validator checks that every command transition is an allowed move and that every allowed move has at least one command. A plain update cannot change a state field, and a new record starts at the field's `default`. If an entity has more than one state machine, the command adds `field:`.

**Conditions.** `availableWhen` (is this command allowed now) and `readonlyWhen` (is this entity, child collection or field editable now) take ADR-0002 conditions and are enforced on the server. The UI only reflects them. The UI model keeps presentation conditions only (`visibleWhen`, ADR-0024).

### Consequences

* Good, because simple entities (Brand, Category) need no command YAML
* Good, because the state machine cannot be bypassed by a plain update
* Good, because one declaration of a rule is enforced on the server and shown in the UI, so the two cannot drift apart
* Good, because transitions read next to the command's rules, input and events, and the validator can find unreachable or command-less states
* Bad, because the validator must cross-check commands and state machines in both directions
* Bad, because the built-in create, update and delete must be documented, since they are not visible in the YAML
* Bad, because a developer who wants behaviour on a standard operation must know to declare the explicit form

## Pros and Cons of the Options

### Standard commands implicit, with an optional explicit form

* Good, because YAML stays small and behaviour can still be attached
* Bad, because part of the model is implied

### Every create, update and delete declared as a command

* Good, because the whole model is visible in YAML
* Bad, because three declarations per entity are pure boilerplate

### Generic CRUD only, with no attachment point

* Good, because simplest
* Bad, because "check the customer is active when creating an order" has nowhere to go

### Transition declared on the command

* Good, because a command's rules, input, events and transition read together; matches the plan's original sketch
* Bad, because the allowed moves appear in two places, which the validator cross-checks

### Transition bound in the state machine

* Good, because all transitions are readable in one place
* Bad, because a command's behaviour is split between two blocks

### Conditions enforced on the server

* Good, because a rule holds for every client
* Bad, because the UI needs the server's answer per record (the renderer spike showed per-record flags work)

### Conditions enforced only by the UI

* Good, because simple
* Bad, because any other client can bypass them, so each rule is written twice

## More Information

* Source: pilot-model review on 2026-10-29, design plan decision D23, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 2.
* Related: ADR-0002 (condition grammar), ADR-0006, ADR-0009, ADR-0018, ADR-0022, ADR-0024.
* Settled: the fixed value tokens in `sets` (`$input.<name>`, `$now`, `$user`), which the pilot model uses (pilot-model README question 5). `sets` takes exactly these three tokens; any other value is a load error.
* Amended 2026-11-01 with change add-commands-and-state-machines: the `sets` tokens open point is settled as above, and the decision is built (implicit and explicit standard commands, transitions on commands, `availableWhen` and `readonlyWhen` enforced on the server).
* Amended 2026-11-02 with change add-handlers-and-events: `handler` and `emits` are built on custom commands and on the explicit `kind: create | update | delete` forms. A handler runs after the command's and the entity's rules and returns changes to the record (a delete handler may only accept or refuse); events fire only when listed in `emits`, and implicit create, update and delete never emit. Subscribers run in the command's transaction ([ADR-0028](0028-same-transaction-event-subscribers.md)).
* Amended 2026-11-11 with change add-conditions-audit-row-filter: conditions on fields are built: `requiredWhen` (required when the condition holds, 422 `required` otherwise) and field-level `readonlyWhen` (a PUT that changes the field is refused 409 `notAvailable`; the stored value, or leaving the field out, saves and keeps it), both enforced on the server and reflected per record by the UI. After a command's `sets`, transition and handler changes `requiredWhen` is checked on the record as it would be stored; commands, create and delete ignore field `readonlyWhen`. The sample uses `Customer.taxNumber` (`requiredWhen: { segment: Business }`, migration 0005) and `Product.price` (`readonlyWhen: { status: Active }`).
* Reference point: platforms such as ServiceNow keep a browser-side UI policy and a separate server-side data policy for the same rule; this decision keeps one.
