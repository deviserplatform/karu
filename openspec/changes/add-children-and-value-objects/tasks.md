# Tasks: add-children-and-value-objects

## Dependency overview

```text
wave 1:  1 Schema, metamodel, builder, codes           10 Renderer: value-object fields (mocks)
wave 2:  2 Model rules (after 1)   3 Snapshot and alter migrations (after 1)   4 Value-object storage and JSON (after 1)
         9 UI metadata defaults (after 1)   11 Renderer: child grids (after 10)
wave 3:  5 Aggregate create, read, update (after 2, 4)   7 Queries, filters, views (after 2, 4)   8 Extensions (after 4)
wave 4:  6 Collection readonlyWhen and delete cascade (after 5)
wave 5:  12 Sample customers feature and smoke (after 3, 6, 7, 8, 9, 11)
wave 6:  13 Integration only (after 12)
```

The groups in one wave own disjoint files and test files, so they can run in parallel worktrees. Groups 10, 11 and 12
run the Playwright gate, and each is the only web group of its wave. The parent runs both gates after every merged
wave. Groups 10 and 11 test against mocks that follow the contract in design D5 and D10/D11, so they do not wait for
the backend.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change, plus AGENTS.md. Do not edit
  anything under `openspec/`.
- Add no NuGet or npm package. Add no UI YAML keyword. Add to `schemas/app.schema.json` only the keywords of design
  D2 (group 1).
- Commit as `add-children-and-value-objects: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full
  suite green, not only its own project. PostgreSQL cases must run, not skip.
- Frontend gate, for groups 10, 11 and 12: `cd web && npm ci && npm run build && npx playwright test`.
- `samples/backoffice` stays unchanged until group 12. Earlier groups test on code-built models or their own fixture
  folders (for example `tests/<Project>/fixtures/customers-*`, a copy of design D12's YAML).
- Existing snapshots, migration scripts, goldens and the JSON of entities without the new keywords must stay
  byte-identical.
- With warnings as errors, new enum members and constructor parameters must keep other projects compiling: add
  explicit arms, and keep new parameters optional.
- Give `dotnet test`, the Playwright run and git merges a timeout of 600 s.

## 1. Schema, metamodel, builder and diagnostic codes

Files:
- `schemas/app.schema.json` (design D2).
- `src/Karu.Metamodel`: new `ValueObjectDef.cs` and `ChildCollectionDef.cs` (with `OwnerDef`); `FieldType.cs`
  (`Value`); `FieldDef.cs` (`ValueObject`, `Parts`, `StorageName`, owner flag in `IsPlatform`); `EntityDef.cs`
  (`IsAggregate`, `Children`, `Owner`, `IsChild`, `OwnerField`, part-expanded `Columns`); `FeatureDef.cs` and
  `AppModel.cs` (`ValueObjects`, `FindValueObject`).
- `src/Karu.Model/MetamodelBuilder.cs` (value objects, value fields, aggregates, children, owner fields), and
  `src/Karu.Model/Diagnostics/Codes.cs` (KARU315–318, KARU410 constants per design D4; check free numbers first).
- Exhaustive `FieldType` switches: add the explicit `Value` arm of design D3 wherever the compiler reports a missing
  arm (expected: both dialects' value converters, type mappers and conversions, `PostgreSqlDdlGenerator.cs`,
  `src/Karu.Data/Records/RecordJson.cs`, `src/Karu.Data/Records/FieldRules.cs`, `SavePipeline.cs`,
  `src/Karu.Data/Migrations/AlterDiff.cs`, `src/Karu.Data/Schema/{Conversions,SchemaOperation}.cs`,
  `src/Karu.Extensions/SchemaMap.cs`, `src/Karu.Ui/EffectiveUi.cs`, `src/Karu.Metamodel/FilterOps.cs`,
  `src/Karu.Model/Rules/{QueryRules,FieldRules,CommandRules}.cs`). Only the arm, no behaviour.
- Tests: `tests/Karu.Metamodel.Tests/ValueObjectMetamodelTests.cs`, `AggregateMetamodelTests.cs` (new);
  `tests/Karu.Model.Tests/ValueObjectSchemaTests.cs`, `AggregateSchemaTests.cs`, `AggregateLoadingTests.cs` (new)
  with fixtures `tests/Karu.Model.Tests/fixtures/customers-valid/` and schema-error fixtures.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests && dotnet build Karu.slnx`,
then the backend gate.

- [ ] 1.1 Extend the schema per design D2. Verify in `ValueObjectSchemaTests` and `AggregateSchemaTests`: valid shapes
      load; "Reference inside a value object" lists the allowed keys; `children` as a string and as an object both
      load; a misspelt key in the long form and a number as a collection give positioned schema errors (both
      messages pinned); `SchemaKeywordTests` still passes.
- [ ] 1.2 Add the metamodel types of design D3 with immutable ordered collections. Verify in the metamodel tests: part
      columns `billing_line1`, part `Required` = field and part required, `Columns` expanded in place, the owner
      field after `deletedAt` with `IsPlatform` true, existing `EntityDef`s unchanged, and the layer boundary test.
- [ ] 1.3 Build value objects, value fields and aggregates from YAML. Verify "Address loads" and "Customer with
      addresses" (metamodel shape) in `AggregateLoadingTests` on the `customers-valid` fixture.
- [ ] 1.4 Add the `FieldType.Value` arms and the KARU codes with doc comments. Verify that `dotnet build Karu.slnx`
      passes with no other behaviour change and that the full backend gate is green.

## 2. Model rules for value objects and child entities

Files:
- `src/Karu.Model/Rules/ValueObjectRules.cs` and `AggregateRules.cs` (new), registered in `ModelLoader.cs`.
- `src/Karu.Model/Rules/FieldRules.cs` (KARU308 widened, part rules), `NameRules.cs` (VO names in KARU505 and
  casing), `CommandRules.cs` (value fields in inputs and `sets`, `on: <child>`), `EventRules.cs` (value fields in
  payloads), `AccessRules.cs` (permission entries for children), `ApprovalRules.cs` (`on: <child>`),
  `ReferenceRules.cs` (refs to children, unresolved `value`), `UiRules.cs` (KARU410), and storage collisions
  (KARU504) wherever they are checked today.
- Do not edit `QueryRules.cs` (group 7) or `MetamodelBuilder.cs` beyond rule registration.
- Tests: `tests/Karu.Model.Tests/ValueObjectRuleTests.cs`, `AggregateRuleTests.cs` (new) with their fixtures.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [ ] 2.1 Value-object rules. Verify "Name clash with an entity", "Unknown value object", "Value object in a command
      input", a value field in `sets` and in an event payload, `unique` on a value field, "Column clash", and a
      qualified `Customers.Address` from another feature, each with code, position and the design D4 message.
- [ ] 2.2 Aggregate rules. Verify "Children without aggregate", "Nested children", "Child in two collections", a child
      from another feature, a child field named like the owner, "Reference to a child", "Command on a child", an
      approval, permission entry or state machine on a child, a child `readonlyWhen`, and a collection `readonlyWhen`
      with a misspelt root path (KARU320 with did-you-mean).
- [ ] 2.3 UI rules. Verify KARU410 for a declared page on a child, a navigation item naming a child, and that a
      feature UI file naming a root still loads. Run the generic `expected.txt` fixture test.

## 3. Snapshot and alter migrations

Files:
- `src/Karu.Data/Migrations/ModelSnapshot.cs` (`StorageName` names, optional `owner`), `SnapshotDiff.cs`,
  `AlterDiff.cs`, `ScriptWriter.cs`, `ReviewPlaceholder.cs`; the DDL generators of both dialects only if the owner
  column needs anything beyond the reference-column path.
- Tests: `tests/Karu.Data.Tests/Migrations/ValueObjectMigrationTests.cs`, `ChildTableMigrationTests.cs` (new);
  `tests/Karu.Data.Sqlite.Tests/AggregateDdlTests.cs`, `tests/Karu.Data.PostgreSql.Tests/AggregateDdlTests.cs`
  (new, applying scripts to real databases); new goldens `create_customers.{sqlite,postgresql}.sql` and
  `alter_customers.{sqlite,postgresql}.sql`; `tests/Karu.Cli.Tests/AggregateMigrationsTests.cs` (new, fixture model
  folder).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests && dotnet test tests/Karu.Cli.Tests`,
then the backend gate.

- [ ] 3.1 Snapshot names and the owner marker per design D7. Verify that the sample's committed snapshot
      round-trips byte-identically, "Billing columns", "Address table" (owner NOT NULL, FK, index, after the root)
      and the create goldens on both dialects.
- [ ] 3.2 Alter support. Verify "Part added", "Value field renamed", "Required part added to rows that exist", a
      dropped part with its warning, "Collection added to an existing root" and "Field added to a child" (rows and
      owners kept on SQLite and PostgreSQL).
- [ ] 3.3 Refusals. Verify "Existing entity becomes a child" and a child leaving its collection (exit 1, nothing
      written, snapshot unchanged), and that "Supported change beside a refused one" still holds.

## 4. Value-object storage, JSON and validation

Files:
- `src/Karu.Data/Records/RecordJson.cs`, `RecordReader.cs`, `FieldRules.cs` (data), `SavePipeline.cs` (only the
  expansion of value fields into part values for writes and proposed records), `src/Karu.Data/Query/QueryResolver.cs`
  (part columns in `ById`, list and lookup selects only).
- Tests: `tests/Karu.Data.Tests/Records/ValueFieldTests.cs` (new); `tests/Karu.Runtime.Tests/ValueObjectApiTests.cs`
  and `PostgresValueObjectApiTests.cs` (new; fixture model with Customer without children).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~ValueObject"`,
then the backend gate.

- [ ] 4.1 Read value fields as nested objects (design D5/D6). Verify "Round trip on SQLite and PostgreSQL", "Optional
      value field left empty", and part JSON formats (decimal string, date, enum).
- [ ] 4.2 Validate and write value fields. Verify "Missing city", "Required value field missing", a non-object
      `type` error, an unknown part `unknownField`, part `maxLength`, and an update that changes one part.
- [ ] 4.3 Verify that the Product JSON and every existing data/runtime test are unchanged (no new keys for entities
      without value fields).

## 5. Aggregate create, read and update

Files:
- `src/Karu.Data/Records/AggregateWriter.cs`, `src/Karu.Data/Query/ChildQueries.cs` (new); `SavePipeline.cs`
  (`Create`/`Update` root paths), `RecordService.cs` (`Get` with collections), `RecordJson.cs` (collections);
  `src/Karu.Runtime/ApiEndpoints.cs` (child-route 404s for data, list, lookup and command routes; collections in
  responses).
- Do not edit `QueryResolver.cs`, `RecordActions.cs` or the `Delete` core (group 6).
- Tests: `tests/Karu.Runtime.Tests/AggregateApiCases.cs`, `AggregateApiTests.cs`, `PostgresAggregateApiTests.cs`
  (new), fixture `tests/Karu.Runtime.Tests/fixtures/customers-aggregate/` (design D12 YAML plus a child rule
  refusing country `XX` from a fixture extension, or a code-built model where the existing fixtures do so).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Aggregate"`,
then the backend gate.

- [ ] 5.1 Read: verify "Customer with two addresses", "List rows without collections", "Read a root with its
      children", and "Direct read of a child" plus the list, lookup and command routes for a child (404 message of
      design D5).
- [ ] 5.2 Create: verify "Customer and two addresses", "Invalid child" (nothing stored), an item with `id` (422
      `readOnly`), a non-array collection, and a child unique violation at its path.
- [ ] 5.3 Update: verify "Edit, add and remove in one save", "Collection left out", "Another root's child",
      `duplicateChild`, "Child rule refuses" (the root's change rolled back too), and the error order of design D5.
- [ ] 5.4 Verify "Same results on every provider" by running the shared cases on SQLite and PostgreSQL, and that
      root events and approval hooks fire once per root write (fixture with an emitting explicit update command).

## 6. Collection readonlyWhen and soft-delete cascade

Files:
- `SavePipeline.cs` (`Update` readonly check, `Delete` cascade), `AggregateWriter.cs`,
  `src/Karu.Data/Commands/RecordActions.cs` (`_readOnly`), `src/Karu.Runtime/ApiEndpoints.cs` (`_readOnly` on every
  single-record response that carries `_actions`, including command responses; not on list rows).
- Tests: `tests/Karu.Runtime.Tests/AggregateReadOnlyApiTests.cs`, `AggregateDeleteApiTests.cs` (new, running on
  both providers through the cases pattern of group 5); `tests/Karu.Data.Tests/AggregateCascadeTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Aggregate" && dotnet test tests/Karu.Data.Tests`,
then the backend gate.

- [ ] 6.1 Collection `readonlyWhen`. Verify "Blocked customer", "Unchanged collection still saves", "Flag on the
      record", a PUT without the key on a Blocked customer (200), and that the entity-level `readonlyWhen` still
      wins.
- [ ] 6.2 Cascade. Verify "Delete a customer" (same `deleted_at`, already-deleted children untouched), "Cascade rolls
      back" and "Product referenced by a line" (code-built Order/OrderLine model), plus "Brand in use" unchanged.

## 7. Queries, user filters and views

Files:
- `src/Karu.Data/Query/QueryResolver.cs` (value-object path resolution), `src/Karu.Data/Query/UserFilters.cs`,
  `src/Karu.Model/Rules/QueryRules.cs` (paths into value fields, KARU316 for whole value fields, KARU318 for
  `from: <child>`), `src/Karu.Metamodel/FilterOps.cs` only if parts need it.
- Tests: `tests/Karu.Data.Tests/ValueObjectQueryTests.cs`, `tests/Karu.Model.Tests/ValueObjectQueryRuleTests.cs`
  (new); `tests/Karu.Runtime.Tests/ValueObjectListApiTests.cs` and its PostgreSQL twin (new); new golden SQL for
  a part-path query in both dialect test projects.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~ValueObjectList"`,
then the backend gate.

- [ ] 7.1 Load-time paths. Verify "Value object part", "Whole value field in a path", a path through a reference into
      a value field, and `from: CustomerAddress` (KARU318).
- [ ] 7.2 Run-time paths. Verify "Customers by city" with the same order on both providers (a NULL part and mixed
      case included), a `billing.city` user filter, and a view on `billing.country`.

## 8. Extensions: value fields in records, SDK and generator

Files:
- `src/Karu.Extensions.Sdk/{Schemas,EntityRecord,WireFormat}.cs` and a new `ValueRecord.cs`; `README.md`.
- `src/Karu.Extensions/{SchemaMap,InProcessInvoker,ContractMatcher}.cs` where value fields matter.
- `src/Karu.Extensions.Generator/{Projection,Emission}.cs` (typed `<ValueObject>Value` records).
- `src/Karu.Extensions.Testing/ExtensionTestHost.cs` (nested value dictionaries).
- `src/Karu.Data/Records/{RecordCalculations,RecordRules}.cs` (nested wire values; child records without owner).
- Tests: `tests/Karu.Extensions.Tests/ValueRecordTests.cs`, `tests/Karu.Extensions.Generator.Tests/ValueObjectGenerationTests.cs`
  (with `UseSharedCompilation=false` consumer builds), `tests/Karu.Extensions.Testing.Tests/ValueObjectHelperTests.cs`
  (new), and a runtime case in `tests/Karu.Runtime.Tests/ValueObjectExtensionApiTests.cs` (new, fixture extension
  project).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Tests && dotnet test tests/Karu.Extensions.Generator.Tests && dotnet test tests/Karu.Extensions.Testing.Tests && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~ValueObjectExtension"`,
then the backend gate.

- [ ] 8.1 Wire and untyped records. Verify nested wire input, "Unknown part", a handler change that sets `billing`
      (validated, part error at `billing.city`), and a subscriber create with a value field.
- [ ] 8.2 Generator and test helpers. Verify "Rule reads the billing country" through the runtime and through
      `ExtensionTestHost`, a typed nullable optional value, and that existing generated output for the sample
      contracts is unchanged.
- [ ] 8.3 Verify "Root rule input" (no collections) and that a child rule gets the child record without owner.
      Document value fields in `src/Karu.Extensions.Sdk/README.md`.

## 9. UI metadata defaults

Files:
- `src/Karu.Ui/UiMetadata.cs` (`UiField.Fields`, `UiChildCollection`, `UiPage.Children`), `src/Karu.Ui/EffectiveUi.cs`
  (no pages or default nav for children, value fields, list columns, children on detail/create pages, part paths in
  declared grids and filters).
- Tests: `tests/Karu.Ui.Tests/ValueObjectUiTests.cs`, `ChildCollectionUiTests.cs` (new, code-built models); the
  golden `tests/Karu.Ui.Tests/golden/product-metadata.json` must stay byte-identical.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests`, then the backend gate.

- [ ] 9.1 Verify on a code-built copy of design D12's model: "No pages for a child entity", the default navigation
      without the child, "Customer list without value fields" and "Billing value field" (part labels and rules).
- [ ] 9.2 Verify "Customer addresses" (detail and create pages, computed child fields `readOnly`), "Product has no
      children", a declared detail page of the root keeping `children`, and a declared grid column and filter on
      `billing.city` with label `Billing city`.

## 10. Renderer: value-object fields

Files:
- `web/src/app/core/metadata.ts` (all new types of design D11, including children and `_readOnly`),
  `web/src/app/templates/form-fields.ts` (value fieldsets, nested payload, nested error paths),
  `form-template.ts` and `detail-template.ts` (nested bodies only).
- Tests: `web/e2e/fixtures.ts` (a `customers` metadata option and mock data API for Customer), `web/e2e/value-fields.spec.ts`
  (new).

Test: `cd web && npm ci && npm run build && npx playwright test e2e/value-fields.spec.ts`, then the full frontend gate.

- [ ] 10.1 Add the types and the value fieldset. Verify "Create with a billing address" and "Part rule in the browser"
      in both viewport projects, with keyboard order through the parts.
- [ ] 10.2 Verify "Server error on a part", an optional value field sent as `null` when empty, editing a value field on
      the detail page, and that every existing spec still passes with metadata without `value` fields.

## 11. Renderer: child grids

Files:
- `web/src/app/templates/child-grid.ts` (new), `detail-template.ts` and `form-template.ts` (grids and collection
  payloads), `form-fields.ts` only for indexed error paths if group 10 did not cover them.
- Tests: `web/e2e/fixtures.ts` (customer records with `addresses` and `_readOnly`; POST/PUT capture),
  `web/e2e/child-grids.spec.ts` (new).

Test: `cd web && npm ci && npm run build && npx playwright test e2e/child-grids.spec.ts e2e/value-fields.spec.ts e2e/detail.spec.ts`,
then the full frontend gate.

- [ ] 11.1 Grid and payload. Verify "Edit addresses on the detail page" and "Children on the create page" in both
      viewport projects (table from `md`, cards on a phone, no horizontal scroll at 390 px).
- [ ] 11.2 Rules and errors. Verify "Row rule in the browser", "Server error in a row", and a 409 at `addresses`
      shown above the grid.
- [ ] 11.3 Read-only. Verify "Blocked customer's addresses" (no `addresses` key in the PUT), a record without
      `update` in `_actions`, and "Runtime without child metadata".

## 12. Sample customers feature and smoke

Files:
- `samples/backoffice/app.yaml`, `samples/backoffice/features/customers/customers.app.yaml` (design D12),
  `samples/backoffice/migrations/{sqlite,postgresql}/0004_add_customers.sql` and `model-snapshot.json` (generated
  with `dotnet run --project src/Karu.Cli -- migrations add samples/backoffice add_customers`, never hand-edited),
  migration golden copies under the provider test projects' `Migrations/golden/` if their tests compare every
  sample script.
- Sample-based tests that count features, entities, pages, navigation groups or scripts: grep
  `tests/Karu.Model.Tests/PilotModelTests.cs`, `tests/Karu.Metamodel.Tests/MetamodelTests.cs`,
  `tests/Karu.Runtime.Tests/{SampleUiTests,SampleMigrationTests,ApiTests,RuntimeHostTests}.cs`,
  `tests/Karu.Cli.Tests/{CliTests,UiCommandTests,ApprovalUiCommandTests,MigrationsAlterTests}.cs`,
  `tests/Karu.Data.Providers.Tests/*.cs`, `tests/Karu.Ui.Tests/DefaultUiTests.cs`, `web/e2e/smoke.spec.ts`
  (`navLinks`, `nav-group`) and fix only what the new feature breaks.
- New: `tests/Karu.Runtime.Tests/SampleCustomerApiTests.cs`, smoke tests in `web/e2e/smoke.spec.ts`.
- Docs: `src/Karu.Runtime/README.md` (sample walkthrough for customers), `docs/design/pilot-model/README.md` (build
  table rows for children and value objects, question 3 marked settled and built),
  `docs/adr/0022-soft-delete.md` and `docs/adr/0009-domain-in-application-model.md` ("More Information" amendment
  lines), `docs/design/karu-phase-3-plan.md` (stage 3.7 status only).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Sample"`,
then the backend gate, then the frontend gate.

- [ ] 12.1 Add the feature and generate the migrations. Verify `karu validate samples/backoffice` exits 0,
      `karu migrations add` afterwards prints `no schema changes`, and the runtime starts on a database migrated
      from 0001 to 0004.
- [ ] 12.2 Verify on the sample runtime "Sample customers group", `karu ui samples/backoffice customers` ("Customers in
      the CLI"), that warehouse.dev's metadata is unchanged, and the aggregate scenarios once more on the real sample
      (`SampleCustomerApiTests`, admin.dev deleting a customer with addresses).
- [ ] 12.3 Add smoke tests "Customer with addresses end to end" and "Blocked customer end to end" using unique customer
      numbers per run, so the shared smoke database never makes counts wrong. Fix the smoke navigation expectations
      for the new `Customers` group.
- [ ] 12.4 Update the docs listed above and check that each documented command works as written.

## 13. Integration only

Files: none, except fixes the parent assigns back to the owning group.

Test: the backend gate, the frontend gate, `openspec validate add-children-and-value-objects --strict`, and
`export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice`.

- [ ] 13.1 Run the backend gate with `KARU_TEST_POSTGRES` set. Verify there are no failures and no skipped PostgreSQL
      cases.
- [ ] 13.2 Run the frontend gate twice in a row. Verify both viewport projects pass both times.
- [ ] 13.3 Phase 3 gate. On a fresh database, on SQLite and on PostgreSQL, a customer with addresses saves and
      soft-deletes with its addresses, and its billing address round-trips. Record the commands and results in the
      group report.
