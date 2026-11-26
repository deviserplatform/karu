# Tasks: add-reference-snapshot

Start after the decision-maker accepts ADR-0034, or answers the open question of design D9.

## Dependency overview

    wave 1:  1 Model: snapshot and refWhen at load (no dependency)
    wave 2:  2 Runtime: reference conditions (after 1)   4 UI metadata and generator (after 1)
    wave 3:  3 Runtime: snapshot copy and read-only (after 2)
    wave 4:  5 Guide (after 3 and 4)   6 Ecommerce sample (after 3 and 4; outside this repository)

Groups 2 and 3 both edit `SavePipeline.cs`, `AggregateWriter.cs` and `CollectionActionStep.cs`, so they run one after the other. Group 4 touches none of their files.

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta specs first.
- Commit each group as `add-reference-snapshot: group <n>`.
- No new NuGet or npm package.
- `samples/backoffice` stays unchanged; test the new keywords with fixture models under `tests/`.
- Run PostgreSQL tests with `KARU_TEST_POSTGRES` set (`Karu.Data.PostgreSql.Tests` throws when it is unset).

## 1. Model: snapshot and refWhen at load

Dependencies: none.

Files:
- `schemas/app.schema.json` (`field`: `snapshot` and `refWhen`; description of the four kinds)
- `src/Karu.Metamodel/FieldDef.cs` (`Snapshot`: path, first reference, source field; `RefWhen`: a `ConditionDef`)
- `src/Karu.Model/MetamodelBuilder.cs` (resolve snapshots after every entity's fields, in dependency order; copy type, constraints and named type; derived `required` (design D2))
- the `FieldOf` path walk, moved from `src/Karu.Data/RowFilters/RowFilterCondition.cs` to a place `Karu.Model` and `Karu.Data` both reference (for example `src/Karu.Metamodel`), with `RowFilterCondition` calling it
- `src/Karu.Model/Rules/FieldRules.cs`, `src/Karu.Model/Rules/ReferenceRules.cs` (KARU339, KARU340), `src/Karu.Model/Rules/CommandRules.cs` (`sets`), `src/Karu.Model/Rules/OwnershipRules.cs`, `src/Karu.Model/Rules/AggregateRules.cs` (collection `key`), `src/Karu.Model/Rules/CollectionCommandRules.cs` (KARU338 accepts snapshots)
- `src/Karu.Model/Diagnostics/Codes.cs` (KARU339, KARU340)
- `tests/Karu.Model.Tests` (fixtures and rules), `tests/Karu.Metamodel.Tests`, `tests/Karu.Cli.Tests` (`migrations check` shows no diff for the "same column" scenario)

- [x] 1.1 Schema and metamodel of design D1, D2 and D5; `SchemaKeywordTests` still passes.
- [x] 1.2 Load checks KARU339 and KARU340 of D1 and D5, with did-you-mean for path segments; the amended KARU338.
- [x] 1.3 Tests: the declaration, use-restriction and type scenarios of `reference-snapshots`, the declaration scenarios of `entity-references`, the amended `collection-commands` scenario; a migration fixture whose ordinary field becomes a snapshot of the same type gives no diff.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Cli.Tests --filter Migration && dotnet run --project src/Karu.Cli -- validate samples/backoffice`

## 2. Runtime: reference conditions

Dependencies: after group 1.

Files:
- `src/Karu.Data/Records/SavePipeline.cs` (`CheckReferences` on create and update, only for a set or changed reference; handler changes in `Handle` step b as 422 `reference` (design D6))
- `src/Karu.Data/Records/AggregateWriter.cs` (`CheckReferences` for new and re-linked items; stored item references for the "changed" test)
- `src/Karu.Data/Records/CollectionActionStep.cs` (the added item; error at the key input)
- `tests/Karu.Data.Sqlite.Tests`, `tests/Karu.Data.PostgreSql.Tests` (same rows), `tests/Karu.Runtime.Tests` (HTTP responses, nested create as a `handler` error)

- [ ] 2.1 Check order of design D7: live, ownership, `refWhen`; on trusted writes too; an unchanged reference is not checked.
- [ ] 2.2 Responses of D6 on every save path in the D3 table.
- [ ] 2.3 Tests: the `entity-references` write scenarios on SQLite and PostgreSQL.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter Reference && dotnet test tests/Karu.Data.PostgreSql.Tests --filter Reference && dotnet test tests/Karu.Runtime.Tests --filter Reference` (PostgreSQL with `KARU_TEST_POSTGRES` set).

## 3. Runtime: snapshot copy and read-only

Dependencies: after group 2.

Files:
- `src/Karu.Data/Records/SavePipeline.cs` (copy in step 1 after the reference checks; update keeps the stored values; handler change of a reference recopies; trusted values kept per field; a different value without a reference change fails the handler (design D3, D4))
- `src/Karu.Data/Records/FieldRules.cs` (the `readOnly` message for snapshot fields)
- `src/Karu.Data/Records/AggregateWriter.cs` (copy for new and re-linked items, one read per reference and collection; unchanged items carry their stored values in `ForHandler` and the rules)
- `src/Karu.Data/Records/CollectionActionStep.cs` (the added item, and the new item of a `change` with `new<Key>`)
- a snapshot reader next to `RecordReader` (one compiled select of the snapshot paths per reference, with the path joins, through the query compiler)
- `tests/Karu.Data.Sqlite.Tests`, `tests/Karu.Data.PostgreSql.Tests`, `tests/Karu.Runtime.Tests`

- [ ] 3.1 The copy of design D3 on every save path in its table, before calculations, rules and the handler, also on the fast path.
- [ ] 3.2 Read-only and trusted values of D4.
- [ ] 3.3 Tests: the copy and read-only scenarios of `reference-snapshots` on SQLite and PostgreSQL, including the golden SQL of the snapshot read.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test Karu.slnx` (with `KARU_TEST_POSTGRES` set).

## 4. UI metadata and generator

Dependencies: after group 1.

Files:
- `src/Karu.Ui/EffectiveUi.cs` (read-only on detail pages and in child grids, absent from create pages)
- `src/Karu.Extensions.Generator/Projection.cs`, `src/Karu.Extensions.Generator/Resolution.cs` (a snapshot field takes the source's C# type across features; one shared enum for a named type)
- `tests/Karu.Ui.Tests`, `tests/Karu.Extensions.Generator.Tests`

- [ ] 4.1 UI metadata of design D8.
- [ ] 4.2 Generator of design D8; an unresolvable snapshot emits nothing and leaves the error to the loader.
- [ ] 4.3 Tests: the UI metadata and generator scenarios of `reference-snapshots`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests && dotnet test tests/Karu.Extensions.Generator.Tests && cd web && npm ci && npm run build && npx playwright test`

## 5. Guide

Dependencies: after groups 3 and 4.

Files:
- `docs/guide/build/entities-and-fields.md` ("References": `refWhen`; a new "Snapshots" section after it)
- `docs/guide/build/commands-and-states.md` (collection commands: snapshot fields need no `fields` entry)

- [ ] 5.1 Document `snapshot` and `refWhen` (codes KARU339 and KARU340) with the sample's order line: when each runs, what trusted code may supply, and when to use a handler instead (values that depend on more than the reference, such as the tax rate).

Test: none (documentation); check the links with `grep -n "](.*\.md" docs/guide/build/entities-and-fields.md docs/guide/build/commands-and-states.md`.

## 6. Ecommerce sample

Dependencies: after groups 3 and 4. The sample lives outside this repository at `../samples/ecommerce`.

Files:
- `../samples/ecommerce/features/sales/sales.app.yaml` (OrderLine `sku`, `name`, `unitPrice`, `taxClass` as snapshots; `refWhen: { status: Active }` on `CartLine.product` and `OrderLine.product`; the `data:` lists of `OpenCart`, `ChangeCart`, `EditOrder` and `PlaceOrder`)
- `../samples/ecommerce/extensions/Ecommerce.Extensions/Commerce.cs` (remove `Carts.Check`; `FromCatalogue` without the status check and the `sku` and `name` copies; `EditOrder` uses `FromLine` for every line)
- `../samples/ecommerce/extensions/Ecommerce.Extensions.Tests/CommerceTests.cs` (the two "unavailable product" tests move to scenarios or HTTP tests on the platform's answer)
- `../samples/ecommerce/features/sales/sales.scenarios.yaml`, `../samples/ecommerce/tests/http_test.py` (the behaviour changes listed in the proposal)

- [ ] 6.1 Replace the C# copy and checks with the keywords; `migrations check` shows no diff; run `karu fmt`.
- [ ] 6.2 Cover the proposal's behaviour changes in scenarios or HTTP tests, following the decision on design D9.
- [ ] 6.3 Record the YAML and C# line counts before and after in this change's proposal.

Test: `cd ../samples/ecommerce && tools/prepare.sh && ./tools/karu fmt --check . && ./tools/karu validate . && ./tools/karu migrations check . && ./tools/karu test . && dotnet test Ecommerce.slnx && python3 tests/http_test.py && python3 tests/http_test.py --postgres && python3 tests/http_test.py --ui`
