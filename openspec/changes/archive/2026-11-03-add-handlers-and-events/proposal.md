# Proposal: add-handlers-and-events

## Why

Commands can change state, set fixed tokens and run rules, but a change that needs logic (a new price from a
percentage, a stock movement) has nowhere to go, and nothing can react to a change. ADR-0023 promised `handler` and
`emits` on commands (also on the explicit create, update and delete forms) and "events only when listed in `emits`".
The pilot model declares `events`, `subscribers` and the contract kinds `commandHandler` and `eventHandler`. Pilot-model
question 8 asks whether subscribers run inside the command's transaction or after commit through a stored queue
(outbox), and it must be answered before the first subscriber is built. add-extension-sdk built the SDK, the invoker and
the save pipeline for calculations and rules. Build step 5 of the pilot-model README ends with this change, and
approvals (step 6) depend on it.

## What Changes

- **Contract kinds.** `contracts` gains `kind: commandHandler` (with `input: <Entity>` of the same feature) and
  `kind: eventHandler` (with `event: <Event>`, possibly `Feature.Event` of another feature, and no `input`). Neither
  has an `output`. `reads` stays optional and declaration-only on every kind.
- **`handler` on commands.** A custom command and an explicit `kind: create | update | delete` command may name one
  `commandHandler` contract whose input is the command's entity. A custom command with a `handler` and no
  `transition` or `sets` is valid (the pilot's `ReceiveStock`). `emits` alone still does nothing.
- **What a handler does.** It receives the record as the command would store it (after `sets` and the transition,
  computed fields calculated) and the command's input. It returns field changes to that record, or errors:
  - errors come back as 422 with code `handler`, and nothing is written;
  - changes go through the field rules, stored calculations are recalculated, and the entity's rules run again on the
    changed record;
  - the command's and entity's rules run before the handler, as guards;
  - a delete handler may only accept or refuse.
- **`events` and `emits`.** A feature declares `events: { <Name>: { fields: { <field>: <type> } } }`. The types are
  string, int, decimal, bool, date and datetime. A command lists the events it emits in `emits` (one name or a list,
  events of its own feature). Events fire only when listed in `emits`. Implicit create, update and delete never emit.
  When an event fires:
  - each field is filled by name from the command's input first, then from the record as written;
  - every event also carries its source entity and record id;
  - a field that matches no input or record field, or whose type differs, is a load error (an enum field may fill a
    string event field).
- **`subscribers`.** A feature declares `subscribers: [{ on: <Event>, handler: <eventHandler> }]`. A subscriber may
  listen to events of any feature. The contract's `event` must equal `on`.
- **Same-transaction subscribers (pilot-model question 8, decided).**
  - Subscribers run synchronously inside the emitting command's transaction, after its write, in model order.
  - A subscriber returns writes in its own feature: create a record, or run a custom command on a record id (usually
    the event's source id or a payload value). Each write goes through the normal pipeline (validation, rules,
    computed fields, handler, `emits`), as the system with no role check, in the same transaction.
  - Nested events are dispatched depth-first, up to 5 levels.
  - Any subscriber failure rolls back everything, including the command. This covers a refusal, a refused write and
    an exception. A refusal or refused write answers 422 with code `subscriber`. An exception or a nesting too deep
    answers 500 `extensionFailed`.
- **ADR-0028** `docs/adr/0028-same-transaction-event-subscribers.md` (MADR) records the decision and names the outbox
  (events stored in the transaction, delivered after commit with retries) as the future exit. It is listed in
  `docs/adr/README.md`. ADR-0025 is amended where it says subscribers run after commit.
- **SDK.**
  - Base classes `CommandHandler` with `HandlerResult` (`Ok`, `Set`, `Fail`), and `EventSubscriber` with `EventRecord`
    and `SubscriberResult` (`Ok`, `Create`, `Run`, `Fail`). The second class is not named `EventHandler`, because
    that clashes with `System.EventHandler`.
  - The JSON wire shapes of handler and subscriber calls go through the existing one-invoker interface (ADR-0005).
  - The test helpers gain `Handle` and `Dispatch`.
- **Load-time matching** covers the new kinds (wrong kind, unusable class, source line of `Handle`). New YAML-side
  diagnostic codes are KARU921–927.
- **Sample.**
  - Product gets a custom command `RepriceProduct`: Active products only, Manager, `input: { percent }`, handler
    `ApplyPriceChange` setting the new price, emitting `ProductRepriced { sku, price, percent }`.
  - Subscriber `RecordPriceChange` creates a row in a new entity `PriceChange` (product, price, percent), readable by
    Manager.
  - Migration `0003_add_price_change` adds the table on both dialects.
- **Stated limits.**
  - Subscribers must not call systems outside the database: their effects cannot be rolled back. External effects wait
    for notifications (ADR-0027) or the outbox.
  - Subscriber writes are limited to creating records and running custom commands of the subscriber's own feature.
    Updates and deletes of other records, and cross-feature writes, are not in this change.
  - No data-read API for extensions.
- Not in this change: the outbox itself, `rowFilter` and `approverResolver` kinds, ports (`uses`), notifications, an
  event log table, after-commit subscribers, the typed generator.
- No new NuGet or npm package.

## Decisions relied on

ADR-0005 (one JSON-serialisable invoker, in process), ADR-0023 (implicit standard commands with an explicit form for
`rules`, `handler`, `emits`; events only when listed in `emits`), ADR-0002 (no logic in YAML), ADR-0004 (untyped record
API), ADR-0022 (soft delete), ADR-0025 (amended: subscribers now run in the transaction), ADR-0027 (external delivery
stays after commit), and the new ADR-0028. Pilot-model question 8 is settled by ADR-0028.

## Models touched

- **Application model:** the contract kinds `commandHandler` and `eventHandler` (and `event` on contracts), `handler`
  and `emits` on commands, `events`, `subscribers`; the sample's `RepriceProduct`, `ProductRepriced`, `PriceChange` and
  two contracts.
- **UI model:** none. The new command shows as a default button with an input dialog. `PriceChange` gets the computed
  default pages and no navigation entry.
- **Infrastructure model:** none.

## Capabilities

### New Capabilities
- `command-handlers`: the `handler` key on custom and explicit standard commands, when a handler runs, what it may
  change, and how its errors and failures are answered.
- `domain-events`: `events` declarations, `emits`, how a fired event's payload is filled and checked at load, and the
  rule that events fire only when listed.
- `event-subscribers`: `subscribers`, same-transaction dispatch, subscriber writes through the normal pipeline,
  nesting, and rollback on any failure.

### Modified Capabilities
- `commands`: "Command declaration" allows `handler` and `emits`, and a handler counts as something to do; "Explicit
  standard commands" allows `handler` and `emits`; "Rules key on commands" updates the shape message.
- `extension-loading`: "Contract declaration" has four kinds and `event`; "Unused contract warning" counts handlers and
  subscribers; "Contracts matched to implementations" and "Implementation diagnostics point at C# source" cover the
  handler base classes.
- `extension-sdk`: "Contract attribute and base classes" and "One invoker interface" cover handler and subscriber
  results.
- `metamodel`: "Contracts, computed fields and rules in the metamodel" holds the new kinds, handlers, events and
  subscribers; the pilot scenario lists the sample's four contracts.

## Impact

- Changed:
  - `schemas/app.schema.json`;
  - `Karu.Metamodel` (contract kinds, events, subscribers, command handler and emits);
  - `Karu.Model` (rules, codes, builder);
  - `Karu.Extensions.Sdk` (base classes, results, event record, wire shapes);
  - `Karu.Extensions` (schema map, matcher, invoker);
  - `Karu.Extensions.Testing` (`Handle`, `Dispatch`);
  - `Karu.Data` (one save scope per transaction shared by nested writes, the handler step, the event dispatcher);
  - `Karu.Runtime` (422 on a refused delete).
- Sample: `catalogue.app.yaml`, two extension classes and their tests, migration `0003` per dialect and the snapshot.
- Sample-derived tests that list Active products' `_actions` or the sample's entities, contracts and migrations
  change in the sample group.
- Docs: ADR-0028 and the ADR index; amendments to ADR-0005, ADR-0023 and ADR-0025; pilot-model README (question 8,
  build step 5, keyword table); the comment above `subscribers` in the pilot model's `inventory.app.yaml`; the design
  plan's Extension SDK follow-up; the SDK README.
