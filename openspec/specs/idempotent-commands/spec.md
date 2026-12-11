# idempotent-commands Specification

## Purpose
Lets a custom command name a request-key input so the platform answers a repeated request as a success with the current record
instead of running the handler again, and so a client can safely resend a checkout or payment whose answer it lost.

## Requirements

### Requirement: Idempotent declaration
A custom command MAY declare `idempotent: <input>`. The input MUST be a declared, required `string` input of the command, and a `kind` command MUST NOT declare `idempotent` (KARU336).

#### Scenario: Checkout with a request key
- **GIVEN** `Checkout: { on: Cart, handler: PlaceOrder, idempotent: requestKey, input: { requestKey: string } }`
- **WHEN** the model is loaded
- **THEN** loading succeeds and the command's idempotent input is `requestKey`

#### Scenario: An optional key
- **GIVEN** the same command with `requestKey: string?`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU336 at `requestKey` in `idempotent`, saying the key must be a required string input

### Requirement: Replayed requests
When an idempotent command succeeds, the platform SHALL store its command, record, key, caller and a hash of its other inputs in the same transaction. A later request for the same command, record and key, from the same caller and with the same other inputs, SHALL answer as a success with the current record and MUST NOT run the handler, write, audit or fire events. The replay check SHALL run after the record's live check and input validation and before availability.

#### Scenario: Checkout sent twice
- **GIVEN** an open cart with lines
- **WHEN** its owner runs `Checkout` with `requestKey: k1` twice
- **THEN** both answers are 200 with the cart, exactly one order exists, and the second run wrote no audit entry

#### Scenario: Replay after the state changed
- **GIVEN** a cart checked out with `requestKey: k1`, so it is no longer Open
- **WHEN** the owner runs `Checkout` with `requestKey: k1` again
- **THEN** the answer is 200, although `availableWhen: { status: Open }` no longer holds

### Requirement: Reused and failed keys
A request with a stored key and other inputs or another caller MUST answer 409 `requestKeyReused` at the key input and run nothing. A run that fails MUST store nothing, so the same key may be sent again.

#### Scenario: Same key, other input
- **GIVEN** `PayOrder` run with `attemptKey: a1` and `method: Decline`
- **WHEN** the owner runs `PayOrder` with `attemptKey: a1` and `method: Success`
- **THEN** the answer is 409 `requestKeyReused` at `attemptKey`, and no payment is attempted

#### Scenario: Retry after a failure
- **GIVEN** a `Checkout` with `requestKey: k1` refused because the cart is empty
- **WHEN** the owner adds a line and runs `Checkout` with `requestKey: k1`
- **THEN** the checkout runs and creates the order

### Requirement: Requests keyed by the record key
A stored command request SHALL identify its record by the record's canonical key, so idempotent commands work on
records with integer, uuid and string keys alike.

#### Scenario: Idempotent command on a string-keyed record
- **GIVEN** an idempotent command `Close` on `Sales.Territory` with input `requestKey`
- **WHEN** its caller runs `Close` on territory `EU/WEST` with `requestKey: k1` twice
- **THEN** both answers are 200, the handler ran once, and one command request holds record key `EU/WEST`
