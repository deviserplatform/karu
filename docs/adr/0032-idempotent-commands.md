---
status: accepted
date: 2026-11-26
decision-makers: Karthick
---

# Idempotent commands with a platform request table

## Context and Problem Statement

Clients retry commands when an answer is lost. For checkout, payment or replacement, a second run creates a second order, charges twice or opens a second replacement. Handlers guard themselves today: they store a key in a business field, look it up first and skip their own state checks on a replay. The ecommerce sample repeats this in three handlers. Should the platform make a command safe to repeat?

## Decision Drivers

* A retry must never run business logic twice
* The check must come before availability, so a replay still succeeds after the state has moved on
* No business fields only for deduplication
* Same transaction as the command, so a rollback leaves no trace

## Considered Options

* `idempotent: <input>` on a command, with a platform request table
* An `Idempotency-Key` HTTP header handled by the API layer
* Keep the pattern in handlers

## Decision Outcome

Chosen option: "`idempotent: <input>` on a command, with a platform request table".
- The key is an ordinary required string input, so it is visible in the model, the UI and scenarios.
- The platform stores a successful run in `karu_command_request`, in the command's transaction.
- A replay with the same key, caller and other input answers with the current record and runs nothing. The same key with other input, or from another caller, is 409 `requestKeyReused`. A failed run stores nothing.

Built in change add-idempotent-commands.

### Consequences

* Good, because handlers keep only business logic, and the replay works the same for every command.
* Good, because scenario tests can show a replay (`count`).
* Bad, because the table grows with every idempotent run until a retention purge exists.
* Bad, because replay handling needs the runtime platform context. Standalone services run idempotent commands without it, as they run without an audit trail.

## Pros and Cons of the Options

### An HTTP header handled by the API layer

* Good, because it is a known web pattern.
* Bad, because nested runs, scenarios and jobs do not go through HTTP, and the header is invisible in the model.

### Keep the pattern in handlers

* Good, because there is no platform work.
* Bad, because every handler repeats it, business tables carry deduplication columns, and a handler's own state checks must special-case replays.

## More Information

* Design: [openspec/changes/archive/2026-11-26-add-idempotent-commands/design.md](../../openspec/changes/archive/2026-11-26-add-idempotent-commands/design.md).
* Related: ADR-0006 (SQL migrations), ADR-0017 (scenario tests), ADR-0023 (commands and conditions).
