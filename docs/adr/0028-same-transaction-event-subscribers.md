---
status: accepted
date: 2026-11-02
decision-makers: Karthick
---

# Event subscribers run in the command's transaction; the outbox is the exit

## Context and Problem Statement

A command can emit domain events (`emits`, ADR-0023), and a feature can subscribe a C# event handler to an event of any feature (`subscribers: [{ on, handler }]`). The pilot needs this for stock: when an order is approved, inventory reserves stock; when it ships, inventory deducts it; when a return arrives, inventory restocks it. The pilot-model draft assumed that subscribers run in-process after the command commits. Then a failing subscriber (a stock reservation) leaves the order approved with no reservation, and nothing retries it. Pilot-model question 8 asked to decide this before the first subscriber is built. When do subscribers run, and what happens when one fails?

## Decision Drivers

* A business change and its reactions are consistent: an approved order always has its reservation, or neither is stored
* No event is lost and none is delivered twice, without idempotency work in every subscriber
* Small platform surface for the MVP: no queue table, no delivery job, no retry policy yet
* Subscribers are trusted in-process C# code (ADR-0005) and stay JSON-in, JSON-out, so the decision can change later without changing contracts
* SQLite has one writer, so transactions must stay short
* External effects (email, other systems) already go through notifications, which are delivered after commit (ADR-0027)

## Considered Options

* Synchronous subscribers in the command's transaction
* In-process subscribers after commit (the draft's assumption)
* A stored event queue (outbox) delivered after commit

## Decision Outcome

Chosen option: "Synchronous subscribers in the command's transaction".

* When a command writes its record, it fires the events listed in its `emits`, in order. Implicit create, update and delete never emit.
* Each subscriber of an event runs synchronously, in model order (features in manifest order, then declaration order), in the same transaction as the command. Each subscriber's writes are applied before the next subscriber runs.
* A subscriber returns writes in its own feature: create a record, or run a custom command on a record id. Each write runs through the normal save pipeline (validation, rules, computed fields, handler, `emits`) as the system, with no role check, in the same transaction.
* Events fired by a subscriber's write are dispatched depth-first. The command's own events are level 1; an event at level 6 is an extension failure that names the chain of events.
* Any failure rolls back everything, the command included. A refusal or a refused write answers 422 with code `subscriber`; an exception or a nesting too deep answers 500 `extensionFailed`.
* The response is sent only after every subscriber has finished and the transaction commits.

Built in change add-handlers-and-events (the sample's `RecordPriceChange` records a `PriceChange` for each `ProductRepriced`).

### Consequences

* Good, because a command and its reactions commit or roll back together: no approved order without its reservation
* Good, because no event is lost or delivered twice, so subscribers need no idempotency keys or deduplication
* Good, because the platform needs no queue table, delivery job or retry policy for the MVP
* Good, because a failing subscriber shows its error to the user who ran the command, at once, instead of in a log later
* Bad, because transactions grow with every subscriber and nested write; on SQLite they block other writers while they run
* Bad, because features are coupled at run time: a failing subscriber in inventory blocks the approval of an order
* Bad, because subscribers must not call systems outside the database, since those effects cannot roll back. External effects go to notifications (ADR-0027) or to the outbox later
* Bad, because subscriber writes are limited to creating records and running custom commands of the subscriber's own feature, until a data-access change adds more

## Pros and Cons of the Options

### Synchronous subscribers in the command's transaction

* Good, because it is atomic and simple to reason about
* Good, because it needs no new platform tables or jobs
* Bad, because of the longer transactions and the run-time coupling above

### In-process subscribers after commit (the draft's assumption)

* Good, because the command's transaction stays short and a subscriber cannot block it
* Bad, because a failing subscriber leaves the command committed and its reaction missing, with no record of the lost event and nothing to retry it
* Bad, because a process crash between commit and dispatch loses events silently

### A stored event queue (outbox) delivered after commit

* Good, because the command commits fast, events are never lost, and failures are retried
* Good, because subscribers could call external systems, given retries
* Bad, because every subscriber must be idempotent, since a retry after a partial failure delivers an event again
* Bad, because the platform needs an event table, a delivery job, attempt counts, a retry policy and an admin view of failed deliveries before the first subscriber is built
* Bad, because the user sees the command succeed while its reactions are still pending or failing

## More Information

* Source: pilot-model README question 8, [../design/pilot-model/README.md](../design/pilot-model/README.md), and the clarify of 2026-11-02 in change add-handlers-and-events. Design plan: [../design/karu-design-plan.md](../design/karu-design-plan.md).
* The exit is the outbox. When a subscriber needs to call an external system, or transactions grow too long, events are written to a platform table in the same transaction as the command and delivered after commit, with an attempt count, the last error and retries. Subscribers then have to be idempotent. The YAML (`events`, `emits`, `subscribers`) and the SDK contracts (`EventSubscriber`, `EventRecord`, `SubscriberResult`) stay unchanged, because events and subscriber results are already JSON through the one invoker (ADR-0005). Whether the outbox is chosen per subscriber (for example `delivery: afterCommit`) or for all of them is left to that change.
* Amends ADR-0025: its sentence that event subscribers run after commit is replaced. Subscribers run inside the completion transaction; delivery to external notification channels still runs after commit (ADR-0027).
* Related: ADR-0005 (one JSON invoker, in process), ADR-0023 (events only when listed in `emits`; `handler` and `emits` on explicit standard commands), ADR-0025 (approval completion in one transaction), ADR-0027 (notifications stored with the change, delivered after commit).
* Authoring and limits: [../../src/Karu.Extensions.Sdk/README.md](../../src/Karu.Extensions.Sdk/README.md).
