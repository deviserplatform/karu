# Design: add-handlers-and-events

## Context

See proposal.md for the motivation. The current state that shapes the approach (after add-extension-sdk, merged in
4454c66):

- The loader (`Karu.Model`) checks every file against `schemas/app.schema.json` and then runs C# rules
  (`src/Karu.Model/Rules/*.cs`, called from `ModelRules.Apply`). `ContractRules` checks contracts, computed fields and
  `rules` lists. `CommandRules` checks commands and reports KARU807 for a command that does nothing.
  `MetamodelBuilder` builds the immutable `AppModel` only from a valid model.
- The schema has the contract kinds `calculation` and `rule`, with `required: [kind, input]`. `handler`, `emits`,
  `events` and `subscribers` are unknown keys, and the fixtures `cmd-schema-handler`, `cmd-schema-emits` and
  `cmd-schema-events` pin that (`CommandLoadingTests`). `ext-schema-kind-handler` pins `kind: handler` as a schema
  error, which stays one.
- The SDK (`src/Karu.Extensions.Sdk`, no references) has `EntityRecord`, `Calculation<TOut>`, `Rule`, `RuleResult`,
  `[KaruContract]`, `WireFormat`, the SDK `ContractKind { Calculation, Rule }`, `ContractSchema` and
  `IExtensionInvoker`. `InvocationResult` holds exactly one of `value`, `valid` (+ `errors`) and `failure`.
- `Karu.Extensions` maps the metamodel (`SchemaMap`), matches classes (`ContractMatcher`, by the interfaces
  `ICalculation` and `IRule`), locates sources (`SourceLocator`, the `Calculate` or `Check` method) and invokes
  (`InProcessInvoker`). Several places map kinds with a two-way ternary
  (`kind == Calculation ? Calculation : Rule`), which would silently mis-map a third kind.
- Writes live in `Karu.Data`. `RecordService.Create/Update/Delete` and `CommandService.Run` each open their own
  connection and transaction, run the pipeline of add-extension-sdk D8 (validation, proposed record, stored
  calculations, rules, write), commit and read back. `CommandService` holds an inner `RecordService`. Errors are
  `FieldError(field, code, message)`. An `ExtensionFailedException` rolls back and becomes a 500 `extensionFailed` in
  `ApiEndpoints`. `DeleteResult` has the statuses Deleted, Missing, NotAvailable and Referenced.
- The test helpers (`src/Karu.Extensions.Testing/ExtensionTestHost`) run calculations and rules through
  `InProcessInvoker` without a database.
- The sample (`samples/backoffice`) is read by many test projects and by `web/e2e/serve.sh`, so it changes only in
  the sample group.

User decisions for this change (clarify on 2026-11-02):
1. Handlers and subscribers return their effects as JSON through the one invoker. A command handler returns field
   changes to its own record, or errors. A subscriber returns writes in its own feature (create a record, run a command
   on a record id), each applied by the platform through the normal pipeline in the same transaction.
2. Event fields are filled by name from the command's input, then from the record as written. Every event carries its
   source entity and record id. Unresolvable names and type differences are load errors.
3. Sample: `RepriceProduct` with handler `ApplyPriceChange`, emitting `ProductRepriced { sku, price, percent }`, and
   subscriber `RecordPriceChange` creating a `PriceChange` row (new table, migration 0003).
4. Pilot-model question 8: subscribers run synchronously inside the command's transaction, and any failure rolls
   everything back (the request itself). The outbox is the named future exit (ADR-0028).

## Goals / Non-Goals

**Goals:**
- A command (custom or explicit standard form) can run C# logic that changes the record it saves, with the same
  server-side guarantees as rules: field rules, rules again, one transaction, 422 for refusals, 500 for failures.
- Events are declared, fire only when listed in `emits`, and carry a payload that the validator proves fillable.
- Subscribers react inside the transaction, write through the same pipeline as clients, and roll everything back on
  failure. The same responses come back on SQLite and PostgreSQL.
- Every call stays a JSON-in, JSON-out invocation (ADR-0005), so an out-of-process host and the outbox remain
  possible without changing contracts.

**Non-Goals:**
- The outbox, after-commit subscribers, retries, an event log table (ADR-0028 names the exit).
- A data-read or general data-write API for extensions. `reads` stays declaration-only.
- Subscriber writes other than creating a record or running a custom command of the subscriber's own feature.
- Ports (`uses`), `rowFilter` and `approverResolver` contracts, notifications, approvals.
- `rules` on `kind: delete` (still a load error).
- Any change to `web/src` or the UI model.

## Decisions

### D1. YAML keywords (the only schema additions)

In `schemas/app.schema.json`:
- `definitions/contract`:
  - `kind` gets the enum `calculation, rule, commandHandler, eventHandler`;
  - append `event` (ref pattern `^([A-Z][A-Za-z0-9]*\.)?[A-Z][A-Za-z0-9]*$`) after `reads`;
  - `required` becomes `[kind]`. Which kind needs `input`, `output` or `event` is a C# rule (KARU901, D4), because
    `SchemaKeywordTests` forbids `if/then`.
- Command block: append `handler` (ref-pattern string) and `emits` after `rules`. `emits` is
  `"type": ["string", "array"]` with the ref pattern on the string and on items, `minItems: 1`. The allowed-keys message
  becomes `Allowed keys: on, kind, transition, field, availableWhen, input, sets, rules, handler, emits`.
- Top level: append `events` and `subscribers` after `contracts`. The top-level message becomes
  `entities, queries, stateMachines, commands, permissions, contracts, events, subscribers`.
  - `events` uses `additionalProperties` (so a wrong-case name is KARU305, like contracts) of
    `definitions/event: { fields: { patternProperties: { "^[a-z][A-Za-z0-9]*$": { enum: [string, int, decimal, bool,
    date, datetime] } }, additionalProperties: false } }`, with `additionalProperties: false` on the event.
  - `subscribers` is an array (`minItems: 1`) of `{ on, handler }`, both ref-pattern strings, both required, and
    `additionalProperties: false`.
- The fixtures that used these keys as unknown keys switch to keys that stay out of scope (group 1):
  - `cmd-schema-handler` → `uses: [ShippingCarrier]` on the command (spec scenario "Handler not supported yet");
  - `cmd-schema-emits` → `notify: Sales` on the command;
  - `cmd-schema-events` → top-level `ports:`.

  The `expected.txt` positions and the `CommandLoadingTests` rows follow.

YAML holds no logic: a handler is a name, `emits` a list of names, an event a list of typed field names.

### D2. Metamodel shape (`Karu.Metamodel`)

- `ContractKind { Calculation, Rule, CommandHandler, EventHandler }`.
- `ContractDef` gains an optional last constructor parameter `string? @event = null`, the qualified event name. The
  constructor guards:
  - Calculation and Rule need `input` and no `event`;
  - CommandHandler needs `input` and has no output or event;
  - EventHandler needs `event`, and its `Input` is the empty string. A new `HasInput` is false only for event handlers.
    `Input` stays a non-null string, so existing callers compile.
- `EventDef(string Name, string Feature, IReadOnlyList<EventFieldDef> Fields)` with `QualifiedName`, and
  `EventFieldDef(string Name, FieldType Type)`, whose types are String, Int, Decimal, Bool, Date and DateTime. Also
  `SubscriberDef(string Event, string Handler, string Feature)`, both names qualified.
- `FeatureDef.Events` and `FeatureDef.Subscribers` (init, default empty). `AppModel.Events`, `AppModel.FindEvent(q)` and
  `AppModel.SubscribersOf(q)`: the subscribers of an event across features, in manifest order then declaration order.
- `CommandDef` gains optional last constructor parameters `string? handler = null` and
  `IReadOnlyList<string>? emits = null` (qualified). The guard "Custom without transition and sets" becomes "Custom
  without transition, sets and handler". It also gains `Handler` and `Emits`, defaulting to null and empty.
- `MetamodelBuilder` builds events, subscribers, `handler` and `emits` with `Qualify(feature, name)`.
- Every ternary or switch on a `ContractKind` gets explicit arms in group 1, so a later kind can never be mis-mapped.
  This covers `SchemaMap.Kind`, `ContractMatcher` and `MatchProblem` kind names, and `MetamodelBuilder`. Arms that
  only later groups can serve throw `NotSupportedException("<kind> contracts are built in group <n>")`.
  `LayerBoundaryTests` covers the new metamodel types unchanged.

### D3. Element names

`NameRules` gains `CheckEvent`:
- KARU305 casing;
- KARU505 for an event named like an entity, query, command, contract or page of the feature, or the other way
  round. Commands, contracts and pages are also checked against events.

An event field named `id` or `deletedAt` is KARU3xx like an entity field (reuse `NameRules.CheckField`), so payloads
never shadow the source id.

### D4. Diagnostic codes and messages (all constants added in group 1)

Model side, group 4 (`src/Karu.Model/Rules/EventRules.cs`, new, plus `ContractRules` and `CommandRules` hooks):

| Code | Constant | At | Message (pinned) |
| --- | --- | --- | --- |
| KARU901 | ContractShape (extended) | name / key | `contract 'X' is a calculation and declares no input; add input: <Entity>` (rule, command handler alike) / `contract 'X' is a command handler; a command handler has no output` (event handler alike) / `contract 'X' is an event handler and declares no event; add event: <Event>` / `contract 'X' is an event handler, which receives its event, not a record; remove input` / `contract 'X' is a rule; only event handlers declare event` |
| KARU921 | HandlerTarget | handler value | `'ApplyPriceChang' is not a contract of feature 'catalogue'; did you mean 'ApplyPriceChange'?` (no suggestion: `. Command handlers: A, B`) / `'PremiumNeedsWarranty' is a rule; handler names a command handler` / `command handler 'ApplyPriceChange' has input 'Catalogue.Product', not 'Catalogue.Brand'` / `'X' is not a contract: there is no feature 'Q'` |
| KARU922 | ContractEvent | contract `event` | `contract 'RecordPriceChange' handles 'ProductRepricd', which is not an event of feature 'catalogue'; did you mean 'ProductRepriced'?` / `contract 'X' handles 'Q.E', but there is no feature 'Q'` |
| KARU923 | EmitsTarget | emits item | `'ProductRepricd' is not an event of feature 'catalogue'; did you mean 'ProductRepriced'?` (no suggestion: `. Events: A, B`) / `command 'X' emits 'Orders.OrderShipped'; a command emits events of its own feature 'catalogue'` / `event 'ProductRepriced' is listed twice` |
| KARU924 | EventPayload | emits item | `event 'ProductRepriced' field 'reason' is neither an input of 'RepriceProduct' nor a field of 'Product'` / `event 'X' field 'price' is int, but 'Product.price' is decimal` (input: `but input 'percent' of 'RepriceProduct' is string`) / `event 'X' field 'brand' cannot be filled from 'Product.brand', a reference; event fields are string, int, decimal, bool, date or datetime` / `event 'X' field 'label' cannot be filled from 'Product.label', which is calculated on read and not stored` |
| KARU925 | SubscriberTarget | on / handler | `'ProductRepricd' is not an event of feature 'catalogue'; did you mean 'ProductRepriced'?` / `there is no feature 'Q'` / `'X' is not a contract of feature 'inventory'; did you mean 'Y'?` / `'IsPremium' is a calculation; a subscriber's handler is an event handler` / `a subscriber's handler is a contract of its own feature 'inventory'; 'Orders.X' is not` |
| KARU926 | SubscriberEvent | handler | `'RecordDiscontinuation' handles 'Catalogue.ProductDiscontinued', not 'Catalogue.ProductRepriced'` / `'RecordPriceChange' is subscribed twice` |
| KARU927 | UnemittedEvent (warning) | event name | `event 'ProductArchived' is not emitted by any command` |

Changed messages:
- KARU807: `command 'Touch' does nothing: a command declares 'transition', 'sets', 'handler' or 'kind'`.
- KARU908: `contract 'X' is not used by any computed field, rules list, command handler or subscriber`. Uses count
  like this: a computed field uses a calculation, a `rules` item a rule, `handler` a command handler and a subscriber
  an event handler.

Payload resolution (KARU924) is checked per (command, emitted event). An input of the same name wins over an entity
field. Allowed fills are the same type, or an enum field into a string event field; id fields and references never
fill. Each problem is reported once per emits item, in event field order.

Implementation side, group 5 (existing codes, new kinds):
- KARU917 names kinds as `calculation`, `rule`, `command handler` and `event handler`:
  `ApplyPriceChange implements contract 'Catalogue.ApplyPriceChange' as an event handler, but the model declares it as
  a command handler`.
- KARU915 shows the same kind name in its parentheses.
- KARU920 messages name the base classes `CommandHandler` and `EventSubscriber`.

### D5. SDK API (`src/Karu.Extensions.Sdk`, group 2)

- `ContractKind { Calculation, Rule, CommandHandler, EventHandler }`. The JSON names are `calculation`, `rule`,
  `commandHandler` and `eventHandler`.
- Command handlers:
  - `interface ICommandHandler { HandlerResult Handle(EntityRecord record, EntityRecord input); }`;
  - `abstract class CommandHandler : ICommandHandler`;
  - `record` holds every field, computed ones included (as for rules), and `input.Entity` is the command's qualified
    name, e.g. `Catalogue.RepriceProduct`.
- `HandlerResult` (immutable):
  - `Ok`, `Set(string field, object? value)` (returns a new result, last set wins, insertion order kept), `Changes`
    (`IReadOnlyList<KeyValuePair<string, object?>>`), `Fail(string? field, string message)`, `Fail(params RuleError[])`,
    `Errors` and `Valid`;
  - a failed result has no changes;
  - values are string, int, decimal, bool, `DateOnly`, `DateTime` (UTC), a reference as `long` or `RecordRef` (its id),
    an enum as string, or null.
- Event subscribers:
  - `interface IEventSubscriber { SubscriberResult Handle(EventRecord e); }` and `abstract class EventSubscriber`. It is
    not named `EventHandler`, which clashes with `System.EventHandler` under implicit usings;
  - `EventRecord` (sealed, read-only): `Event`, `SourceEntity`, `SourceId` (`long`), `Get<T>`, `IsNull`,
    `static FromJson(EntitySchema eventSchema, JsonElement)`, `static Create(schema, sourceEntity, sourceId, values)`
    and `ToJson()`. It wraps an `EntityRecord` on the event schema, so did-you-mean and type errors are the record
    API's.
- `SubscriberResult` (immutable):
  - `Ok`, `Create(string entity, IReadOnlyDictionary<string, object?> values)`,
    `Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null)`, `Fail(string message)`;
  - `Writes` (`IReadOnlyList<SubscriberWrite>`: `CreateWrite(Entity, Values)` or `RunWrite(Command, Id, Input)`),
    `Refusal` and `Valid`. Names may be unqualified (own feature) or qualified.
- `ContractSchema` gains optional last constructor parameters:
  - `IReadOnlyDictionary<string, EntitySchema>? commands`, for a command handler: each command that names it, mapped
    to its input schema (named by the command's qualified name, no id);
  - `SubscriberTargets? targets`, for an event handler: the feature, its entities' schemas, and its custom commands'
    `(entity, input schema)`.

  For an event handler, `Input` is the event's schema: an `EntitySchema` named like the event, with its fields and no
  id. Rule and calculation construction is unchanged.
- Wire format (in `Invocation.cs` beside the existing result):
  - handler input: `{"command":"Catalogue.RepriceProduct","record":{…record wire format…},"input":{"percent":10}}`;
  - subscriber input: `{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"sku":"TV-55","price":110.00,"percent":10}}`;
  - `InvocationResult` keeps "exactly one of value, valid, failure". A valid command-handler outcome adds
    `"changes":{"price":110.00}` (always present, maybe `{}`). A valid event-handler outcome adds
    `"writes":[{"create":"Catalogue.PriceChange","values":{…}},{"run":"Catalogue.X","id":7,"input":{…}}]` (always
    present, maybe `[]`). Names in written results are qualified;
  - an invalid subscriber outcome has exactly one error with field null;
  - `FromJson` rejects `changes` or `writes` on another kind or on an invalid outcome;
  - reference values in `changes` and `values` are JSON integers (ids), not `{id, display}`. Decimals are exact JSON
    numbers, as everywhere.
- New factories `InvocationResult.ForHandler(contract, errors, changes)` and
  `InvocationResult.ForSubscriber(contract, refusal, writes)`, with properties `Changes`
  (`IReadOnlyList<KeyValuePair<string, JsonElement>>`) and `Writes` (`IReadOnlyList<WriteRequest>`, where
  `WriteRequest` is `Create`/`Run` with `JsonElement` values). The engine sees only JSON, never extension objects.

Rejected alternatives:
- Handlers writing through a data context passed in process: not JSON, and not the user's choice.
- Handlers returning the whole record: a handler could then silently overwrite fields it never meant to touch.
- An `EventHandler` base class name: it clashes with `System.EventHandler`.

### D6. Host: mapping, matching, invoking (`src/Karu.Extensions`, group 5)

- `SchemaMap.Contract`:
  - a command handler gets `commands` = every command of the model whose `Handler` is it, mapped to an
    `EntitySchema(command.QualifiedName, inputs)`;
  - an event handler gets `Input` = the event schema and `targets` = its feature's entities (`SchemaMap.Entity`) and
    custom commands;
  - `SchemaMap.Event(EventDef)` maps an event.
- `ContractMatcher`:
  - candidates implement any of the four interfaces;
  - the kind comes from the interface (`ICommandHandler` → command handler, `IEventSubscriber` → event handler);
  - `BaseName` knows `CommandHandler` and `EventSubscriber`;
  - kind names in problems follow D4.
- `SourceLocator` also looks for a `Handle` override.
- `InProcessInvoker.Invoke` switches on the four kinds (no ternary).
  - Command handler:
    - parse `command`, `record` and `input` strictly. A command not in `schema.Commands` is a failure:
      `Contract 'X' was called for command 'C', which does not name it as its handler.`;
    - the record is not flagged for calculations;
    - call `Handle`, then check each error field and change field against the record schema:
      - an unknown field: `the handler reported an error on 'f', which 'E' does not have.` /
        `the handler changed 'prise', which 'Catalogue.Product' does not have.`;
      - the id: `the handler changed 'id', the record id.`;
      - a computed field: `the handler changed 'premium', which is computed.`;
    - convert each value with the field kind (`WireFormat.TryConvert`; a ref takes `long` or `RecordRef` and writes its
      id). A misfit is `the handler set 'price' to a String, but 'price' is decimal.`
  - Event handler:
    - parse the event input strictly. The event must be the contract's;
    - call `Handle`;
    - qualify each write name with the targets' feature;
    - a qualified name of another feature: `a subscriber writes in its own feature 'catalogue' only; it wrote
      'Orders.Order'.`;
    - an unknown entity or a name that is not a custom command: did-you-mean over the targets;
    - unknown value or input names: the record API's did-you-mean message;
    - values convert as for handlers. A refusal becomes `ForSubscriber(contract, refusal, [])`.
  - Every exception stays a failure (`Contract 'X' failed: …`).
- Rejected alternative: checking state fields in the invoker. The SDK schema does not know state machines. The
  engine checks them (D7).

### D7. Command engine: one save scope, then the handler step (`Karu.Data`, groups 3 and 6)

Group 3 is a refactor with no behaviour change. It makes nested writes possible inside one transaction:
- `src/Karu.Data/Records/SaveScope.cs` (internal): `DbConnection`, `DbTransaction`, `Caller`, `Depth` (0 for the
  request), and the shared `SavePipeline`.
- `src/Karu.Data/Records/SavePipeline.cs` (internal) holds the four write cores, moved out of `RecordService` and
  `CommandService`: `Create(scope, entity, body)`, `Update(scope, entity, id, body)`, `Delete(scope, entity, id)` and
  `Run(scope, command, id, input)`.
  - They never commit, roll back or read back.
  - They return `WriteOutcome(Status, long? Id, IReadOnlyList<FieldError> Errors)`, where Status is Ok, Invalid,
    NotFound, NotAvailable or Referenced.
  - The unique-violation mapping moves around each write statement inside the core.
- `RecordService` and `CommandService` keep their public signatures. Each call opens a connection and a transaction,
  builds the scope, calls the core, then commits and reads back on Ok, or rolls back and maps the outcome to today's
  result types. `RecordService.Create/Update/Delete` gain an optional last parameter `Caller? caller = null`
  (`Caller.Unrestricted` when null), which later serves `$user` in nested runs. `ApiEndpoints` passes the caller.
  `CommandService`'s `BeforeWrite` seam stays and runs inside the core.
- Gate: every existing Data, provider and Runtime test passes unchanged.

Group 6 adds the handler step to the cores. The order inside the transaction is add-extension-sdk D8 with steps 4a–4d
inserted:
1. Live check, input and field validation, availability, references: unchanged.
2. Proposed record (create: values + defaults, id null; update: stored + body; command: stored + `sets` + transition;
   delete: the stored record).
3. Stored calculations, then the rules (entity, then command), as today. Errors return Invalid. The handler is not
   called.
4. Handler (when the command has one; the explicit create/update/delete command's handler on standard actions):
   - a. Invoke with the record from `RecordCalculations.ForRules` (every field) and the input record (validated input
     values; `{}` for standard commands). A failure throws `ExtensionFailedException(handler, failure)`. Errors become
     `FieldError(field, "handler", message)` in handler order, and the result is Invalid.
   - b. Check each change in the engine:
     - a state field (`the handler changed 'status', a state field; state fields change only through transition.`);
     - a delete handler with any change (`a delete handler cannot change the record; it changed 'name'.`);
     - field rules via `FieldRules.ValidateFields` on a body of the changed fields (`the handler set 'price' to -1:
       Price must be at least 0.`);
     - a reference that is not live (`the handler set 'brand' to 99: Brand 99 does not exist.`).

     Each is an `ExtensionFailedException` naming the handler.
   - c. Overlay the changes on the proposed record and on the write values. Recalculate the stored calculations.
   - d. When there was at least one change, run the entity's rules again. Their errors return Invalid, with code
     `rule`.
5. Write (insert / update / guarded update / soft delete).
6. Events (group 8): `scope.Pipeline.Events.Fire(scope, command, entity, id, input, written)`.
7. Return Ok with the id. The public wrapper commits and reads back.

`DeleteResult` gains status `Invalid` (with errors). `ApiEndpoints` maps it to 422, the only runtime change of
group 6. The entry condition for building the proposed record widens from "computed fields or rules" to "computed
fields, rules, a handler, or emits", so the existing fast path stays unchanged when none are present.

Why rules before the handler: they guard work such as a refund call (the pilot's `IssueRefund`). Why the entity's rules
again afterwards: entity rules must hold for every stored record. The command's rules are not run again; they guard
the request, not the result.

### D8. Event dispatcher (`src/Karu.Data/Events/EventDispatcher.cs`, group 8)

- `Fire(scope, command, entity, id, input, written)`. For each event of `command.Emits` in order:
  - Payload: for each event field, the command input of that name if declared, else the `written` value. `written` is
    the record as written: the proposed record plus handler changes plus stored calculations plus the new id; for a
    delete, the record before the delete. Enum values become strings. The source is `entity.QualifiedName` and `id`.
    It is serialised with `EventRecord`'s wire format.
  - Depth: the request's events are level 1, so a scope at depth d fires level d + 1. Firing at level 6 throws
    `ExtensionFailedException(<subscriber whose write fired it>, "events nest deeper than 5 levels: A → B → … ")`,
    with the chain of event names.
  - For each `model.SubscribersOf(event)` in order:
    - invoke it. A failure throws `ExtensionFailedException(subscriber, failure)`;
    - a refusal returns `[FieldError(null, "subscriber", refusal)]`;
    - otherwise apply its writes in order through the pipeline cores with `scope.Nested()` (depth + 1, same connection,
      transaction and caller).

      A create converts the JSON values to a data-API body: `WireFormat.Read` → typed → the body JSON of
      `CommandService.ToNode`, moved to a shared internal `BodyJson`. A run passes the input the same way.

      A non-Ok outcome returns one `FieldError(null, "subscriber", message)`:
      - create: `Catalogue.RecordPriceChange could not create Price change: <error messages joined with a space>`;
      - run: `Catalogue.X could not run <Command label> on <Entity label> <id>: <messages>`.
- Any returned error makes the emitting core return Invalid with those errors. Nothing is written, because the public
  wrapper rolls back the whole request. On PostgreSQL a unique violation aborts the transaction. The core catches it,
  returns the error and touches the connection no more, so the rollback is the only next statement on either
  provider.
- Subscriber writes need no role check: the cores never check roles (`ApiEndpoints` does).
- Wiring:
  - `SavePipeline` creates the dispatcher with the same model and invoker;
  - a model with no events needs no invoker for this;
  - a command with `emits` but no subscribers fires without any invoker call;
  - a model with subscribers or handlers and no invoker throws `InvalidOperationException` on first use, like
    calculations (`RecordCalculations.Require` grows to cover handlers and subscribers).
- Rejected: dispatching after the write but before availability rechecks, or batching all subscribers before any
  write. Depth-first, in declaration order, is the order an author reads in YAML.

### D9. Test helpers (`src/Karu.Extensions.Testing`, group 7)

```csharp
var host = ExtensionTestHost.Load("<model folder>", typeof(ApplyPriceChange).Assembly);
var product = host.Record("Catalogue.Product", new() { ["price"] = 200.00m });
var input = host.Input("Catalogue.RepriceProduct", new() { ["percent"] = -12.5m });
HandlerOutcome h = host.Handle("Catalogue.RepriceProduct", product, input);   // Changes, Errors
var e = host.Event("Catalogue.ProductRepriced", sourceId: 7, new() { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m });
SubscriberOutcome s = host.Dispatch("Catalogue.RecordPriceChange", e);       // Writes, Refusal
```

- `Handle` finds the command's handler. A command without one throws `ExtensionTestException`.
- `Changes` holds typed values (decimal, long for references).
- `Writes` are `CreateWrite` and `RunWrite` with typed values.
- Everything goes through `InProcessInvoker` and JSON. A failure throws `ExtensionTestException` with the failure
  text.

### D10. Sample (group 9)

`samples/backoffice/features/catalogue/catalogue.app.yaml`:

```yaml
  PriceChange:                              # after Category
    fields:
      product: { ref: Product, required: true }
      price:   { type: decimal, required: true, min: 0, precision: 12, scale: 2 }
      percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 }

contracts:                                  # appended
  ApplyPriceChange:  { kind: commandHandler, input: Product }
  RecordPriceChange: { kind: eventHandler, event: ProductRepriced }

commands:                                   # appended after DiscontinueProduct
  RepriceProduct:
    on: Product
    availableWhen: { status: Active }
    input: { percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 } }
    handler: ApplyPriceChange
    emits: ProductRepriced

events:
  ProductRepriced: { fields: { sku: string, price: decimal, percent: decimal } }

subscribers:
  - { on: ProductRepriced, handler: RecordPriceChange }

permissions:                                # appended
  PriceChange:    { read: [Manager] }
  RepriceProduct: [Manager]
```

- `extensions/Catalogue.Extensions/ApplyPriceChange.cs` sets
  `price = Math.Round(price * (100 + percent) / 100, 2, MidpointRounding.AwayFromZero)`.
- `RecordPriceChange.cs` returns `Create("PriceChange", { product = SourceId, price, percent })`.
- `Catalogue.Extensions.Tests` gains tests through `Handle` and `Dispatch`.
- Choices that keep sample-derived tests stable:
  - `RepriceProduct` is available for Active products only, so Draft rows keep `["update", "PublishProduct"]` and
    Discontinued rows keep their actions. Only Active rows for Manager gain `RepriceProduct`;
  - `PriceChange` has no navigation entry and no `catalogue.ui.yaml` change ("touches the application model only").
    It is reachable through its computed default pages and the data API;
  - `PriceChange` has no create, update or delete permissions, so only the subscriber writes it;
  - entity order keeps Product first.
- Migration: `dotnet run --project src/Karu.Cli -- migrations add samples/backoffice add_price_change` writes
  `0003_add_price_change.sql` for both dialects (a new table `catalogue_price_change` with a foreign key to
  `catalogue_product`) and the snapshot. 0001 and 0002 stay byte-identical. The new scripts are copied to the provider
  golden folders that hold 0001 and 0002.
- Stated limit: a repriced product has price-change rows, so deleting it is refused as referenced (409). This is
  intended and documented in the SDK README.

### D11. Sample-based test fixes (group 9 owns them)

Changing the sample moves these assertions:
- `PilotModelTests`: entities, contracts and commands lists;
- the provider and runtime `SampleMigrationTests` (scripts 0001–0003);
- `CliTests` and `ComputedMigrationTests`. Their rewind helpers must also remove `PriceChange`, the new contracts,
  command, events, subscribers and permissions, and add a third step for `0003`;
- `tests/Karu.Ui.Tests/golden/product-metadata.json`, which gains the `RepriceProduct` action;
- `SampleUiTests` and every sample-based `_actions` assertion on an Active product for a Manager;
- `web/e2e` smoke, actions and fixtures where they assert actions of Active sample products.

Group 9 runs `grep -rn "DiscontinueProduct\|0002_add_premium\|Catalogue.PremiumNeedsWarranty\"\]\|Catalogue.Category\"\]" tests web/e2e`
and fixes each sample-based match. A new e2e test `web/e2e/events.spec.ts` runs against the real runtime: a Manager
reprices an Active product (own SKU prefix) through the input dialog, sees the new price, and the data API holds a
`PriceChange` for that product id.

### D12. ADR-0028 and docs (group 10)

- `docs/adr/0028-same-transaction-event-subscribers.md` follows the MADR layout of 0023–0027 (front matter `status:
  accepted`, `date: 2026-11-02`, `decision-makers: Karthick`; Context and Problem Statement; Decision Drivers;
  Considered Options; Decision Outcome with Consequences; Pros and Cons of the Options; More Information).
  - Options: (1) synchronous subscribers in the command's transaction; (2) in-process subscribers after commit (the
    draft's assumption); (3) a stored event queue (outbox) delivered after commit.
  - Outcome: (1). The consequences cover atomicity, no lost or duplicated events and no idempotency work. They also
    cover longer transactions, coupling (a failing subscriber blocks the command), and no external calls from
    subscribers (their effects cannot roll back).
  - More Information names the outbox as the exit: events written to a platform table in the same transaction,
    delivered after commit with attempt counts and retries, subscribers made idempotent, and the YAML and SDK
    contracts unchanged because events are already JSON (ADR-0005). It amends ADR-0025's sentence on subscribers after
    commit, and relates to ADR-0005, ADR-0023, ADR-0025 and ADR-0027.
- `docs/adr/README.md` gets row 0028 ("Event subscribers run in the command's transaction; the outbox is the exit",
  Accepted).
- Amendment lines (dated 2026-11-02, change add-handlers-and-events):
  - ADR-0005 (the handler and subscriber result shapes on the one invoker);
  - ADR-0023 (handler and emits built on explicit forms);
  - ADR-0025 (subscribers now run in the transaction, ADR-0028; external channel delivery stays after commit).
- `docs/design/pilot-model/README.md`:
  - question 8 is struck through and settled (ADR-0028);
  - the keyword table rows "Commands, state" and "Standard commands" are built;
  - "Extensions" gets contracts and the four kinds;
  - build step 5 is done.
- `docs/design/pilot-model/features/inventory/inventory.app.yaml`: the comment above `subscribers` says they run
  in-process inside the command's transaction (ADR-0028).
- `docs/design/karu-design-plan.md`: the Extension SDK follow-up line covers handlers, events and subscribers.
- `src/Karu.Extensions.Sdk/README.md`:
  - sections for command handlers and event subscribers, with the wire shapes, the effects model and the limits (own
    feature only, no external calls, 5 levels, rollback);
  - the test helpers.

## Risks / Trade-offs

- [A slow or failing subscriber blocks or fails the user's command] → This is intended by ADR-0028: consistency over
  availability. Subscribers are trusted in-process code, and they are kept small (writes only, no I/O).
- [Subscribers that call external systems cannot be rolled back] → Stated limit in ADR-0028 and the SDK README. The
  SDK offers no I/O helpers. External effects go to notifications (after commit, ADR-0027) or the outbox later.
- [Long transactions on SQLite (one writer) when subscribers chain] → Writes only, at most 5 levels, about 5 µs per
  in-process call (spike Q7). Measure later with ADR-0019 targets.
- [Event payload names silently resolving to the wrong source when an input and a field share a name] → The rule is
  fixed (input first) and documented. KARU924 still checks the type of whichever source wins.
- [PostgreSQL aborts the transaction after a unique violation inside a nested write] → The core stops on the first
  database error and the wrapper rolls back (D8). A PostgreSQL test covers "Rollback on PostgreSQL".
- [Refactoring four write paths into one pipeline (group 3) can change behaviour] → Group 3 has no behaviour change.
  The whole existing suite, both providers included, is its gate.
- [The enum `ContractKind` grows while other projects switch on it] → Group 1 adds explicit throwing arms everywhere
  (D2), so no kind is silently mis-mapped between waves.
- [A subscriber may only create records and run custom commands] → It covers the sample and the pilot's stock and
  return subscribers (they run commands such as adjust or reserve on known ids). Updates and deletes of other records
  wait for a data-access change.
- [Deleting a repriced product is refused] → It is referenced by price changes. Documented, and not covered by
  existing sample tests, which never reprice.

## Migration Plan

- A model without `handler`, `emits`, `events` and `subscribers` behaves exactly as before. No migration is needed.
- For the sample: rebuild (`dotnet build Karu.slnx` builds the extension project), then
  `karu migrate samples/backoffice` applies `0003_add_price_change.sql`, a new table. Nothing to roll back beyond
  restoring the previous database copy (SQLite) or schema (PostgreSQL).

## Open Questions

- Whether a subscriber should later run as a named system caller (for `$user` in nested runs) rather than the request's
  caller. It does not change the specs today: the sample uses no `$user`.
- Whether the outbox, when built, is per subscriber (`delivery: afterCommit`) or global. ADR-0028 leaves it to that
  change.
