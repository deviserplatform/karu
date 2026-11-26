# Tasks: add-declarative-rules-and-filters

Start after the decision-maker accepts ADR-0037, or answers the open questions of design D5.

## Dependency overview

    wave 1:  1 Field operand (no dependency)
    wave 2:  2 YAML rules (after 1)   3 YAML row filters (after 1)
    wave 3:  4 Guide (after 2 and 3)   5 Ecommerce sample (after 2 and 3; outside this repository)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta specs first.
- Commit each group as `add-declarative-rules-and-filters: group <n>`.
- No new NuGet or npm package.
- `samples/backoffice` stays unchanged; test the new forms with fixture models under `tests/`.

## 1. Field operand in conditions

Dependencies: none.

Files:
- `schemas/app.schema.json` (`fieldRef` definition, `compare.value` `oneOf`)
- `src/Karu.Metamodel/ConditionDef.cs` (`FieldRef`), `src/Karu.Metamodel/ConditionEvaluator.cs`
- `src/Karu.Model/MetamodelBuilder.cs` (build the operand), `src/Karu.Model/Rules/QueryRules.cs` and the condition checks of the field-condition and command rules (KARU339), `src/Karu.Model/Diagnostics/Codes.cs`
- `src/Karu.Data/Query/QueryResolver.cs` (column-to-column compare and joins), `src/Karu.Data/Query/ParamPruning.cs`, `src/Karu.Data/Query/UserFilters.cs`
- `web/src/app/core/conditions.ts`
- `tests/shared/condition-cases.json` (field-operand cases), `tests/Karu.Metamodel.Tests/ConditionEvaluatorTests.cs`, `tests/Karu.Model.Tests` (KARU339 fixtures), `tests/Karu.Data.Sqlite.Tests/ConditionParityTests.cs`, `tests/Karu.Data.PostgreSql.Tests/ConditionParityTests.cs`, `web/e2e/conditions.spec.ts`

- [ ] 1.1 Schema and metamodel: `{ field: <path> }` as a comparison value; the operators and type pairs of design D1; KARU339.
- [ ] 1.2 Evaluators: C#, SQL (both providers) and browser, with the empty-side rule.
- [ ] 1.3 Tests: the field-conditions and named-queries scenarios; the shared cases in all four evaluators.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter Condition && dotnet test tests/Karu.Data.PostgreSql.Tests --filter Condition && cd web && npm ci && npm run build && npx playwright test e2e/conditions.spec.ts` (PostgreSQL with `KARU_TEST_POSTGRES` set).

## 2. Rules in YAML

Dependencies: after group 1.

Files:
- `schemas/app.schema.json` (`rules` items `oneOf` name and `rule` map, on entities and commands)
- `src/Karu.Metamodel` (the rule reference: a contract name or `RuleDef`), `src/Karu.Model/MetamodelBuilder.cs`, `src/Karu.Model/Rules/ContractRules.cs` and `src/Karu.Model/Rules/CommandRules.cs` (KARU904)
- `src/Karu.Data/Records/RecordRules.cs` (evaluate `RuleDef`), `src/Karu.Data/Records/SavePipeline.cs`, `src/Karu.Data/Records/AggregateWriter.cs` (no invoker needed for YAML-only rules)
- `src/Karu.Scenarios` (rule provenance by YAML rule name)
- `tests/Karu.Model.Tests` (fixtures), `tests/Karu.Data.Sqlite.Tests` (rule behaviour), `tests/Karu.Data.PostgreSql.Tests` (same responses), `tests/Karu.Cli.Tests` (a scenario expecting a YAML rule)

- [ ] 2.1 Schema, metamodel and load checks of design D2.
- [ ] 2.2 Runtime: YAML rules beside contract rules in list order, entity then command, on root and child records.
- [ ] 2.3 Tests: the business-rules scenarios, on SQLite and PostgreSQL.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter Rule && dotnet test tests/Karu.Data.PostgreSql.Tests --filter Rule && dotnet test tests/Karu.Cli.Tests --filter Scenario`

## 3. Row filters in YAML

Dependencies: after group 1.

Files:
- `schemas/app.schema.json` (`rowFilter` `oneOf` name and map)
- `src/Karu.Metamodel` (`EntityDef` row filter: a contract name or a condition with staff roles), `src/Karu.Model/MetamodelBuilder.cs`, `src/Karu.Model/Rules/RowFilterRules.cs` (KARU909 messages)
- `src/Karu.Data/RowFilters/RowFilterSource.cs` (staff and `System` bypass, AND with ownership)
- `tests/Karu.Model.Tests` (fixtures), `tests/Karu.Data.Sqlite.Tests/RowFilterQueryTests.cs`, `tests/Karu.Data.Sqlite.Tests/RowFilterGoldenSqlTests.cs`, `tests/Karu.Data.PostgreSql.Tests` (same rows), `tests/Karu.Runtime.Tests` (list, lookup and 404 over HTTP)

- [ ] 3.1 Schema, metamodel and load checks of design D3.
- [ ] 3.2 Runtime: the condition on every read path and write check, staff and `System` see every record, no invoker.
- [ ] 3.3 Tests: the row-filters scenarios, on SQLite and PostgreSQL; the golden SQL of an entity with a YAML filter.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter RowFilter && dotnet test tests/Karu.Data.PostgreSql.Tests --filter RowFilter && dotnet test tests/Karu.Runtime.Tests --filter RowFilter`

## 4. Guide

Dependencies: after groups 2 and 3.

Files:
- `docs/guide/build/entities-and-fields.md` ("Writing conditions": the field operand)
- `docs/guide/build/commands-and-states.md` ("Business rules" and "Row filters": the YAML forms first, the C# contracts for what they cannot express)
- `docs/guide/build/queries-and-reports.md` (the field operand in `where`)

- [ ] 4.1 Document the three forms with the sample's examples, and where the line to C# is (arithmetic, lookups, loops).

Test: none (documentation); check the links with `grep -n "](.*\.md" docs/guide/build/commands-and-states.md`.

## 5. Ecommerce sample

Dependencies: after groups 2 and 3. The sample lives outside this repository at `../samples/ecommerce`.

Files:
- `../samples/ecommerce/features/catalogue/catalogue.app.yaml` (YAML `rowFilter` on Product and rule on Stock; remove the two contracts)
- `../samples/ecommerce/extensions/Ecommerce.Extensions/Commerce.cs` (remove `VisibleProducts`, `ValidStock` and `Commerce.Staff`), and their unit tests

- [ ] 5.1 Replace the two contracts with YAML; the scenarios and HTTP tests pass unchanged; run `karu fmt`.
- [ ] 5.2 Record the YAML and C# line counts before and after in this change's proposal.

Test: `cd ../samples/ecommerce && tools/prepare.sh && ./tools/karu fmt --check . && ./tools/karu validate . && ./tools/karu migrations check . && ./tools/karu test . && dotnet test Ecommerce.slnx && python3 tests/http_test.py`
