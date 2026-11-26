# Tasks: add-record-ownership

## Dependency overview

    wave 1:  1 Schema, metamodel and model rules (no dependency)
    wave 2:  2 Runtime (after 1)   3 UI metadata (after 1)
    wave 3:  4 Guide (after 2)     5 Ecommerce sample (after 2 and 3; outside this repository)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta specs first.
- Commit each group as `add-record-ownership: group <n>`.
- No new NuGet or npm package. No UI or infrastructure model change, and no SQL migration.
- `samples/backoffice` stays unchanged. Platform tests pin it, so ownership is tested with fixture and code-built models.

## 1. Schema, metamodel and model rules

Dependencies: none.

Files:
- `schemas/app.schema.json` (the entity key `ownership`)
- `src/Karu.Metamodel/EntityDef.cs` (`OwnershipDef`, `EntityDef.Ownership`, `IsOwnerField`)
- `src/Karu.Model/MetamodelBuilder.cs` (build the ownership; the owner field is read-only)
- `src/Karu.Model/Rules/OwnershipRules.cs` (new), `src/Karu.Model/Rules/ModelRules.cs`, `src/Karu.Model/Rules/AccessRules.cs` (the staff roles), `src/Karu.Model/Rules/CommandRules.cs` (KARU335), `src/Karu.Model/Rules/SqlQueryRules.cs` (KARU822)
- `src/Karu.Model/Diagnostics/Codes.cs` (KARU332 to KARU335)
- `tests/Karu.Model.Tests/OwnershipRuleTests.cs` (new)

- [x] 1.1 Schema: `ownership: { field, via, staff }` on an entity, with no other keys; `SchemaKeywordTests` still pass.
- [x] 1.2 Metamodel: `OwnershipDef(Field, Via, Staff)` on `EntityDef`, checked in the constructor (the field is a declared string field, or the via field a declared reference); the builder makes the owner field read-only.
- [x] 1.3 Rules: KARU332, KARU333, KARU334 and KARU335 as in design D1 and D4; undeclared and System staff roles through the existing role check; KARU822 counts ownership as a filter.
- [x] 1.4 Tests: each code at its key; a valid `field` and `via` fixture's metamodel; KARU822 for a sql query over an owned entity and for an unneeded `unfiltered`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Metamodel.Tests && dotnet run --project src/Karu.Cli -- validate samples/backoffice`

## 2. Runtime

Dependencies: after group 1.

Files:
- `src/Karu.Data/RowFilters/Ownership.cs` (new), `src/Karu.Data/RowFilters/RowFilterSource.cs`
- `src/Karu.Data/Records/SavePipeline.cs` (create stamp, handler change check, reference checks), `src/Karu.Data/Records/AggregateWriter.cs` (child-row references), `src/Karu.Data/Records/FieldRules.cs` (the `readOnly` message)
- `tests/Karu.Data.Sqlite.Tests/OwnershipTests.cs` (new), `tests/Karu.Data.PostgreSql.Tests/` (the same cases when `KARU_TEST_POSTGRES` is set)

- [x] 2.1 `Ownership.For(model, entity, caller)`: the condition of design D3; `RowFilterSource.For` ANDs it with the contract's condition.
- [x] 2.2 Create: the owner field is stamped from the caller, or taken from the body in a trusted scope; no identity is `required`; a sent owner is `readOnly` with the ownership message.
- [x] 2.3 A handler change to the owner field fails the request.
- [x] 2.4 References to owned records (root fields, child-row fields, command inputs) are checked against the caller's ownership condition outside trusted scopes.
- [x] 2.5 Tests: the scenarios of the record-ownership spec on SQLite, and on PostgreSQL when it is configured.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Runtime.Tests`

## 3. UI metadata

Dependencies: after group 1.

Files:
- `src/Karu.Ui/EffectiveUi.cs`
- `tests/Karu.Ui.Tests/OwnershipUiTests.cs` (new)

- [x] 3.1 The owner field is read-only on detail pages and left out of create sections.
- [x] 3.2 Test: the record-ownership UI scenario.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests`

## 4. Guide

Dependencies: after group 2.

Files:
- `docs/guide/build/commands-and-states.md` (an "Owned records" section beside "Row filters")
- `docs/guide/build/extensions.md` (handler data: ownership of submitted references is checked by the platform)
- `docs/guide/build/queries-and-reports.md` (KARU822 counts ownership)

- [x] 4.1 Document `ownership` with the customer and payment examples, the identity, staff, create stamping, references, and the new codes.

Test: none (documentation); check the links with `grep -n "](.*\.md" docs/guide/build/commands-and-states.md`.

## 5. Ecommerce sample

Dependencies: after groups 2 and 3. The sample lives outside this repository at `../samples/ecommerce` and consumes packed packages.

Files:
- `../samples/ecommerce/features/customers/customers.app.yaml`, `../samples/ecommerce/features/sales/sales.app.yaml`
- `../samples/ecommerce/extensions/Ecommerce.Extensions/Commerce.cs`, `../samples/ecommerce/extensions/Ecommerce.Extensions.Tests/CommerceTests.cs`
- the sample's scenarios and `tests/http_test.py` where they assert removed handler messages

- [ ] 5.1 `ownership:` on Customer, Cart, Order and PaymentAttempt; remove the `OwnCustomer`, `OwnCart`, `OwnOrder` and `OwnPayment` row filters, `RegisterOwner`, `PreserveOwner`, `Commerce.Owned`, and the owner and own-profile checks in the cart, order and payment handlers.
- [ ] 5.2 Record the line counts before and after in this change's proposal.

Test: `cd ../samples/ecommerce && tools/prepare.sh && ./tools/karu validate . && ./tools/karu migrations check . && ./tools/karu test . && dotnet test Ecommerce.slnx && python3 tests/http_test.py`
