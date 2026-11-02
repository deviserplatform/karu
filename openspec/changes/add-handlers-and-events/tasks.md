# Tasks: add-handlers-and-events

## Dependency overview

```text
wave 1:  1 Schema keywords, codes, metamodel     2 SDK contracts and wire shapes     3 Save scope refactor (no behaviour change)
wave 2:  4 Model rules for handlers, events, subscribers (after 1)     5 Host: schema map, matching, invoker (after 1, 2)
wave 3:  6 Command engine: handler step (after 3, 5)     7 Test helpers (after 5)
wave 4:  8 Event dispatcher (after 6)
wave 5:  9 Sample, migrations, sample-based tests, e2e (after 4, 7, 8)     10 ADR-0028 and docs (after 8)
```

How the requested plan groups map to these groups:
- schema and metamodel: groups 1 and 4;
- SDK contracts: groups 2, 5 and 7;
- command engine integration: groups 3 and 6;
- event dispatcher: group 8;
- sample and ADR: groups 9 and 10.

The large themes are split so that each group fits one subagent session. Groups in one wave own disjoint files and
test files, so they can run in parallel worktrees. Only group 9 runs Playwright. `web/src` does not change.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change. Do not edit anything under
  `openspec/`.
- Add no NuGet or npm package. Test projects keep their current packages. Production code uses only the .NET shared
  framework.
- No branching, loops or thresholds in YAML. Logic lives in C# extension classes.
- Commit as `add-handlers-and-events: group <n>`.
- Backend gate, run before reporting done. Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md):
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test Karu.slnx`.
  Every group must leave the full suite green, not only its own project, with no PostgreSQL test skipped.
- Until group 9, `samples/backoffice` (YAML, extensions, `migrations/`) and the committed golden SQL files stay
  byte-identical. Earlier groups test on code-built models or on their own fixture folders.
- Warnings are errors (`Directory.Build.props`). New constructor and method parameters are optional and go last, so
  other projects compile untouched. Every switch or ternary on a `ContractKind` names each kind explicitly (design D2).
- A test project that holds fixture extension projects under its own folder excludes them from its own build
  (`<Compile Remove="fixtures/**" /> <None Remove="fixtures/**" /> <EmbeddedResource Remove="fixtures/**" />`). It
  builds them through `<ProjectReference Include="fixtures/.../X.csproj" ReferenceOutputAssembly="false" />`, as
  `tests/Karu.Extensions.Tests` and `tests/Karu.Runtime.Tests` already do.
- PostgreSQL tests use the existing `[PostgresFact]` of their project. Server-free tests are plain `[Fact]`.
- Give `dotnet test` and git merges a timeout of 600 s. They are slow on /mnt/d.

## 1. Schema keywords, codes and metamodel

Files:
- `schemas/app.schema.json`: contract kinds and `event`, `required: [kind]`; command `handler` and `emits`; top-level
  `events` (`definitions/event`) and `subscribers` (design D1).
- `src/Karu.Model/Diagnostics/Codes.cs`: KARU921–927 with doc comments (D4), and the 9xx summary comment extended
  (`921-927 handlers, events and subscribers`). Update the KARU807 and KARU908 doc comments. Later groups only use
  them.
- `src/Karu.Metamodel/ContractDef.cs`, `CommandDef.cs`, `FeatureDef.cs`, `AppModel.cs`, and the new `EventDef.cs`
  (D2).
- `src/Karu.Model/MetamodelBuilder.cs`: events, subscribers, `handler`, `emits` and `event`.
- Throwing arms for the new kinds (D2): `src/Karu.Extensions/SchemaMap.cs`, `ContractMatcher.cs`, `MatchProblem.cs`.
  Only the kind mapping changes there; group 5 replaces the arms.
- Tests:
  - `tests/Karu.Model.Tests/CommandLoadingTests.cs`: `CommandKeys` gains `, handler, emits`, and the top-level keys
    message gains `, events, subscribers`. The `cmd-schema-handler`, `cmd-schema-emits` and `cmd-schema-events` rows
    switch to the D1 replacement keys `uses`, `notify` and `ports`. Rewrite those three fixtures and their
    `expected.txt`.
  - Grep `tests/` for `Allowed keys: entities` and `Allowed keys: on, kind` and update every other match.
  - `tests/Karu.Model.Tests/ContractSchemaTests.cs`: the "Unknown kind" assertion ends with
    `Use one of: calculation, rule, commandHandler, eventHandler`.
  - `tests/Karu.Model.Tests/EventSchemaTests.cs` (new), with fixtures `tests/Karu.Model.Tests/fixtures/evt-valid/`
    and `evt-schema-ref-type/` (each with `expected.txt`):
    - `evt-valid`: catalogue with Product, `ApplyPriceChange` and `RecordPriceChange` contracts, a `RepriceProduct`
      command with input `percent`, handler and `emits`, the event `ProductRepriced`, and the subscriber. Every
      contract is used and every event emitted, so group 4 finds no diagnostic.
    - `evt-schema-ref-type`: the event field `product: ref`.
  - `tests/Karu.Metamodel.Tests/HandlerEventMetamodelTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Metamodel.Tests`,
then the backend gate.

- [ ] 1.1 Add the D1 schema keywords and switch the three fixtures. Verify:
      - `SchemaKeywordTests` passes (same five files, no forbidden keyword);
      - `CommandLoadingTests` passes with the new key lists;
      - "Handler not supported yet" (the `uses` key, with `handler` and `emits` in the allowed-keys list) holds;
      - `evt-schema-ref-type` reports a schema error at `ref` listing the six types (domain-events "Reference type in
        an event");
      - "Unknown kind" lists the four kinds.
- [ ] 1.2 Add the D2 metamodel types with their constructor guards. Verify in `HandlerEventMetamodelTests` on
      code-built defs:
      - a command handler with an output throws;
      - an event handler without an event throws;
      - a custom command with only a handler builds, and one with only `emits` throws;
      - `AppModel.SubscribersOf` returns subscribers in manifest order, then declaration order, across two features.

      Verify that `dotnet build Karu.slnx` compiles with the throwing arms and no other edits outside this group's
      files.
- [ ] 1.3 Build events, subscribers, `handler`, `emits` and `event` in `MetamodelBuilder`. Verify on `evt-valid`:
      - "Handler contract loads";
      - "Event handler contract loads";
      - "Events load" (fields in order);
      - the metamodel part of "Subscriber in another feature" on a two-feature code fixture or a second folder
        `evt-two-features/`.

## 2. SDK contracts and wire shapes

Files (`src/Karu.Extensions.Sdk` only, design D5):
- `Schemas.cs`: the SDK `ContractKind` gains `CommandHandler` and `EventHandler`. `ContractSchema` gains the optional
  `commands` and `targets` parameters, and `SubscriberTargets` is new.
- `Contracts.cs`: `ICommandHandler`, `CommandHandler`, `IEventSubscriber`, `EventSubscriber`.
- `HandlerResult.cs`, `SubscriberResult.cs` (with `SubscriberWrite`, `CreateWrite`, `RunWrite`) and `EventRecord.cs`
  (all new).
- `Invocation.cs`: handler and subscriber input writers and readers, `ForHandler`, `ForSubscriber`, `Changes`,
  `Writes`, `WriteRequest`, strict `FromJson` for the new shapes, and four-way kind names.
- `README.md` is not touched here (group 10).
- Tests: `tests/Karu.Extensions.Tests/HandlerWireTests.cs`, `SubscriberWireTests.cs` and `EventRecordTests.cs` (all
  new). They use code-built schemas from `TestSchemas.cs`, extended only by new members.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Tests`, then the backend gate.

- [ ] 2.1 Add the base classes and `HandlerResult`. Verify:
      - `Set` keeps insertion order, and the last set of a field wins;
      - `Fail` has no changes;
      - the extension-sdk scenario "Command handler implementation" holds on a test handler (price `100.00`, percent
        `10` gives one change, price `110.00`).
- [ ] 2.2 Add `EventRecord` and `SubscriberResult`. Verify:
      - "Read an event" (price `110.00m`, source id 7);
      - a misspelt event field gets the record API's did-you-mean message;
      - `Fail` has no writes;
      - writes keep their order.
- [ ] 2.3 Add the wire shapes. Verify:
      - "Handler outcome round trip" (`changes` holds the JSON number text `1137.49`, and write → read → write gives
        identical text);
      - the same round trip for a subscriber outcome with one create and one run;
      - the existing rule round trip is unchanged;
      - `FromJson` rejects `changes` on a rule, `writes` on an invalid outcome, and a refused subscriber outcome with a
        field error;
      - a reference change is written as a JSON integer.

## 3. Save scope refactor (no behaviour change)

Files (design D7, first part):
- `src/Karu.Data/Records/SaveScope.cs`, `SavePipeline.cs`, `WriteOutcome.cs` and `BodyJson.cs` (all new).
- `src/Karu.Data/Records/RecordService.cs`, `src/Karu.Data/Commands/CommandService.cs`: thin wrappers over the
  pipeline cores. Public signatures stay, plus an optional `Caller? caller = null` on `Create`, `Update` and `Delete`.
- `src/Karu.Runtime/ApiEndpoints.cs`: pass the caller to `Create`, `Update` and `Delete`.
- Tests: `tests/Karu.Data.Sqlite.Tests/Records/SaveScopeTests.cs` (new, uses the existing `InternalsVisibleTo`).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests && dotnet test tests/Karu.Runtime.Tests`
(with `KARU_TEST_POSTGRES` set), then the backend gate.

- [ ] 3.1 Move the four write paths into `SavePipeline` cores that take a `SaveScope` and return a `WriteOutcome`. Map
      unique violations per statement. Verify that every existing test in Karu.Data.Tests, both provider test projects
      and Karu.Runtime.Tests passes unchanged, including `CommandService`'s `BeforeWrite` concurrency tests.
- [ ] 3.2 Verify in `SaveScopeTests` with code-built models:
      - two creates in one scope commit together;
      - a scope rolled back after a successful core create leaves no row;
      - a nested scope (`Nested()`) shares the connection and transaction and has depth + 1;
      - a core never commits.

## 4. Model rules for handlers, events and subscribers

Files:
- `src/Karu.Model/Rules/EventRules.cs` (new): KARU921–927 (design D4).
- `src/Karu.Model/Rules/ContractRules.cs`: KARU901 for the new kinds, kind-dependent `input`, the KARU908 uses and
  message.
- `src/Karu.Model/Rules/CommandRules.cs`: KARU807 counts `handler`, with the new message.
- `src/Karu.Model/Rules/NameRules.cs` (`CheckEvent`, D3), `src/Karu.Model/Rules/UiRules.cs` (pages against events) and
  `src/Karu.Model/Rules/ModelRules.cs` (call order).
- Tests:
  - `tests/Karu.Model.Tests/EventRuleTests.cs` and `HandlerRuleTests.cs` (both new), with fixtures
    `tests/Karu.Model.Tests/fixtures/hnd-*` and `evt-*`, one per scenario, each with `expected.txt`;
  - update the KARU908 message in `ContractRuleTests.cs`, and the KARU807 message in `RuleTargetTests.cs` and
    `fixtures/ext-rules-only/expected.txt` (grep `does nothing`).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [ ] 4.1 Contract shapes. Verify:
      - "Handler with an output" and "Event handler with an input";
      - a calculation without `input` gets KARU901 at the name;
      - "Unknown event" for a contract's `event` (KARU922 did-you-mean).
- [ ] 4.2 `handler` on commands. Verify:
      - "Handler names a rule", "Handler on another entity" and "Misspelt handler";
      - commands "Command that does nothing" and "Rules only", with the new KARU807 message;
      - a handler-only custom command loads (commands "Receive stock", model part, on a code fixture `hnd-receive-stock/`).
- [ ] 4.3 Events and `emits`. Verify:
      - "Event named like a command" (KARU505), "Misspelt event", "Event of another feature" and `listed twice`;
      - "Field from neither input nor record", "Type differs" and "Status as text";
      - a reference field and a field that is calculated on read and not stored both give KARU924;
      - "Declared but never emitted" (KARU927).
- [ ] 4.4 Subscribers. Verify:
      - "Subscriber in another feature" (no diagnostic);
      - "Handler for another event", "Unknown event" (KARU925), `subscribed twice`, and a handler of another feature;
      - "Event handler without subscriber" (KARU908);
      - `evt-valid` loads with no diagnostic;
      - the generic `expected.txt` fixture test passes for every new fixture.

## 5. Host: schema map, matching, invoker

Files (`src/Karu.Extensions`, design D6):
- `SchemaMap.cs`, `ContractMatcher.cs`, `MatchProblem.cs` (replace group 1's throwing arms), `SourceLocator.cs`,
  `InProcessInvoker.cs`.
- Tests:
  - `tests/Karu.Extensions.Tests/HandlerInvokerTests.cs` and `HandlerMatchingTests.cs` (both new);
  - a new fixture model `tests/Karu.Extensions.Tests/fixtures/handlers/` with the extension project
    `extensions/Handlers.Extensions/` (classes `ApplyPriceChange`, `RecordPriceChange` and deliberate failure
    classes);
  - a second fixture `handlers-mismatch/` for wrong kind and unusable classes;
  - both projects referenced from `tests/Karu.Extensions.Tests/Karu.Extensions.Tests.csproj` like the existing
    fixtures.

  The existing fixtures `good`, `mismatch` and `twin` stay unchanged.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Tests && dotnet test tests/Karu.Cli.Tests`,
then the backend gate.

- [ ] 5.1 Map handler and event-handler contracts (`commands`, the event schema, `targets`). Verify in
      `HandlerInvokerTests` on the `handlers` fixture's metamodel: the schema of `ApplyPriceChange` lists every command
      that names it, with its inputs, and the event handler's targets hold its feature's entities and custom commands
      only.
- [ ] 5.2 Match the new kinds. Verify:
      - "Subscriber class for a command handler" (KARU917 wording of D4);
      - KARU920 for a `CommandHandler` without attribute;
      - KARU915 naming `(command handler)`;
      - the KARU917 source line points at the `Handle` method (from the PDB);
      - `karu validate tests/Karu.Extensions.Tests/fixtures/handlers` prints `model is valid`.
- [ ] 5.3 Invoke handlers. Verify:
      - "Change on an unknown field", plus changes to `id` and to a computed field (failures with the D6 messages);
      - a value of the wrong type;
      - an error on an unknown field;
      - a call for a command that does not name the handler;
      - "Two commands share a handler" (command name and only that command's inputs);
      - an exception becomes a failure.
- [ ] 5.4 Invoke subscribers. Verify:
      - "Create in another feature" and "Unknown field in a create";
      - running a name that is not a custom command;
      - a refusal gives `valid: false` with one field-null error;
      - writes come back qualified and in order;
      - an event input for another event is a failure.

## 6. Command engine: handler step

Files:
- `src/Karu.Data/Records/SavePipeline.cs` (steps 4a–4d of design D7), `RecordCalculations.cs` (`Require` covers
  handlers), `DeleteResult.cs` (status `Invalid`), `RecordService.cs` (delete mapping).
- `src/Karu.Runtime/ApiEndpoints.cs`: `DeleteStatus.Invalid` → 422 with the errors.
- Tests:
  - `tests/Karu.Data.Sqlite.Tests/Records/HandlerTests.cs` and `tests/Karu.Data.PostgreSql.Tests/Records/HandlerTests.cs`
    (both new). They use code-built models and an `InProcessInvoker` bound to test handler classes in the test
    project;
  - `tests/Karu.Runtime.Tests/HandlerApiTests.cs` (new), with fixture `tests/Karu.Runtime.Tests/fixtures/handlers/`
    and its extension project `extensions/Runtime.Handlers/`, referenced from `Karu.Runtime.Tests.csproj`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests && dotnet test tests/Karu.Runtime.Tests`
(with `KARU_TEST_POSTGRES` set), then the backend gate.

- [ ] 6.1 Custom commands with a handler. Verify on SQLite:
      - "Rules guard the handler" and "Handler sees sets and input";
      - "Reprice an active product" (code-built Product and a test reprice handler);
      - "Changed record breaks an entity rule";
      - "Handler refuses" (422 `handler`, nothing written);
      - commands "Receive stock" (handler-only command).
- [ ] 6.2 Engine checks of changes. Verify "Handler sets the state field", "Change breaks a field rule" (log text of D7
      step 4b), a reference to a missing record, and that stored calculations are recalculated from the changed price.
- [ ] 6.3 Standard commands. Verify "Create handler fills a field", an update handler, "Delete handler refuses"
      (`DeleteStatus.Invalid`, product still live), and that a delete handler's change is an extension failure.
- [ ] 6.4 Verify "Reprice on PostgreSQL" (price `1137.49`, response equal to SQLite) and a refused handler leaving no
      change, in the PostgreSQL `HandlerTests`. Verify through `HandlerApiTests`:
      - 200, 422 `handler` and 500 `extensionFailed` (the body without the failure text, the log with it) on the
        command endpoint;
      - 422 on `DELETE` with the handler error.

## 7. Test helpers for handlers and subscribers

Files: `src/Karu.Extensions.Testing/ExtensionTestHost.cs` (`Input`, `Handle`, `Event`, `Dispatch`),
`HandlerOutcome.cs` and `SubscriberOutcome.cs` (new). Tests: `tests/Karu.Extensions.Testing.Tests/HandlerHelperTests.cs`
(new) over the group 5 fixture `tests/Karu.Extensions.Tests/fixtures/handlers` and its assembly.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Testing.Tests`, then the backend gate.

- [ ] 7.1 Add `Input` and `Handle`. Verify:
      - a reprice of price `200.00` by `-12.5` returns one change, `175.00` (the shape of "Unit test of a handler" on
        the fixture);
      - an input built with a misspelt name gets the did-you-mean message;
      - a command without a handler throws `ExtensionTestException`.
- [ ] 7.2 Add `Event` and `Dispatch`. Verify:
      - one create write with typed values (the shape of "Unit test of a subscriber" on the fixture);
      - a refusal;
      - a failure throws with the failure text.

## 8. Event dispatcher

Files:
- `src/Karu.Data/Events/EventDispatcher.cs` and `EventPayload.cs` (both new, design D8).
- `src/Karu.Data/Records/SavePipeline.cs`: step 6, and nested writes through `scope.Nested()`.
- `RecordCalculations.cs`: `Require` covers subscribers.
- Tests:
  - `tests/Karu.Data.Sqlite.Tests/Events/EventDispatchTests.cs` and
    `tests/Karu.Data.PostgreSql.Tests/Events/EventDispatchTests.cs` (both new), on code-built models with test
    subscriber classes;
  - `tests/Karu.Runtime.Tests/EventApiTests.cs` (new), with fixture `tests/Karu.Runtime.Tests/fixtures/events/` and
    its extension project `extensions/Runtime.Events/`, referenced from `Karu.Runtime.Tests.csproj`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests && dotnet test tests/Karu.Runtime.Tests`
(with `KARU_TEST_POSTGRES` set), then the backend gate.

- [ ] 8.1 Payload and firing. Verify:
      - "Payload of ProductRepriced" (source, input-first resolution, value after the handler);
      - a delete fills from the record before the delete;
      - "Plain update fires nothing" and "Refused command fires nothing";
      - events fire once each, in `emits` order.
- [ ] 8.2 Dispatch and writes. Verify:
      - "Price change recorded with the reprice" (a code-built PriceChange);
      - "Write through the pipeline" (message `… could not create Price change: Price is required.`);
      - "Command run by a subscriber" (the `notAvailable` message wrapped);
      - subscribers run in model order across two features.
- [ ] 8.3 Rollback and nesting. Verify:
      - "Subscriber throws" (500, nothing stored, the log holds `boom`), "Subscriber refuses" and "Two levels";
      - "Events nested too deep" (the log names the chain and 5 levels);
      - "Rollback on PostgreSQL" with a unique violation in a subscriber write: equal responses and no rows on either
        provider.
- [ ] 8.4 Verify through `EventApiTests` the 200, 422 `subscriber` and 500 `extensionFailed` bodies on the command
      endpoint, and that a subscriber's write fired by a `kind: create` command emits on `POST /api/data`.

## 9. Sample, migrations, sample-based tests and end-to-end

Files:
- `samples/backoffice/features/catalogue/catalogue.app.yaml` (design D10).
- `samples/backoffice/extensions/Catalogue.Extensions/ApplyPriceChange.cs` and `RecordPriceChange.cs` (new).
- `samples/backoffice/extensions/Catalogue.Extensions.Tests/CatalogueExtensionTests.cs`.
- `samples/backoffice/migrations/{sqlite,postgresql}/0003_add_price_change.sql` and `model-snapshot.json`, plus copies
  in the provider golden folders that hold 0001/0002.
- The sample-based tests of design D11.
- `tests/Karu.Runtime.Tests/SampleEventApiTests.cs` (new).
- `web/e2e/events.spec.ts` (new), plus the `web/e2e` files that assert Active sample products' actions.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice`,
the backend gate, then `cd web && npm ci && npm run build && npx playwright test`.

- [ ] 9.1 Write the sample YAML and the two extension classes, and generate migration 0003 with
      `dotnet run --project src/Karu.Cli -- migrations add samples/backoffice add_price_change`. Verify:
      - `karu validate samples/backoffice` prints `model is valid` (no KARU908 or KARU927 warning);
      - 0001 and 0002 are byte-identical;
      - both 0003 scripts create `catalogue_price_change`.
- [ ] 9.2 Add sample extension tests in `Catalogue.Extensions.Tests`: "Unit test of a handler" (`200.00` by `-12.5`
      gives `175.00`), "Unit test of a subscriber", and the AwayFromZero rounding of a midpoint. Verify they pass.
- [ ] 9.3 Fix every sample-based assertion of D11 (run the grep in D11). Verify:
      - metamodel "Pilot contracts built" and "Pilot handler, event and subscriber built" in `PilotModelTests`;
      - the CLI rewind tests produce 0001, 0002 and 0003 byte for byte;
      - the provider and runtime `SampleMigrationTests` apply three scripts;
      - commands "Draft product for a manager" still holds (`["update", "PublishProduct"]`).
- [ ] 9.4 Add `SampleEventApiTests` on the real sample. Verify:
      - "Reprice an active product" and "Price change recorded with the reprice";
      - "Changed record breaks an entity rule" (`950.00` with warrantyMonths 6);
      - "Refused command fires nothing" (a Draft product, 409);
      - "Reprice on PostgreSQL" against the PostgreSQL data source.
- [ ] 9.5 Add `web/e2e/events.spec.ts`. A Manager reprices an Active product (own SKU prefix) by 10 percent through the
      input dialog and sees the new price, and the data API then holds one `PriceChange` for that product id. Fix the
      e2e assertions on Active sample rows. Verify the full Playwright run passes in both viewport projects.

## 10. ADR-0028 and docs

Files (design D12):
- `docs/adr/0028-same-transaction-event-subscribers.md` (new) and `docs/adr/README.md`.
- Amendment lines in `docs/adr/0005-in-process-extensions.md`, `0023-standard-commands-and-conditions.md` and
  `0025-multi-step-approvals.md`.
- `docs/design/pilot-model/README.md` and `docs/design/pilot-model/features/inventory/inventory.app.yaml` (comment
  only).
- `docs/design/karu-design-plan.md` (Extension SDK follow-up line).
- `src/Karu.Extensions.Sdk/README.md`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests` (the pilot-model folder must still load
as it did; `PilotModelTests` reads only the sample), then check every relative link in the changed docs with
`grep -o "]([^)]*)" <file>` against the files on disk.

- [ ] 10.1 Write ADR-0028 in the MADR layout of ADR-0023–0027 with the three options and the outbox exit, and add row
      0028 to `docs/adr/README.md`. Verify:
      - the front matter matches the other ADRs (`status: accepted`, `date: 2026-11-02`, `decision-makers:
        Karthick`);
      - the index row links to the file;
      - the ADR names the outbox in More Information as the future exit.
- [ ] 10.2 Add the dated amendment lines to ADR-0005, ADR-0023 and ADR-0025. ADR-0025's line says subscribers now run
      in the transaction (ADR-0028) and external channel delivery stays after commit. Verify each line names change
      add-handlers-and-events.
- [ ] 10.3 Update the pilot-model README (question 8 settled with a link to ADR-0028, keyword table, build step 5 done),
      the `inventory.app.yaml` comment, and the design-plan follow-up line. Verify with a grep that no doc still says
      subscribers run after the command commits, except as the rejected option in ADR-0028.
- [ ] 10.4 Extend the SDK README:
      - command handlers and event subscribers, with an example of each from the sample;
      - the wire shapes;
      - the effects model;
      - the limits: own feature only, no external calls, 5 levels, rollback, and deleting a repriced product is
        refused;
      - `Handle` and `Dispatch` in the test helpers.

      Verify that the code snippets compile against the SDK: copy them into a scratch console project that references
      `src/Karu.Extensions.Sdk`, build it, then delete it.
