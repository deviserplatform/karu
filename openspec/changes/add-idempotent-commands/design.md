# Design: add-idempotent-commands

## D1. The model form

```yaml
commands:
  Checkout:
    on: Cart
    idempotent: requestKey
    input:
      requestKey: RequestKey        # a required string
    availableWhen: { status: Open }
```

`idempotent` is only allowed on a custom command (`kind` commands have no input). It must name a declared input of type `string` that is required, so every request carries a key (KARU336). The metamodel keeps it as `CommandDef.Idempotent`.

## D2. What a key identifies

A stored request is identified by (qualified command name, record id, key). The key is the client's choice, scoped to one command on one record, so `checkout-1` on two carts never collides. The row also stores:
- the caller's identity (`Caller.Subject ?? Caller.Name`, as for ownership);
- a SHA-256 hash of the other inputs: the validated values in declared input order, as canonical JSON.

A request with a stored key is a replay when the caller and the hash match. Otherwise the key was reused and the answer is 409 `requestKeyReused` at the key input.

Renaming a command (a new qualified name) starts a new key space; keys of the old name no longer replay.

## D3. Where the check runs

`SavePipeline.Run` keeps its order and gains one step:
1. the System check;
2. live (NotFound);
3. input validation (Invalid);
4. **the replay check;**
5. availability (NotAvailable), and the rest.

A replay returns Ok with the record id, so the owner's read-back answers with the current record. Nothing is written, so no audit entry and no event. The stored row is inserted after the run succeeded (including its events), in the same transaction, so a rollback removes it.

`RecordService.Hidden` (row filters and ownership) runs before the core, so another user's record is still 404 before any key is looked at.

Nested runs (`context.Data.Run`) of an idempotent command use the same check.

## D4. Concurrency

The store exists only with the runtime platform context (`ApprovalRuntimeContext`), like the audit trail. That context already makes every root write take the provider's write gate (SQLite's single writer, PostgreSQL's advisory lock), so two requests with one key are serialized: the second sees the first's row. The UNIQUE constraint on (command, record, key) is the backstop.

Standalone services without the platform context have no platform tables. They run idempotent commands without replay handling, as they run without an audit trail.

## D5. The table

```sql
CREATE TABLE karu_command_request (
 id INTEGER PRIMARY KEY AUTOINCREMENT,
 command_name TEXT NOT NULL, record_id INTEGER NOT NULL, request_key TEXT NOT NULL,
 subject TEXT NULL, input_hash TEXT NOT NULL, created_at TEXT NOT NULL,
 UNIQUE (command_name, record_id, request_key)
);
```

PostgreSQL uses `BIGINT GENERATED ALWAYS AS IDENTITY`, `BIGINT` and `timestamptz`. Rows are kept; a retention purge is a later change, which `created_at` allows.

## D6. Handlers

Handlers already receive the validated input, key included, so they need no new SDK member. A handler that passes a key on to a port (the sample's payment adapter) reads it from `input`. The plan's `HandlerContext.RequestKey` is therefore not added.

## D7. The `count` expectation

`expect: { count: { Order: 1, Customers.Customer: 2 } }` checks the number of live records of each named entity after the `when` steps. Entity names resolve as in other expectations. It is reserved like `rejected` and `errors`, so an entity cannot be called `count` in an expectation.

## D8. The sample

- **Checkout:** `idempotent: requestKey` and `availableWhen: { status: Open }`. `PlaceOrder` loses its replay branch and its closed-cart check, and `Order.checkoutKey` goes away. `Order.cartId` (unique) still allows one order per cart.
- **ReplaceOrder:** `idempotent: requestKey` and `availableWhen: { all: [{ status: Paid }, { field: replacement, op: isNull }] }`. `StartReplacement` loses its replay and state checks.
- **PayOrder:** `idempotent: attemptKey` and `availableWhen: { status: PendingPayment }`. `TakePayment` loses its `PaymentByKey` replay lookup. It keeps the expiry check, which compares with the clock, and still passes `{order}:{attemptKey}` to the payment port.
- **Unchanged:** `RefundHandler` keeps its per-order refund key. That key is not a client request: it protects the payment provider from a second refund, and the state machine already makes the refund run once.
