# Tasks: add-handler-child-collections

## Dependency overview

    wave 1:  1 SDK records, results and wire form (no dependency)
    wave 2:  2 Runtime: handler records, collection changes, handler data (after 1)
    wave 3:  3 Testing host, docs (after 2)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta specs first.
- Commit each group as `add-handler-child-collections: group <n>`.
- No new NuGet or npm package. No model change.
- Backend gate, from the repository root: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test Karu.slnx`. Set `KARU_TEST_POSTGRES` when the dev container runs.

## 1. SDK records, results and wire form

Dependencies: none.

Files:
- `src/Karu.Extensions.Sdk/Schemas.cs`, `EntityRecord.cs`, `HandlerResult.cs`
- `src/Karu.Extensions/SchemaMap.cs`, `InProcessInvoker.cs`
- `tests/Karu.Extensions.Tests/ChildCollectionTests.cs`

- [x] 1.1 `EntitySchema.Collections` and `FindCollection`; a collection name cannot repeat a field name.
- [x] 1.2 `EntityRecord.Children` / `HasChildren`, plus collection arrays in `FromJson`, `Create` and `WriteTo`.
- [x] 1.3 `HandlerResult.SetChildren` / `CollectionChanges`; `ChildEffects.TryWrite` / `Read`.
- [x] 1.4 `SchemaMap.Entity(entity, model)`; command-handler contracts use it.
- [x] 1.5 The invoker checks collection changes and writes them into `changes`.

Test: `dotnet test tests/Karu.Extensions.Tests --filter FullyQualifiedName~ChildCollectionTests`

## 2. Runtime

Dependencies: after group 1.

Files:
- `src/Karu.Data/Records/SavePipeline.cs`, `AggregateWriter.cs`, `RecordCalculations.cs`, `HandlerData.cs`
- `tests/shared/HandlerChildScenarios.cs` (linked into both data test projects)
- `tests/Karu.Data.Sqlite.Tests/HandlerDataTests.cs`, `tests/Karu.Data.PostgreSql.Tests/HandlerChildCollectionTests.cs`

- [x] 2.1 Handler records carry their collections (`AggregateWriter.ForHandler`, `RecordCalculations.ToEntityRecord`).
- [x] 2.2 Collection changes are validated, checked by child rules, merged into the plan and written with audit, for create, update and custom commands. Delete handlers cannot change collections.
- [x] 2.3 Handler data query rows carry children; `Create` accepts collection arrays.
- [x] 2.4 Scenarios: read and replace, readonlyWhen bypass, child-rule rollback, invalid item, nested create with children, create/update handlers.

Test: `dotnet test tests/Karu.Data.Sqlite.Tests --filter FullyQualifiedName~HandlerChild` and the PostgreSQL project with `KARU_TEST_POSTGRES`.

## 3. Testing host and docs

Dependencies: after group 2.

Files:
- `src/Karu.Extensions.Testing/ExtensionTestHost.cs`, `HandlerOutcome.cs`
- `tests/Karu.Extensions.Generator.Tests/DataHandlerGenerationTests.cs`
- `docs/guide/build/extensions.md`, `docs/guide/build/entities-and-fields.md`, `src/Karu.Extensions.Sdk/README.md`

- [x] 3.1 `ExtensionTestHost.Record` builds roots with children; `HandlerOutcome.CollectionChanges` / `Children`.
- [x] 3.2 Generator test: a handler on an aggregate root compiles and reads children untyped.
- [x] 3.3 Guide and SDK README sections.
- [x] 3.4 `AlterDiff` adopts an existing required root reference as the owner column (`src/Karu.Data/Migrations/AlterDiff.cs`, `tests/Karu.Data.Tests/Migrations/ChildTableMigrationTests.cs`, `tests/Karu.Cli.Tests/AggregateMigrationsTests.cs`, `docs/guide/build/migrations.md`).

Test: `dotnet test tests/Karu.Extensions.Generator.Tests` and the ecommerce sample's `dotnet test Ecommerce.slnx`.
