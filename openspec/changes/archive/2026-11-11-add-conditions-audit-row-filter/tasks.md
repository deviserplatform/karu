# Tasks: add-conditions-audit-row-filter

## Dependency overview

```text
wave 1:  1 Schema, metamodel, builder, codes     2 Condition evaluator and shared cases     3 Audit tables and writer
wave 2:  4 Model rules (after 1)   5 Row filter SDK and loading (after 1)   6 UI metadata (after 1)
         7 Renderer: conditions, requiredWhen, read-only fields (after 2)
wave 3:  8 Save pipeline: requiredWhen and field readonlyWhen (after 1, 2)   9 Row filter in the query resolver (after 2, 5)
wave 4:  10 Row filter on the API: reads and hidden writes (after 8, 9)   11 Audit in the write pipeline (after 3, 8)
wave 5:  12 Sample, migration 0005, sample tests, smoke and docs (after 4, 6, 7, 10, 11)
wave 6:  13 Integration only (after 12)
```

The groups of one wave own disjoint files and test files (design D15), so they can run in parallel worktrees. Groups 7
and 12 run the Playwright gate, each the only web group of its wave; the parent runs both gates after every merged
wave. Group 7 tests against mocks that follow design D12/D13 and today's backend output.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change, plus AGENTS.md. Do not edit
  anything under `openspec/`.
- Add no NuGet or npm package. Add no UI YAML keyword. Add to `schemas/app.schema.json` only the keywords of design
  D2 (group 1).
- Commit as `add-conditions-audit-row-filter: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full
  suite green, not only its own project. PostgreSQL cases must run, not skip.
- Frontend gate, for groups 7 and 12: `cd web && npm ci && npm run build && npx playwright test`.
- `samples/backoffice` stays unchanged until group 12. Earlier groups test on code-built models or their own fixture
  folders (for example `tests/<Project>/fixtures/field-conditions-*`, `row-filter-*`).
- Existing snapshots, migration scripts, goldens, metadata and record JSON of models without the new keywords must
  stay byte-identical.
- With warnings as errors, new enum members and constructor parameters must keep other projects compiling: add
  explicit arms (throwing where the behaviour belongs to a later group), and keep new parameters optional.
- Give `dotnet test`, the Playwright run and git merges a timeout of 600 s.

## 1. Schema, metamodel, builder and diagnostic codes

Files:
- `schemas/app.schema.json` (design D2).
- `src/Karu.Metamodel`: `FieldDef.cs` (`RequiredWhen`, `ReadonlyWhen`), `EntityDef.cs` (`RowFilter`),
  `ContractDef.cs` (`ContractKind.RowFilter`, `FilteredEntity`, `HasInput`).
- `src/Karu.Model/MetamodelBuilder.cs` (field conditions in the post-pass, entity `rowFilter`, contract `entity`) and
  `src/Karu.Model/Diagnostics/Codes.cs` (KARU319, KARU324, KARU909 with doc comments, design D4).
- Explicit throwing arms for the metamodel `ContractKind.RowFilter` wherever the compiler or a two-way ternary maps
  kinds (expected: `src/Karu.Extensions/SchemaMap.cs`, `ContractMatcher.cs`, `MatchProblem.cs`; check
  `src/Karu.Data/Approvals/ApprovalEngine.cs` and `src/Karu.Model/Extensions/ExtensionLoader.cs`). Only the arm.
- Tests: `tests/Karu.Model.Tests/FieldConditionSchemaTests.cs`, `RowFilterSchemaTests.cs`, `FieldConditionLoadingTests.cs`
  (new) with fixtures `tests/Karu.Model.Tests/fixtures/field-conditions-valid/` and `row-filter-valid/`;
  `tests/Karu.Model.Tests/ContractSchemaTests.cs` (the "Unknown kind" enum list); `tests/Karu.Metamodel.Tests/FieldConditionMetamodelTests.cs`
  (new).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests && dotnet build Karu.slnx`,
then the backend gate.

- [x] 1.1 Extend the schema per design D2. Verify in the schema tests that `requiredWhen` and `readonlyWhen` accept
      every condition form, a misspelt key inside them gives a positioned schema error, `rowFilter` and
      `{ kind: rowFilter, entity: Product }` load, "Unknown kind" lists the six kinds (extension-loading delta), and
      `SchemaKeywordTests` still passes.
- [x] 1.2 Add the metamodel members of design D3. Verify in `FieldConditionMetamodelTests`: conditions on fields,
      `RowFilter` on the entity, a rowFilter `ContractDef` with `FilteredEntity` and no output, constructor refusals
      for input-less or output-carrying row filters, existing defs unchanged, and the layer boundary test.
- [x] 1.3 Build them from YAML. Verify "Tax number for business customers" and "Price of active products"
      (metamodel shape) and "Products for the caller's role" (Product's row filter `Catalogue.ProductsForRole`, without
      extensions) in `FieldConditionLoadingTests` on the fixtures.
- [x] 1.4 Add the codes and the throwing kind arms. Verify `dotnet build Karu.slnx` passes and the full backend gate is
      green with no behaviour change.

## 2. Condition evaluator, explicit-form parser and shared cases

Files:
- `src/Karu.Metamodel/ConditionEvaluator.cs`, `src/Karu.Metamodel/ConditionJson.cs` (new, design D3).
- `tests/shared/condition-cases.json` (new, design D3).
- Tests: `tests/Karu.Metamodel.Tests/ConditionEvaluatorTests.cs`, `ConditionJsonTests.cs` (new);
  `tests/Karu.Data.Sqlite.Tests/ConditionParityTests.cs`, `tests/Karu.Data.PostgreSql.Tests/ConditionParityTests.cs`
  (new: create a table for the case file's fixture entity, insert one row per case, run `QueryResolver.Matching`
  with the parsed condition, compare with `expected`).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~ConditionParity" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~ConditionParity"`,
then the backend gate.

- [x] 2.1 Write the case file (every operator, empty values under `ne`/`not`/`all`/`any`, ASCII-only folding, literal
      `%`/`_`/`\`, `in` lists, code-point order, decimals with different scales, dates and UTC datetimes). Verify it
      parses and every case has a unique name.
- [x] 2.2 Implement `ConditionJson`. Verify the explicit forms parse to the same `ConditionDef` as the YAML forms,
      typed values per field type, and errors (unknown field, unknown op, `in` without a list, `isNull` with a value,
      wrong value type) without exceptions.
- [x] 2.3 Implement `ConditionEvaluator`. Verify every shared case in `ConditionEvaluatorTests` ("Shared cases",
      server part).
- [x] 2.4 Verify every shared case through SQL on SQLite and PostgreSQL ("Shared cases", SQL part) and that no
      existing golden changes.

## 3. Audit tables and writer

Files:
- `src/Karu.Data.Sqlite/migrations/sqlite/0002_audit.sql`, `src/Karu.Data.PostgreSql/migrations/postgresql/0002_audit.sql`
  (new, design D10); `SqlitePlatformSql.cs`, `PostgreSqlPlatformSql.cs` (version 2 in `Scripts`, explicit arms).
- `src/Karu.Data/Platform/PlatformQueries.cs` and wherever `PlatformTable`/`PlatformColumn`/`PlatformSchema` are
  defined (new members and arms); `src/Karu.Data/Audit/AuditTrailWriter.cs` (new).
- `docs/design/platform-tables.md`: an "Audit trail (change: add-conditions-audit-row-filter)" section with both
  tables, the actor kinds and the erasure-ready rule; update the ER diagram.
- Tests: `tests/Karu.Data.Sqlite.Tests/PlatformMigrationTests.cs`, `PlatformMigrationAcceptanceTests.cs` and their
  PostgreSQL twins (version 2, fresh and upgraded databases); `tests/Karu.Data.Sqlite.Tests/AuditWriterTests.cs`,
  `tests/Karu.Data.PostgreSql.Tests/AuditWriterTests.cs` (new); `tests/Karu.Runtime.Tests/PlatformStartupTests.cs`
  only if it pins the script list (grep first).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Platform|FullyQualifiedName~Audit" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Platform|FullyQualifiedName~Audit" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~PlatformStartup"`,
then the backend gate.

- [x] 3.1 Add the migration scripts. Verify "Fresh database" and "Existing approval tables" on both providers, the
      checks (unknown action, `User` without user, `Unidentified` with user, `Command` without command, erased change
      with a value) and that a changed checksum of script 2 is still refused.
- [x] 3.2 Add `AuditTrailWriter`. Verify append and `ReadForRecord` round trips (64-bit ids, millisecond UTC times,
      null values), argument refusals mirroring `ApprovalAuditWriter`, the unknown entity type error, and that it
      never commits or opens a connection.
- [x] 3.3 Document the tables in platform-tables.md. Verify the section names every column of design D10.

## 4. Model rules for field conditions and row filters

Files:
- `src/Karu.Model/Rules/FieldConditionRules.cs`, `src/Karu.Model/Rules/RowFilterRules.cs` (new), registered in
  `src/Karu.Model/ModelLoader.cs`; `src/Karu.Model/Rules/ContractRules.cs` (row filter shape KARU901, unused KARU908).
- Do not edit `MetamodelBuilder.cs` or `Codes.cs` (group 1) beyond rule registration.
- Tests: `tests/Karu.Model.Tests/FieldConditionRuleTests.cs`, `RowFilterRuleTests.cs` (new) with their fixtures;
  `tests/Karu.Model.Tests/ContractRuleTests.cs` (row filter shape and unused warning cases).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [x] 4.1 Field condition rules. Verify "Path through a reference", "Misspelt path", "Value of the wrong type", "On a
      command input", "Both required and requiredWhen", "On a state field", "On a child entity field", and a computed
      field, each with code, position and the design D4 message.
- [x] 4.2 Row filter rules. Verify "Wrong kind", an unknown contract with did-you-mean, a filter for another entity, a
      child entity with `rowFilter`, "Filter with an input", a missing `entity`, an entity of another feature and the
      KARU908 warning. Run the generic `expected.txt` fixture test.

## 5. Row filter SDK, extension loading, generator and test host

Files:
- `src/Karu.Extensions.Sdk`: `Schemas.cs` (`ContractKind.RowFilter`), `Contracts.cs` (`IRowFilter`, `RowFilter`),
  new `RowFilters.cs` (`RowFilterContext`, `Condition`), `Invocation.cs` (wire input/output, `KindName`),
  `TypedContracts.cs` if base classes are listed there, `README.md` (row filter section, per-request cost note).
- `src/Karu.Extensions`: `InProcessInvoker.cs`, `BoundContract.cs`, `ContractMatcher.cs`, `MatchProblem.cs`,
  `SchemaMap.cs` (replace group 1's throwing arms).
- `src/Karu.Extensions.Generator` (`Resolution.cs` suffix map, `ModelGenerator.cs`, a new emission file for
  `<Name>RowFilter`); `src/Karu.Extensions.Testing/ExtensionTestHost.cs` (`Filter`, `RowFilterOutcome`).
- Tests: `tests/Karu.Extensions.Tests/RowFilterTests.cs`, `RowFilterWireTests.cs`, `RowFilterMatchingTests.cs` (new);
  `tests/Karu.Extensions.Generator.Tests/RowFilterGenerationTests.cs` (new);
  `tests/Karu.Extensions.Testing.Tests/RowFilterHelperTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Tests && dotnet test tests/Karu.Extensions.Generator.Tests && dotnet test tests/Karu.Extensions.Testing.Tests`,
then the backend gate.

- [x] 5.1 SDK types and wire format (design D7). Verify every `Condition` factory serializes to the explicit form
      (decimal, date, datetime and `in` values), `null` means no restriction, and an exception becomes a failure
      outcome naming the contract.
- [x] 5.2 Matching and invocation. Verify "Manager sees everything" and "Sales sees no drafts" with an in-test row
      filter, and the missing, duplicate and wrong-kind diagnostics naming `rowFilter`.
- [x] 5.3 Generator and test host. Verify the generated `<Name>RowFilter` base compiles in a consumer build, existing
      generated sources are unchanged, and `ExtensionTestHost.Filter` returns the condition or unrestricted.
- [x] 5.4 Document the row filter in the SDK README. Verify its example compiles in `RowFilterTests`.

## 6. UI metadata for requiredWhen

Files:
- `src/Karu.Ui/UiMetadata.cs` (`UiField.RequiredWhen`), `src/Karu.Ui/EffectiveUi.cs` (create, form and detail fields).
- Tests: `tests/Karu.Ui.Tests/FieldConditionUiTests.cs` (new, code-built Customer-like model).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests`, then the backend gate.

- [x] 6.1 Emit `requiredWhen` (design D12). Verify the explicit form for eq, `in`, `not` and `all` conditions on
      create and detail pages, no `required` key with it, the key order of the field JSON, and that a field with only
      `readonlyWhen` has the same keys as without it ("Product price unchanged" on the code-built model).
- [x] 6.2 Verify that the metadata of every existing Ui test model is byte-identical.

## 7. Renderer: condition evaluator, requiredWhen and read-only fields (mocks)

Files:
- `web/src/app/core/conditions.ts` (new), `web/src/app/core/metadata.ts` (`FieldMeta.requiredWhen`),
  `web/src/app/templates/form-fields.ts`, `form-template.ts`, `detail-template.ts`.
- Tests: `web/e2e/conditions.spec.ts`, `web/e2e/field-conditions.spec.ts` (new, own mock helpers; do not edit
  `web/e2e/fixtures.ts`).

Test: `cd web && npm ci && npm run build && npx playwright test e2e/conditions.spec.ts e2e/field-conditions.spec.ts`,
then the frontend gate and the backend gate.

- [x] 7.1 Port the evaluator (design D13). Verify "Shared cases in the browser": every case of
      `tests/shared/condition-cases.json` passes.
- [x] 7.2 requiredWhen on forms. Verify "Business customer" and "Back to Consumer" on a mocked `CustomerCreate`, and
      the same on a mocked detail page whose record has segment `Business`.
- [x] 7.3 Read-only fields. Verify "Active product price" on a mocked detail page (disabled control, PUT body without
      `price`), and that records without `_readOnly` fields behave as before (existing specs green).

## 8. Save pipeline: requiredWhen and field readonlyWhen

Files:
- `src/Karu.Data/Records/SavePipeline.cs`, `FieldRules.cs` (`keep` set), `src/Karu.Data/Commands/RecordActions.cs`
  (`ReadOnlyNames`), and the `_readOnly` line of `src/Karu.Runtime/ApiEndpoints.cs` (design D5, D6).
- Tests: `tests/Karu.Data.Sqlite.Tests/Records/FieldConditionTests.cs`, `tests/Karu.Data.PostgreSql.Tests/Records/FieldConditionTests.cs`
  (new); `tests/Karu.Data.Tests/Records/FieldRulesTests.cs` (keep set); `tests/Karu.Runtime.Tests/FieldConditionApiTests.cs`
  and `PostgresFieldConditionApiTests.cs` (new, own fixture folder `fixtures/field-conditions/` with Customer-like
  and Product-like entities, a command and a handler).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~FieldCondition" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~FieldCondition" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~FieldCondition"`,
then the backend gate.

- [x] 8.1 requiredWhen on create and update. Verify "Business customer without a tax number" (exact error body),
      "Consumer without a tax number", "Switching to Business on update", ordering after field errors and before rule
      errors, a value field with `requiredWhen`, and an unchanged fast path for entities without the keyword.
- [x] 8.2 requiredWhen after commands and handlers. Verify "Transition makes a field required", a `sets` that empties
      the field, a handler change that empties it, and an explicit `kind: update` handler.
- [x] 8.3 Read-only fields. Verify "Active product price refused" (exact error body), "Price left out keeps its
      value", "Draft product price changes", 409 winning over another field's 422, a value field read-only by part,
      "Reprice an active product" and create/delete unaffected.
- [x] 8.4 `_readOnly` names. Verify "Active product" (field, then collections, before `_actions`) and that
      `AggregateReadOnlyApiTests` still passes unchanged; "Same refusals" on both providers.

## 9. Row filter in the query resolver

Files:
- `src/Karu.Data/Query/QueryResolver.cs` (design D8); `src/Karu.Data/RowFilters/RowFilterSource.cs` and
  `RowFilterCondition.cs` (new: invocation, parsing with `ConditionJson`, metamodel validation).
- Tests: `tests/Karu.Data.Tests/RowFilterResolverTests.cs`, `RowFilterConditionTests.cs` (new);
  `tests/Karu.Data.Sqlite.Tests/RowFilterGoldenSqlTests.cs`, `RowFilterQueryTests.cs` and their PostgreSQL twins (new).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~RowFilter|FullyQualifiedName~Golden" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~RowFilter|FullyQualifiedName~Golden"`,
then the backend gate.

- [x] 9.1 Resolver parameter. Verify the WHERE order `RAll([live, rest, filter])` for entity lists, named queries with
      a view and user filters, lookups and by id; a reference path in the filter adds its join once; a null filter
      yields the same resolved query; "Golden SQL" on both dialects.
- [x] 9.2 `RowFilterSource`. Verify no invocation without `rowFilter`, user and roles passed (unrestricted caller:
      no user, no roles), "Throwing filter" and "Unknown field" as `ExtensionFailedException` naming the contract, and
      refusals for a wrong op, a wrong value type, `deletedAt` and a computed-not-stored field.
- [x] 9.3 Run filtered lists, queries, lookups and by-id reads on SQLite and PostgreSQL. Verify equal items and totals
      ("Same rows", data part) with NULL and mixed-case values in the filtered column.

## 10. Row filter on the API: reads and hidden writes

Files:
- `src/Karu.Data/Records/RecordService.cs` (caller overloads, visibility check in update and delete),
  `src/Karu.Data/Commands/CommandService.cs` (visibility check), `src/Karu.Runtime/ApiEndpoints.cs` (pass the caller
  to every read; design D9), `src/Karu.Runtime/README.md` (row filter section: paths, order, limits, failures).
- Tests: `tests/Karu.Runtime.Tests/RowFilterApiTests.cs`, `PostgresRowFilterApiTests.cs` (new) with fixture
  `tests/Karu.Runtime.Tests/fixtures/row-filters/` and its own extension project, wired like
  `fixtures/approval-extensions` (csproj and `Karu.slnx`).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~RowFilter"`,
then the backend gate.

- [x] 10.1 Reads. Verify "Sales list and total", "Sales lookup", "Hidden record by id", "View cannot widen" and the
      named query on the fixture model, each for a filtered and an unfiltered caller.
- [x] 10.2 Writes. Verify "Hidden record on update, delete and command" (404 bodies equal to a missing record's,
      nothing written), "Permission before visibility", and that create and its read-back are not filtered.
- [x] 10.3 Failures and providers. Verify "Throwing filter" and "Unknown field" as 500 `extensionFailed` with no rows,
      and "Same rows" on PostgreSQL. Document the row filter in the runtime README.

## 11. Audit in the write pipeline

Files:
- `src/Karu.Data/Records/SavePipeline.cs`, `AggregateWriter.cs`, `SaveScope.cs` (`CauseEntryId`),
  `src/Karu.Data/Approvals/ApprovalRuntimeContext.cs` (enable the trail), `src/Karu.Data/Events/EventDispatcher.cs`
  only if the cause cannot be passed from `SavePipeline.FireEvents` (design D11).
- `docs/design/platform-tables.md`: the write rules (one entry per written record, cause, actors) beside the
  transaction rule.
- Tests: `tests/Karu.Data.Sqlite.Tests/AuditTrailTests.cs`, `AuditRollbackTests.cs` and their PostgreSQL twins (new);
  `tests/Karu.Runtime.Tests/AuditApiTests.cs` (new, existing fixture folders such as `customers-aggregate` and `events`).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Audit" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Audit" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Audit|FullyQualifiedName~Approval"`,
then the backend gate.

- [x] 11.1 Root writes. Verify "Create a product", "Update changes two fields", "Command" (fixture model), a
      handler-only command with no changes, an explicit kind command, value parts as `billing.city`, and that `id`,
      `deletedAt` and owner fields never appear.
- [x] 11.2 Children, cascade and subscribers. Verify "Children and cascade", a PUT that adds, changes and removes
      children (entries only for those), and "Subscriber write" (cause chain).
- [x] 11.3 Actors and approvals. Verify "Approval completion" (System with the deciding user), "No signed-in user"
      (`Unidentified`, no `karu_user` row), and that `karu_approval_audit` rows are unchanged.
- [x] 11.4 Transactions. Verify "Refused update", "Subscriber failure", an audit insert failure rolling back the write
      on both providers, "Blank a customer's values" and "Same trail".

## 12. Sample, migration 0005, sample tests, smoke tests and docs

Files:
- `samples/backoffice/features/customers/customers.app.yaml`, `features/catalogue/catalogue.app.yaml`,
  `extensions/Catalogue.Extensions/ProductsForRole.cs` (new), `extensions/Catalogue.Extensions.Tests/CatalogueExtensionTests.cs`;
  `samples/backoffice/migrations/` (snapshot and `0005_add_tax_number.sql` for both dialects via
  `karu migrations add`, design D14) and goldens only where sample scripts are pinned.
- Sample-based tests (grep `samples/backoffice`, `Customer`, `ProductList`, `sales.dev`, `warehouse.dev`, `price` in
  `tests/` and `web/e2e` first; expected: `tests/Karu.Runtime.Tests/SampleCustomerApiTests.cs`, `SampleUiTests.cs`,
  `SampleMigrationTests.cs`, `SampleExtensionApiTests.cs`, `tests/Karu.Data.PostgreSql.Tests/Migrations/SampleMigrationTests.cs`,
  `tests/Karu.Data.Sqlite.Tests/Migrations/MigrationTestSupport.cs`, `tests/Karu.Data.Providers.Tests/AlterPlanTests.cs`,
  `tests/Karu.Cli.Tests/CliTests.cs`, `tests/Karu.Model.Tests/PilotModelTests.cs`, `web/e2e/smoke.spec.ts`).
- New: `tests/Karu.Runtime.Tests/SampleConditionsApiTests.cs`, `SampleRowFilterApiTests.cs`, `SampleAuditApiTests.cs`.
- Docs: ADR-0018, ADR-0022 and ADR-0023 amendments ("Amended 2026-11-xx with change add-conditions-audit-row-filter:
  ..."), `docs/design/pilot-model/README.md` (status rows for `requiredWhen`, field `readonlyWhen`, `rowFilter`,
  audit; build order step 7; Q7 noted as in design Open Questions; Q14 erasure-ready trail),
  `docs/design/karu-phase-3-plan.md` (stage 3.8 status line).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet test Karu.slnx`,
then `cd web && npm ci && npm run build && npx playwright test`.

- [x] 12.1 Sample keywords, extension and migration. Verify `karu validate samples/backoffice` exits 0, the extension
      test for `ProductsForRole` ("Manager sees everything", "Sales sees no drafts" through `ExtensionTestHost`), and
      that `0005_add_tax_number.sql` adds a nullable `tax_number` on both dialects with existing rows kept.
- [x] 12.2 Sample API tests. Verify on the sample: "Business customer without a tax number", "Active product price
      refused", "Reprice an active product", the row-filter read scenarios for sales.dev and manager.dev, and the
      audit scenarios "Create a product", "Command", "Subscriber write" and "Approval completion".
- [x] 12.3 Fix every sample-based test the change breaks (Customer columns and fields with `taxNumber`, Sales and
      Warehouse product lists without drafts, Active price edits) with assertions relative to the records the test
      creates. Verify the ui-metadata deltas "Customer list without value fields" and "Customer tax number", and the
      data-api "Change a price" scenario on a Draft product.
- [x] 12.4 Smoke tests on the real runtime. Verify "Tax number on the real runtime" and "Price of an active product
      on the real runtime" with test-unique records, and that every existing smoke test stays green.
- [x] 12.5 Docs. Verify the ADR amendments name what was built and what stays open (purge, `.sql` filtering), and the
      pilot README and phase-3 plan status match the built keywords.

## 13. Integration

- [x] 13.1 Run `openspec validate add-conditions-audit-row-filter --strict`, the backend gate with `KARU_TEST_POSTGRES`
      set (no PostgreSQL test skipped) and the frontend gate on the merged branch. Verify all pass.
- [x] 13.2 Start the runtime on a copy of a pre-change dev database and on an empty one, for SQLite and PostgreSQL.
      Verify platform migration 2 and sample migration 0005 apply and that a create, an update and a command each
      leave an audit entry.
- [x] 13.3 Walk the review focus of the phase-3 plan: every compiled read path of Product for sales.dev (list, list
      page, query, lookup, totals, by id), requiredWhen through the API without the browser, audit entries for a
      system-run completion, no audit entry for a refused or hidden-record write, no record values outside
      `karu_audit_change`, and a throwing row filter. Verify each by a
      named test or a recorded manual check.
