# event-subscribers Specification

## Purpose

Lets C# subscribers react to domain events inside the emitting command's transaction (ADR-0028). Their writes run
through the normal save pipeline, and any failure rolls back the whole command.

## Requirements

### Requirement: Event handler contracts
A contract with `kind: eventHandler` SHALL declare `event`, an event of any feature (`Event` or `<Feature>.<Event>`),
and MUST NOT declare `input` or `output` (KARU901). An `event` that names no event MUST be KARU922, with a did-you-mean
for a close event name. It MAY declare `reads`.

#### Scenario: Event handler contract loads
- **GIVEN** `contracts: { RecordPriceChange: { kind: eventHandler, event: ProductRepriced } }`
- **WHEN** the model is loaded and the metamodel built
- **THEN** feature `catalogue` holds `Catalogue.RecordPriceChange` of kind eventHandler for event `Catalogue.ProductRepriced`

#### Scenario: Event handler with an input
- **GIVEN** a contract `{ kind: eventHandler, event: ProductRepriced, input: Product }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU901 at `input`, saying an event handler receives its event, not a record

### Requirement: Subscriber declaration
A feature MAY declare `subscribers`, a list of `{ on, handler }`. `on` MUST name an event of any feature, and `handler`
an `eventHandler` contract of the subscriber's own feature (KARU925). The contract's `event` MUST be the event in `on`,
and a handler MUST be subscribed at most once (KARU926).

#### Scenario: Subscriber in another feature
- **GIVEN** feature `inventory` with `subscribers: [{ on: Orders.OrderApproved, handler: ReserveStockForOrder }]` and `ReserveStockForOrder: { kind: eventHandler, event: Orders.OrderApproved }`
- **WHEN** the model is loaded
- **THEN** loading succeeds and `Orders.OrderApproved` has the subscriber `Inventory.ReserveStockForOrder`

#### Scenario: Handler for another event
- **GIVEN** `subscribers: [{ on: ProductRepriced, handler: RecordDiscontinuation }]`, where `RecordDiscontinuation` handles `ProductDiscontinued`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU926 at `RecordDiscontinuation`, saying it handles `Catalogue.ProductDiscontinued`, not `Catalogue.ProductRepriced`

#### Scenario: Unknown event
- **GIVEN** `subscribers: [{ on: ProductRepricd, handler: RecordPriceChange }]`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU925 at `ProductRepricd` asking "did you mean 'ProductRepriced'?"

### Requirement: Subscribers run in the command's transaction
When an event fires, each of its subscribers SHALL run synchronously in the emitting command's transaction, in model
order (features in manifest order, then declaration order). Each subscriber's writes are applied before the next
subscriber runs. The command's response is sent only after every subscriber has finished and the transaction commits.

#### Scenario: Price change recorded with the reprice
- **GIVEN** the sample, and an Active product 7 with price `100.00`
- **WHEN** a Manager reprices it by 10 percent
- **THEN** the response is 200, and a `PriceChange` record for product 7 with price `110.00` and percent `10.00` is live

### Requirement: Subscriber writes
A subscriber SHALL return no writes, or a list of writes in its own feature: create a record of an entity, or run a
custom command on a record id with input values. Each write SHALL run through the normal pipeline with no role check,
in the same transaction. A write naming another feature's element, an unknown entity or command, or a standard-kind
command MUST be an extension failure.

#### Scenario: Write through the pipeline
- **GIVEN** a subscriber whose write creates a `PriceChange` without the required `price`
- **WHEN** its event fires
- **THEN** the response is 422 with one error `{ "field": null, "code": "subscriber" }` whose message names the subscriber, `Price change` and `Price is required.`, and nothing is written

#### Scenario: Command run by a subscriber
- **GIVEN** a subscriber that runs `DiscontinueProduct` on the event's source product, which is Draft
- **WHEN** its event fires
- **THEN** the response is 422 with code `subscriber`, whose message names the subscriber and the `notAvailable` message, and nothing is written

### Requirement: Subscriber failure rolls everything back
A subscriber that refuses, a refused write, an extension failure in a subscriber or in anything a write runs, and
events nested more than 5 levels deep SHALL roll back the whole transaction, the emitting command included. A refusal
or refused write MUST answer 422 with code `subscriber`. An extension failure or a nesting too deep MUST answer 500
`extensionFailed`.

#### Scenario: Subscriber throws
- **GIVEN** a subscriber on `ProductRepriced` that throws `InvalidOperationException("boom")`
- **WHEN** a Manager reprices a product
- **THEN** the response is 500 with `{ "field": null, "code": "extensionFailed", "message": "Catalogue.RecordPriceChange failed." }`, the price is unchanged, no PriceChange is stored, and the log holds `boom`

#### Scenario: Subscriber refuses
- **GIVEN** a subscriber that returns `Fail("Prices are frozen.")`
- **WHEN** its event fires
- **THEN** the response is 422 with `{ "field": null, "code": "subscriber", "message": "Prices are frozen." }`, and the command's change is rolled back

#### Scenario: Events nested too deep
- **GIVEN** two subscribers that each run a command emitting the event the other one subscribes to
- **WHEN** the first event fires
- **THEN** the response is 500 `extensionFailed`, the log names the event chain and the limit of 5 levels, and nothing is written

### Requirement: Nested events
A write by a subscriber that emits events (its command's `emits`, or an explicit `kind: create` command's) SHALL fire
them inside the same transaction, depth-first: their subscribers run before the next write of the outer subscriber.
The top-level command's events are level 1.

#### Scenario: Two levels
- **GIVEN** a subscriber on event A that creates a record whose explicit create command emits event B, and a subscriber on B
- **WHEN** event A fires
- **THEN** the subscriber on B runs before the subscriber on A returns control to the next write, and all writes commit together

### Requirement: Same subscriber results on every provider
Subscriber dispatch, writes and rollback SHALL give the same responses on SQLite and PostgreSQL. A rolled-back command
MUST leave no row of the command or of any subscriber write on either provider.

#### Scenario: Rollback on PostgreSQL
- **GIVEN** the PostgreSQL data source and a subscriber whose write breaks a unique field
- **WHEN** its event fires
- **THEN** the response equals the SQLite response, and neither the command's change nor any subscriber row is stored
