# Tasks: add-composite-keys

ADR-0046 (`docs/adr/0046-composite-record-keys-on-unreferenced-entities.md`) must be accepted (status Proposed →
Accepted) by the decision-maker before apply, the same gate `add-record-keys` used for ADR-0045.

## Dependency overview

```text
wave 1:  1  Metamodel and key rules (no dependency)                                [prompt G1]
wave 2:  2  Reads: multi-column matching and golden SQL (after 1)                   [prompt G2]
         3  Import keys, hand-built schemas (after 1)                              [prompt G5, part 1]
wave 3:  4  Writes, aggregates and collection actions (after 2)                     [prompt G3]
wave 4:  5  Fixtures, legacy-orders sample and docs (after 3, 4)                    [prompt G5, part 2]
wave 5:  6  API, RecordKeyRoute, UI metadata and Playwright (after 4, 5)            [prompt G4]
wave 6:  7  Integration only (after 6)
```

The prompt's groups are split to fit one Sonnet session (150 turns) each:
- G1 stays one group (1), because the metamodel and model-layer surface for composite keys is small compared to
  `add-record-keys`' G1 (no new SDK type, no platform migration);
- G5 becomes 3 (import) and 5 (fixtures and docs), because the fixture work needs groups 2 and 4 done first while
  import's golden tests against hand-built schemas do not.

Single owners per wave, so groups of one wave touch disjoint files:
- **Wave 1:** group 1 owns `src/Karu.Metamodel/KeyDef.cs`, `src/Karu.Data/Records/KeyValues.cs`,
  `src/Karu.Model/Rules/KeyRules.cs`, `src/Karu.Model/MetamodelBuilder.Keys.cs`, `MetamodelBuilder.Storage.cs`,
  `src/Karu.Model/Diagnostics/Codes.cs`, `schemas/app.schema.json`, `src/Karu.Data/Migrations/MappedSchemaCheck.cs`.
- **Wave 2:** group 2 owns `src/Karu.Data/Query/` (new `KeyMatch.cs`, `QueryResolver.cs`, `ChildQueries.cs`) and its
  golden tests; group 3 owns `src/Karu.Data/Import/ModelImporter.cs` and its golden tests. No shared files.
- **Wave 3:** group 4 owns both providers' `*WriteBuilder.cs`, `src/Karu.Data/Records/{SavePipeline,AggregateWriter,
  CollectionActionStep}.cs`.
- **Wave 4:** group 5 owns `samples/legacy-orders/` and `docs/guide/build/existing-databases.md`.
- **Wave 5:** group 6 owns `src/Karu.Runtime/RecordKeyRoute.cs`, `src/Karu.Ui/`, `web/e2e/brownfield.spec.ts`.

Shared rules for every group:
- **Read first.** AGENTS.md, proposal.md, design.md and the delta specs of this change, plus
  `docs/design/karu-brownfield-plan.md` (B4, B12, Design section 2 "Composite specifics") and ADR-0045. Do not edit
  anything under `openspec/`.
- **Packages.** No new NuGet or npm package.
- **Commits.** Commit as `add-composite-keys: group <n>`.
- **Byte-identical output.** `samples/backoffice` and every single-key golden SQL, DDL and JSON file stay
  byte-identical. The only new or changed files are the ones each group's task list names.
- **Test entities.** Test every path you change with a composite-keyed fixture entity (two parts: a reference and an
  int, as `OrderLine`), built in code or a temp model folder, until group 5 lands `order_details`.
- **PostgreSQL.** `[PostgresFact]`/`PgSchema` of each test project; start the `karu-postgres` podman container
  (`src/Karu.Runtime/README.md`); PostgreSQL cases must run, not skip.
- **Backend gate.** Run it before reporting done. Background `dotnet test` with a 600 s timeout and wait on its log:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders`.
- **Frontend gate** (group 6, and the parent after any wave that changed `web/`): `cd web && npm ci && npm run build && npx playwright test`.

## 1. Metamodel and key rules

Dependencies: none.

Files:
- `src/Karu.Metamodel/KeyDef.cs` (`PartTypes`, `KeyDef.Composite(parts)`; `Single` keeps throwing above one part).
- `src/Karu.Data/Records/KeyValues.cs` (`KeyOf(KeyDef, IReadOnlyDictionary<string, object?> row)`,
  `RawParts(KeyDef, RecordKey)`; `KeyOf(KeyDef, object)` throws for a composite key naming the dictionary overload).
- `schemas/app.schema.json` (entity property `key`: array of 2+ field names; mutually exclusive with `id`).
- `src/Karu.Model/Diagnostics/Codes.cs` (`CompositeKeyDeclaration = "KARU342"`, the next free 3xx code after KARU341).
- New `src/Karu.Model/Rules/KeyRules.cs` additions (or a new file in the same rules folder) for: allowed part types
  (`int`, `string` with `max`, `uuid`, a reference to a single-key entity; `date`, `datetime`, `decimal`, `bool`,
  `enum` refused), `id`/`key` mutual exclusion, no reference to a composite entity (also touches
  `src/Karu.Model/Rules/` reference-resolution rules), no approval `on` a composite entity, no `children:` on a
  composite entity, and a composite entity as a child only of a single-key root.
- `src/Karu.Model/MetamodelBuilder.Keys.cs` (the `key:` branch building `KeyDef.Composite`, called from
  `MetamodelBuilder.cs`'s existing single call site).
- `src/Karu.Model/MetamodelBuilder.Storage.cs` (a mapped entity with `key:` takes its key columns from `columns:`,
  not `id:`).
- `src/Karu.Data/Migrations/MappedSchemaCheck.cs` (`CheckKey` compares every key column, in order, against the
  table's primary key or a matching unique index).
- Tests: new `tests/Karu.Metamodel.Tests/CompositeKeyDefTests.cs`, new `tests/Karu.Model.Tests/CompositeKeyTests.cs`,
  new `tests/Karu.Data.Sqlite.Tests/CompositeMappedKeyCheckTests.cs` and
  `tests/Karu.Data.PostgreSql.Tests/CompositeMappedKeyCheckTests.cs`.

- [ ] 1.1 `KeyDef.Composite` and `KeyValues`. Build a two-part and a three-part key from code-built `FieldDef`s;
      `PartTypes` matches each part's own type; `Single` throws on both. `KeyOf`/`RawParts` round-trip a reference +
      int key and an int + string key. Verify: `tests/Karu.Metamodel.Tests`, `tests/Karu.Data.Tests` (new
      `KeyValuesCompositeTests.cs`).
- [ ] 1.2 Declaration and part-type rules. Load `key: [order, product]` on an entity with a reference and an int
      field; load and reject each unsupported part type (date, datetime, decimal, bool, enum) with KARU342; reject
      both `id:` and `key:` together. Verifies the composite-keys scenarios "Order line keyed by order and product",
      "Date part refused" and "Both id and key declared".
- [ ] 1.3 Refusal rules. A reference to a composite entity, a query `from`/command `on`/approval `on` naming one, and
      `children:` on one are each refused with a positioned error; a composite entity may be a child of a
      single-key root. Verifies "Reference to a composite entity refused", "Approval on a composite entity
      refused", "Composite entity with children refused" and "Composite entity as a child of a single-key root".
- [ ] 1.4 Storage mapping. A mapped composite entity has no `id:` entry; its key fields are ordinary `columns:`
      entries; declaring `id:` on one is KARU716. Verifies "Composite-keyed entity has no id entry" and "Composite-
      keyed entity's key columns listed as ordinary columns".
- [ ] 1.5 `MappedSchemaCheck` on both providers, tables created in the test: a composite key matching the table's
      primary key in order passes; a primary key in the wrong column order is an error; a unique index covering the
      same columns in order also passes. Verifies "Composite key matches the primary key" and "Primary key in the
      wrong order".

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests --filter "FullyQualifiedName~CompositeKey" && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~KeyValues" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~CompositeMappedKeyCheck" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~CompositeMappedKeyCheck"`,
then the backend gate.

## 2. Reads: multi-column matching and golden SQL

Dependencies: after group 1.

Files:
- New `src/Karu.Data/Query/KeyMatch.cs` (`Match` builds one `RCompare` for a single-part key and an `RAll` of
  `RCompare`s for a composite one; an owner-qualified overload for child reads).
- `src/Karu.Data/Query/QueryResolver.cs` (`ById`, `ExistsKey`, `UniqueCountKey`, `MatchingKeys` (rewritten as `RAny`
  of `RAll`s for a composite key), `SnapshotsOfKeys`, `ReferencedByKey`, `AddIdTieBreak` appending every key column).
- `src/Karu.Data/Query/ChildQueries.cs` (`OwnedByKey`, `LiveIdsOfKey` through `KeyMatch`).
- Tests: new `tests/shared/CompositeKeyReadScenarios.cs`, run by new
  `tests/Karu.Data.{Sqlite,PostgreSql}.Tests/CompositeKeyReadTests.cs` (a composite-keyed table created in the test,
  one part a reference, one part an int); new goldens `golden/composite_key_*.sql` per dialect.

- [ ] 2.1 Get, exists, unique-count, matching, snapshots and referenced-by on a composite-keyed entity on both
      providers: each compiles to an `AND` of per-column equality, and the goldens show it. Verifies "Get an order
      line by its composite key".
- [ ] 2.2 Sort tie-break. A list query's `ORDER BY` ends with every key column, in key order, after any declared
      sort field; existing single-key golden SQL is unchanged. Verifies "Sort tie-break on two columns".
- [ ] 2.3 `MatchingKeys` with several composite keys: the compiled SQL is an `OR` of per-key `AND` groups, and a
      database run of it (not just the SQL text) returns exactly the matching rows on both dialects.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~CompositeKey|FullyQualifiedName~Golden" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~CompositeKey|FullyQualifiedName~Golden"`,
then the backend gate.

## 3. Import keys, hand-built schemas

Dependencies: after group 1.

Files:
- `src/Karu.Data/Import/ModelImporter.cs` (composite primary keys: `key: [...]` when unreferenced, `readOnly: true`
  with a warning when referenced; a foreign key to a composite key becomes plain fields with a warning).
- Goldens: new `tests/Karu.Data.Tests/Import/golden/composite-keys-{postgresql,sqlite}/`.
- Tests: `tests/Karu.Data.Tests/Import/ModelImporterTests.cs`.

- [ ] 3.1 Unreferenced composite key, from a hand-built schema on both dialects: `key: [...]` is emitted in key
      column order, each part a reference or a plain field per the existing single-column import rules. Output is a
      formatter fixed point and builds. Verifies "Composite key with no referencing table".
- [ ] 3.2 Referenced composite key: the table stays `readOnly: true` with a warning; the referencing table's foreign
      key becomes plain fields with its own warning. Verifies "Composite key that is itself referenced" and
      "Reference to a composite-keyed table".
- [ ] 3.3 The existing "Composite key" scenario of `model-import` (left out with a forward-reference warning, now
      superseded) is updated to the referenced case; confirm `DbImportFixtureTests` (today's fixtures, unaffected)
      still passes.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~Import" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~DbImport"`,
then the backend gate.

## 4. Writes, aggregates and collection actions

Dependencies: after group 2.

Files:
- `src/Karu.Data.Sqlite/SqliteWriteBuilder.cs` and `src/Karu.Data.PostgreSql/PostgreSqlWriteBuilder.cs` (`Update`,
  `SoftDelete`, `HardDelete`, `KeyExists`: one `AND`-joined condition per key column via
  `KeyValues.RawParts`; `IsGenerated` checks membership in `entity.Key.Parts`).
- `src/Karu.Data/Records/SavePipeline.cs` (the assigned-key existence check and update-changes-the-key refusal walk
  every key part, not just `entity.Id.Name`).
- `src/Karu.Data/Records/AggregateWriter.cs` (a composite child's "new vs existing" rule: looked up by full given key
  among the root's live children, not by `id` presence; `Validate`, `Write`, `Read`, `LiveIds`, `Cascade` use
  `KeyMatch`/`ChildQueries` for composite children).
- `src/Karu.Data/Records/CollectionActionStep.cs` (confirm its own single-field `key:` lookup is unaffected; add a
  regression test rather than a behaviour change).
- Tests: new `tests/shared/CompositeKeyWriteScenarios.cs` and `CompositeKeyAggregateScenarios.cs`, run by new
  `tests/Karu.Data.{Sqlite,PostgreSql}.Tests/CompositeKey{Write,Aggregate}Tests.cs`; new write goldens
  `golden/composite_key_write_*.sql` per dialect.

- [ ] 4.1 Insert, update, soft delete and hard delete of a composite-keyed entity on both providers: the INSERT names
      every key column; the UPDATE/DELETE WHERE clause ANDs every key column plus the live condition. Verifies
      "Insert names every key column" and "Update matches both columns".
- [ ] 4.2 Read-only key parts. A create missing one key part is 422 `required`; an update that changes one key part
      is 422 `readOnly`. Verifies "Create requires every key part" and "Update cannot change a key part".
- [ ] 4.3 Aggregate: a composite child of a single-key root, create with several lines, update (keep one unchanged,
      change one, add one, omit one so it is soft-deleted by its full key), delete with cascade. Verifies "Order line
      as a composite child", "Update one line among several" and "Omitted line is soft-deleted by its full key".
- [ ] 4.4 Platform records. Audit entries of a composite-keyed record hold the composite `record_key` text. Verifies
      "Audit entry for an order line". Collection-command regression: an existing single-key collection-command
      scenario (ADR-0033) still passes unchanged.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~CompositeKey|FullyQualifiedName~Aggregate|FullyQualifiedName~Collection" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~CompositeKey|FullyQualifiedName~Aggregate|FullyQualifiedName~Collection"`,
then the backend gate.

## 5. Fixtures, legacy-orders sample and docs

Dependencies: after groups 3 and 4.

Files:
- `samples/legacy-orders/fixtures/sqlite.sql` and `fixtures/postgresql.sql` (`order_details`: `order_id`,
  `product_id`, `quantity`, primary key `(order_id, product_id)`, foreign keys to `orders` and `products`).
- `samples/legacy-orders/features/sales/sales.app.yaml` (an `OrderDetail` entity with `key: [order, product]`, a
  child of `Order`'s `children:`) and `samples/legacy-orders/infra/storage/sales.yaml` (its mapping, no `id:`).
- `samples/legacy-orders/README.md`.
- Tests that pin the fixture's table list: `tests/Karu.Data.Sqlite.Tests/SchemaIntrospectorTests.cs` and
  `tests/Karu.Data.PostgreSql.Tests/SchemaIntrospectorTests.cs`; `tests/Karu.Cli.Tests/DbImportFixtureTests.cs` and
  its goldens; `tests/shared/MappedBehaviourScenarios.cs` plus one `[Fact]`/`[PostgresFact]` each in
  `MappedBehaviourTests.cs`; `tests/Karu.Runtime.Tests/LegacyOrdersApiTests.cs` and
  `tests/Karu.Model.Tests/LegacyOrdersSampleTests.cs`.
- Docs: `docs/guide/build/existing-databases.md` ("Keys" section gains a composite example and the unreferenced-vs-
  referenced import rule; remove any remaining "composite keys are not supported yet" note).

- [ ] 5.1 Fixtures and sample on both dialects. `karu db verify samples/legacy-orders` reports no error. The shared
      mapped behaviour tests cover list, get, create, update and delete of `OrderDetail` by its composite key.
      Verifies the storage-mapping "Composite key matches the primary key" on the real fixture.
- [ ] 5.2 Import of the fixture. `DbImportFixtureTests` imports `order_details` on both dialects as `key: [order,
      product]` (unreferenced in the fixture); goldens and the expected differences against the sample are updated
      once from reviewed output.
- [ ] 5.3 Docs. Every YAML and command example in the changed section runs on a scratch copy; paste real output.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~MappedBehaviour|FullyQualifiedName~SchemaIntrospector" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~MappedBehaviour|FullyQualifiedName~SchemaIntrospector" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~DbImport|FullyQualifiedName~DbVerify|FullyQualifiedName~LegacyOrders" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~LegacyOrders" && dotnet test tests/Karu.Model.Tests --filter "FullyQualifiedName~LegacyOrders"`,
then the backend gate.

## 6. API, RecordKeyRoute, UI metadata and Playwright

Dependencies: after groups 4 and 5.

Files:
- `src/Karu.Runtime/RecordKeyRoute.cs` (`RecordKey.TryParse(text, entity.Key.PartTypes, ...)` instead of one
  `KeyType`).
- `src/Karu.Ui/EffectiveUi.cs`/`UiMetadata.cs` (confirm every key field of a composite entity is `key: true` on its
  form, first in declared order; add a test rather than a behaviour change if none is needed).
- `web/e2e/brownfield.spec.ts` (composite detail URL round trip for `order_details`'s key, and a key part with a
  comma and a slash, per the design plan's G4 Playwright scope).
- Tests: new `tests/Karu.Runtime.Tests/CompositeKeyRouteTests.cs` and `CompositeKeyApiTests.cs` with a fixture model
  under `tests/Karu.Runtime.Tests/fixtures/composite-keys/` (a managed `Order` with a composite-keyed child
  `OrderLine`, `key: [order, product]`, where `product` is a string with a comma and a slash in one test row); a
  PostgreSQL counterpart; new `tests/Karu.Ui.Tests/CompositeKeyFieldMetadataTests.cs`.

- [ ] 6.1 Route. Over HTTP: a composite key `10248,11` in a detail URL, and a composite key whose string part has a
      comma and a slash (percent-escaped per `add-record-keys`' existing rules) round-trips through GET, PUT and
      DELETE. Verifies "Get an order line by its composite key" end to end.
- [ ] 6.2 UI metadata. Every part of a composite key is `key: true` and appears first on the entity's form, in key
      order.
- [ ] 6.3 Playwright on the real `samples/legacy-orders` runtime (port 5182, `web/e2e/serve.sh`): open an order and
      see its `order_details` lines; open one line's detail by its composite key; create a line with a product key
      containing `/` and `,` and open it. Then run the frontend gate on the full suite.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~CompositeKey" && dotnet test tests/Karu.Ui.Tests --filter "FullyQualifiedName~CompositeKey" && (cd web && npm ci && npm run build && npx playwright test)`,
then the backend gate.

## 7. Integration only

Dependencies: after group 6.

- [ ] 7.1 Full gate with `KARU_TEST_POSTGRES` set, confirming from the test logs that no PostgreSQL test was skipped:
      `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && openspec validate add-composite-keys && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders && (cd web && npm ci && npm run build && npx playwright test)`.
- [ ] 7.2 Greenfield and single-key byte-identity: `git diff --stat origin/main -- samples/backoffice tests/*/golden`
      shows only the new composite-key goldens and the files group 3's import update names.
- [ ] 7.3 Remaining single-part assumptions. Grep `src/` for `\.Key\.Single\b`, `\.Key\.Type\b` outside the files that
      intentionally guard the single-key case, and `KeyOf(entity\.Key, [^,)]+\)` with a single raw value passed to a
      composite key. Report each hit that remains, with why it is not reachable by a composite key.
- [ ] 7.4 By hand: open `samples/legacy-orders`, create an order detail, change its quantity, remove it from the
      order, and confirm the My pending approvals and audit pages (if any approval or audit rule touches `Order`)
      show the composite `record_key` correctly.

## Workflow follow-up

- After apply and review, archive with `/openspec-archive-change add-composite-keys` and tick C5 in
  `docs/karu-brownfield.md`.
