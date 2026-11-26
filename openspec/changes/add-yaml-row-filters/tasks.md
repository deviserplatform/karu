# Tasks: add-yaml-row-filters

Start after the decision-maker accepts ADR-0037, or answers the open question of design D4.

## Dependency overview

    wave 1:  1 YAML row filters (no dependency)
    wave 2:  2 Guide (after 1)   3 Ecommerce sample (after 1; outside this repository)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta spec first.
- Commit each group as `add-yaml-row-filters: group <n>`.
- No new NuGet or npm package.
- `samples/backoffice` stays unchanged; test the new form with fixture models under `tests/`.

## 1. Row filters in YAML

Dependencies: none.

Files:
- `schemas/app.schema.json` (`rowFilter` `oneOf` name and map)
- `src/Karu.Metamodel` (`EntityDef` row filter: a contract name or a `RowFilterDef`), `src/Karu.Model/MetamodelBuilder.cs`, `src/Karu.Model/Rules/RowFilterRules.cs` (KARU909 messages)
- `src/Karu.Data/RowFilters/RowFilterSource.cs` (staff and `System` bypass, AND with ownership)
- `tests/Karu.Model.Tests` (fixtures), `tests/Karu.Data.Sqlite.Tests/RowFilterQueryTests.cs`, `tests/Karu.Data.Sqlite.Tests/RowFilterGoldenSqlTests.cs`, `tests/Karu.Data.PostgreSql.Tests` (same rows), `tests/Karu.Runtime.Tests` (list, lookup and 404 over HTTP)

- [ ] 1.1 Schema, metamodel and load checks of design D1.
- [ ] 1.2 Runtime of design D2: the condition on every read path and write check, staff and `System` see every record, no invoker.
- [ ] 1.3 Tests: the row-filters scenarios, on SQLite and PostgreSQL; the golden SQL of an entity with a YAML filter.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter RowFilter && dotnet test tests/Karu.Data.PostgreSql.Tests --filter RowFilter && dotnet test tests/Karu.Runtime.Tests --filter RowFilter` (PostgreSQL with `KARU_TEST_POSTGRES` set).

## 2. Guide

Dependencies: after group 1.

Files:
- `docs/guide/build/commands-and-states.md` ("Row filters": the YAML form first, the C# contract for filters that need code)

- [ ] 2.1 Document the YAML form with the sample's example, how it combines with ownership, and when to use a contract instead.

Test: none (documentation); check the links with `grep -n "](.*\.md" docs/guide/build/commands-and-states.md`.

## 3. Ecommerce sample

Dependencies: after group 1. The sample lives outside this repository at `../samples/ecommerce`.

Files:
- `../samples/ecommerce/features/catalogue/catalogue.app.yaml` (YAML `rowFilter` on Product; remove the `VisibleProducts` contract)
- `../samples/ecommerce/extensions/Ecommerce.Extensions/Commerce.cs` (remove `VisibleProducts` and `Commerce.Staff`), and their unit tests

- [ ] 3.1 Replace the contract with YAML; the scenarios and HTTP tests pass unchanged; run `karu fmt`.
- [ ] 3.2 Record the YAML and C# line counts before and after in this change's proposal.

Test: `cd ../samples/ecommerce && tools/prepare.sh && ./tools/karu fmt --check . && ./tools/karu validate . && ./tools/karu migrations check . && ./tools/karu test . && dotnet test Ecommerce.slnx && python3 tests/http_test.py`
