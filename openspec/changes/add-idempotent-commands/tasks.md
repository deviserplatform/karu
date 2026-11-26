# Tasks: add-idempotent-commands

## Dependency overview

    wave 1:  1 Schema, metamodel and model rules (no dependency)   2 Platform table (no dependency)
    wave 2:  3 Runtime replay handling (after 1 and 2)   4 Count expectation (after 1)
    wave 3:  5 Guide (after 3 and 4)   6 Ecommerce sample (after 3 and 4; outside this repository)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta specs first.
- Commit each group as `add-idempotent-commands: group <n>`.
- No new NuGet or npm package. No UI or infrastructure model change.
- `samples/backoffice` stays unchanged.

## 1. Schema, metamodel and model rules

Dependencies: none.

Files:
- `schemas/app.schema.json` (`idempotent` on a command)
- `src/Karu.Metamodel/CommandDef.cs` (`Idempotent`), `src/Karu.Model/MetamodelBuilder.cs`
- `src/Karu.Model/Rules/CommandRules.cs`, `src/Karu.Model/Diagnostics/Codes.cs` (KARU336)
- `tests/Karu.Model.Tests/IdempotentCommandTests.cs` (new)

- [x] 1.1 Schema and metamodel; the builder sets `Idempotent`.
- [x] 1.2 KARU336: on a `kind` command; no such input; not a string; not required.
- [x] 1.3 Tests: the declaration scenarios and each KARU336 case at `idempotent`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests --filter IdempotentCommand`

## 2. Platform table

Dependencies: none.

Files:
- `src/Karu.Data.Sqlite/migrations/sqlite/0006_command_requests.sql`, `src/Karu.Data.PostgreSql/migrations/postgresql/0006_command_requests.sql` (new), `src/Karu.Data.Sqlite/SqlitePlatformSql.cs`, `src/Karu.Data.PostgreSql/PostgreSqlPlatformSql.cs`
- `src/Karu.Data/Platform/PlatformQueries.cs`, `src/Karu.Data/Platform/PlatformContracts.cs` (table, columns, insert allowlist)
- `docs/design/platform-tables.md`
- `tests/Karu.Data.Sqlite.Tests/PlatformMigrationAcceptanceTests.cs`, `tests/Karu.Data.PostgreSql.Tests/PlatformMigrationAcceptanceTests.cs`

- [x] 2.1 The table of design D5 on both dialects, registered as script 6.
- [x] 2.2 Tests: the migration lists include `0006_command_requests.sql`; the unique constraint holds.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter PlatformMigration && dotnet test tests/Karu.Data.PostgreSql.Tests --filter PlatformMigration`

## 3. Runtime replay handling

Dependencies: after groups 1 and 2.

Files:
- `src/Karu.Data/Commands/CommandRequestStore.cs` (new), `src/Karu.Data/Records/SavePipeline.cs`, `src/Karu.Data/Approvals/ApprovalRuntimeContext.cs` (enables the store)
- `tests/shared/IdempotentScenarios.cs` (new, linked into both providers), `tests/Karu.Data.Sqlite.Tests/IdempotentCommandTests.cs`, `tests/Karu.Data.PostgreSql.Tests/IdempotentCommandTests.cs` (new)

- [x] 3.1 `CommandRequestStore`: find by (command, record, key) and insert, in the scope's transaction.
- [x] 3.2 `SavePipeline.Run`: the replay check of design D3; store the row after a successful run.
- [x] 3.3 Tests: the idempotent-commands scenarios on SQLite and PostgreSQL, including no audit entry on a replay and 404 for another user's record before the key is read.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests --filter IdempotentCommand`

## 4. Count expectation

Dependencies: after group 1.

Files:
- `schemas/scenarios.schema.json`, `src/Karu.Model/Rules/ScenarioRules.cs`, `src/Karu.Scenarios/ScenarioExpectations.cs`
- `tests/Karu.Model.Tests/` (scenario rule cases), `tests/Karu.Cli.Tests/` (a `karu test` fixture with a passing and a failing count)

- [x] 4.1 Schema and rule (entity names resolve; values are whole numbers).
- [x] 4.2 Evaluation with the expected and actual numbers in the mismatch.
- [x] 4.3 Tests: the count scenarios.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests --filter Scenario && dotnet test tests/Karu.Cli.Tests --filter Scenario`

## 5. Guide

Dependencies: after groups 3 and 4.

Files:
- `docs/guide/build/commands-and-states.md` ("Idempotent commands"), `docs/guide/build/scenario-tests.md` (`count`), `docs/guide/build/extensions.md` (handlers need no replay logic)

- [x] 5.1 Document `idempotent`, replays, reused keys, failed runs, KARU336 and `count`.

Test: none (documentation).

## 6. Ecommerce sample

Dependencies: after groups 3 and 4. The sample lives outside this repository at `../samples/ecommerce`.

Files:
- `../samples/ecommerce/features/sales/sales.app.yaml`, a generated migration that drops `checkoutKey`, `../samples/ecommerce/features/sales/sales.scenarios.yaml` (a replay scenario with `count`)
- `../samples/ecommerce/extensions/Ecommerce.Extensions/Commerce.cs`, `../samples/ecommerce/extensions/Ecommerce.Extensions.Tests/CommerceTests.cs`, `../samples/ecommerce/tests/http_test.py`

- [ ] 6.1 The changes of design D8.
- [ ] 6.2 Record the line counts before and after in this change's proposal.

Test: `cd ../samples/ecommerce && tools/prepare.sh && ./tools/karu validate . && ./tools/karu migrations check . && ./tools/karu test . && dotnet test Ecommerce.slnx && python3 tests/http_test.py`
