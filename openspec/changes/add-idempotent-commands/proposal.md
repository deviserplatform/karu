# Proposal: add-idempotent-commands

## Why

A client that loses the answer to a command sends it again. For checkout, payment or replacement, running it twice creates a second order, charges twice or opens a second replacement. Today each handler guards itself with a request key:
- it builds a scoped key (`{cart}:{requestKey}`);
- it stores the key in a business field (`Order.checkoutKey`, `PaymentAttempt.attemptKey`);
- it looks the key up before doing anything and returns early on a replay.

In the ecommerce sample this takes three handlers, a unique column on Order, and two lookup queries. Every new command that needs it must repeat the pattern, and the check runs inside the handler, after the platform's availability check. So a replay of a checkout fails once the cart is closed, unless the handler skips its own state check for replays.

## What Changes

- **`idempotent: <input>` on a custom command** names one of its required string inputs as the request key. For example `Checkout: { on: Cart, idempotent: requestKey, input: { requestKey: RequestKey } }`.
- **Replays.**
  - The platform keeps one row per successful run of an idempotent command: the record, the command, the key, the caller and a hash of the other inputs. It is written in the command's own transaction.
  - A request with a stored key, the same record and the same other input answers like a success, with the record as it is now. Nothing runs again: no handler, no write, no audit entry, no event.
  - The replay check comes after the record's live check and input validation, and before availability. So a replayed checkout succeeds even though the cart is no longer Open.
  - The same key with other input, or from another caller, is 409 `requestKeyReused` and runs nothing.
  - A failed run stores nothing, so the client can retry with the same key.
- **Platform table** `karu_command_request`, migration `0006_command_requests.sql` for SQLite and PostgreSQL.
- **Model checks.** `idempotent` must name a required string input of a custom command (KARU336).
- **Scenarios.** A new expectation `count: { Order: 1 }` asserts the number of live records, so a scenario can show that a replay creates nothing.
- **Docs and sample.**
  - The guide documents `idempotent`.
  - In the ecommerce sample, `Checkout`, `ReplaceOrder` and `PayOrder` become idempotent, and their handlers lose the replay logic. The "cart is closed", "only paid orders" and "already has a replacement" checks become `availableWhen`.
  - `Order.checkoutKey` is dropped with a generated migration.

## Result in the ecommerce sample

| File | Before | After |
| --- | --- | --- |
| `sales.app.yaml` | 568 | 561 |
| **All application files** | **893** | **886** |
| `Commerce.cs` | 539 | 525 |

Removed:
- the replay branches of `PlaceOrder`, `StartReplacement` and `TakePayment`, with their "cart is closed", "only paid orders", "only pending orders" and "already has a replacement" checks (now `availableWhen`);
- the `Order.checkoutKey` column (generated migration `0004_drop_checkout_key.sql`);
- the `OrderById` query, and `PaymentByKey` from `TakePayment`'s data.

`RefundHandler` keeps its per-order refund key, as design D8 explains. A new scenario, "A retried payment with the same key runs once", sends `PayOrder` twice and expects `count: { PaymentAttempt: 1 }`.

The HTTP test changes in two ways:
- A different key on a checked-out cart, a new key on a paid order and a second replacement request now answer 409 (availability) instead of 422 (handler).
- Reusing a payment key with another method now answers 409 `requestKeyReused`. Before, the handler silently returned success.

The unit tests of the removed replay branches are gone; the platform tests cover replays.

## Decisions relied on

- ADR-0032 (new): idempotent commands with a platform request table.
- ADR-0023: commands, availability and their order of checks.
- ADR-0006 and ADR-0021: platform tables are pure SQL migrations per dialect.
- ADR-0017: scenario tests.

## Models touched

- Application model: `idempotent` on custom commands. Scenario files: the `count` expectation.
- UI model and infrastructure model: none.
