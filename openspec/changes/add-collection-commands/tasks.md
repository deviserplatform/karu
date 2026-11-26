# Tasks: add-collection-commands

## Dependency overview

    wave 1:  1 Schema, metamodel, derived input and model rules (no dependency)
    wave 2:  2 Unique collection keys (after 1)   5 UI metadata (after 1)
    wave 3:  3 Collection actions (after 2)
    wave 4:  4 Handlers see the proposed collection (after 3)
    wave 5:  6 Guide (after 4 and 5)   7 Ecommerce sample (after 4 and 5; outside this repository)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta specs first.
- Commit each group as `add-collection-commands: group <n>`.
- No new NuGet or npm package. No UI or infrastructure model change.
- `samples/backoffice` stays unchanged. Test the new keys with fixture models under `tests/`.

## 1. Schema, metamodel, derived input and model rules

Dependencies: none.

Files:
- `schemas/app.schema.json` (`key` on a collection entry; `collection` with `name`, `action`, `merge`, `fields` on a command)
- `src/Karu.Metamodel/ChildCollectionDef.cs` (`Key`), `src/Karu.Metamodel/CollectionActionDef.cs` (new), `src/Karu.Metamodel/CommandDef.cs` (`Collection`; a custom command with only `collection` is accepted)
- `src/Karu.Model/MetamodelBuilder.cs` (reads both keys; derives the input of design D4)
- `src/Karu.Model/Rules/CollectionCommandRules.cs` (new: KARU337, KARU338 and the derived input), `src/Karu.Model/Rules/ModelRules.cs`, `src/Karu.Model/Rules/CommandRules.cs` (shape counts `collection`; no input checks on a collection command), `src/Karu.Model/Diagnostics/Codes.cs`
- `tests/Karu.Metamodel.Tests/CollectionActionMetamodelTests.cs` (new), `tests/Karu.Model.Tests/CollectionCommandTests.cs` (new), and the shape and allowed-keys messages in existing tests

- [x] 1.1 Schema and metamodel types. The builder sets `Key` and `Collection`.
- [x] 1.2 Derived input (design D4): order, constraints, requiredness, labels, and `new<Key>` on change.
- [x] 1.3 KARU337 (design D2) and every KARU338 case of design D3, each at its key.
- [x] 1.4 Tests: the declaration, merge, fields and derived input scenarios, and each KARU337 and KARU338 case.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests --filter CollectionCommand`

## 2. Unique collection keys

Dependencies: after group 1.

Files:
- `src/Karu.Data/Records/AggregateWriter.cs` (`Validate`: `duplicateKey` on the proposed collection)
- `tests/shared/CollectionKeyScenarios.cs` (new, linked into both providers), `tests/Karu.Data.Sqlite.Tests/CollectionKeyTests.cs`, `tests/Karu.Data.PostgreSql.Tests/CollectionKeyTests.cs` (new), both test `.csproj` files

- [x] 2.1 The duplicate check of design D2 on create, update and handler collection changes. A handler's duplicate is an extension failure.
- [x] 2.2 Tests: the "Unique keys in a collection" scenarios on SQLite and PostgreSQL, plus a collection without a key that still accepts duplicates.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter CollectionKey && dotnet test tests/Karu.Data.PostgreSql.Tests --filter CollectionKey`

## 3. Collection actions

Dependencies: after group 2.

Files:
- `src/Karu.Data/Records/CollectionActionStep.cs` (new; not `CollectionAction.cs`, which would hide the metamodel enum of that name: finds the item and builds the replace-semantics array of design D5 b)
- `src/Karu.Data/Records/SavePipeline.cs` (`RunOnce`: the step of design D5 after availability; the plan reaches the write for commands without a handler)
- `tests/shared/CollectionCommandScenarios.cs` (new, linked into both providers), `tests/Karu.Data.Sqlite.Tests/CollectionCommandTests.cs`, `tests/Karu.Data.PostgreSql.Tests/CollectionCommandTests.cs` (new), both test `.csproj` files

- [x] 3.1 Add, change and remove, with `merge`, `new<Key>`, `notFound` and `duplicateKey` at the key input.
- [x] 3.2 The collection `readonlyWhen` (409), validation, child calculations and rules, with errors of the touched item at its input.
- [x] 3.3 Write and audit: child entries and one `Command` entry; `emits` fire; an idempotent replay adds nothing (a collection command cannot be idempotent: KARU338 and `CommandDef.Idempotent` refuse it).
- [x] 3.4 Tests: the add, change, remove and "follow the collection rules" scenarios on SQLite and PostgreSQL.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter CollectionCommand && dotnet test tests/Karu.Data.PostgreSql.Tests --filter CollectionCommand`

## 4. Handlers see the proposed collection

Dependencies: after group 3.

Files:
- `src/Karu.Data/Records/SavePipeline.cs` (`Aggregates.ForHandler` gets the action's plan; the handler's `SetChildren` wins through `AggregateWriter.Merge`)
- `src/Karu.Data/Records/AggregateWriter.cs` (`fields:` items: fields left out are not required before the handler; a handler that leaves them unset is an extension failure)
- `tests/shared/CollectionCommandScenarios.cs` (`HandlerChildScenarios.cs` stays unchanged: its order lines have no key on purpose, because its create handler merges duplicate products)

- [x] 4.1 The handler record of design D6, and the write of the action's plan or the handler's.
- [x] 4.2 Tests: the "Handlers see the proposed collection" scenario, "Collection command reads the proposed lines", and a `fields:` handler that leaves a required field unset.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter "CollectionCommand|HandlerChild" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "CollectionCommand|HandlerChild"`

## 5. UI metadata

Dependencies: after group 1.

Files:
- `tests/Karu.Ui.Tests/RecordActionUiTests.cs` (derived inputs in action metadata and in the effective UI command)
- `src/Karu.Ui/EffectiveUi.cs` only if a derived input needs its child label passed through

- [ ] 5.1 Tests: the "Change item input" scenario; the effective UI command shows the same inputs.
- [ ] 5.2 Run the renderer tests. No renderer change is expected, because the inputs are ordinary command inputs.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests && cd web && npm ci && npm run build && npx playwright test`

## 6. Guide

Dependencies: after groups 4 and 5.

Files:
- `docs/guide/build/entities-and-fields.md` (collection `key`), `docs/guide/build/commands-and-states.md` ("Collection commands"), `docs/guide/build/extensions.md` (what a handler of a collection command sees)

- [ ] 6.1 Document `key`, `duplicateKey`, the three actions, `merge`, `fields`, `new<Key>`, KARU337 and KARU338.

Test: none (documentation).

## 7. Ecommerce sample

Dependencies: after groups 4 and 5. The sample lives outside this repository at `../samples/ecommerce`.

Files:
- `../samples/ecommerce/features/sales/sales.app.yaml`, `../samples/ecommerce/features/sales/sales.scenarios.yaml`
- `../samples/ecommerce/extensions/Ecommerce.Extensions/Commerce.cs`, `../samples/ecommerce/extensions/Ecommerce.Extensions.Tests/CommerceTests.cs`, `../samples/ecommerce/tests/http_test.py`, `../samples/ecommerce/tests/ui_test.cjs` if the cart actions change

- [ ] 7.1 The changes of design D8.
- [ ] 7.2 Record the line counts before and after, and the behaviour changes, in this change's proposal.

Test: `cd ../samples/ecommerce && tools/prepare.sh && ./tools/karu validate . && ./tools/karu migrations check . && ./tools/karu test . && dotnet test Ecommerce.slnx && python3 tests/http_test.py && python3 tests/http_test.py --postgres`
