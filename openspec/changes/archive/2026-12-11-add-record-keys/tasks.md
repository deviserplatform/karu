# Tasks: add-record-keys

ADR-0045 (`docs/adr/0045-record-keys-and-typed-single-ids.md`) was accepted on 8 December 2026. Start after the decision-maker has reviewed the
**please review** decisions of design.md (D3, D5, D6, D11, D13, D16).

## Dependency overview

```text
wave 1:  1  RecordKey and KeyDef (no dependency)                                   [prompt G1, part 1]
         2  Platform migration session hook (no dependency)                        [prompt G3, part 1]
         3  Web renderer (no dependency; the only browser group of wave 1)         [prompt G6]
wave 2:  4  id syntax, rules and model docs (after 1)                              [prompt G1, part 2]
         5  Managed keys in migrations and the schema check (after 1)              [prompt G1, part 3]
         6  Key values, reads and queries (after 1)                                [prompt G2, part 1]
         7  SDK, wire format, host bridge and testing fakes (after 1)              [prompt G5, part 1]
         8  Platform migration 7 (after 2)                                          [prompt G3, part 2]
wave 3:  9  Single-record writes and assigned keys (after 4, 5, 6, 7)              [prompt G2, part 2]
         10 Generator and sample extensions (after 4, 7)                           [prompt G5, part 2]
         11 Import keys (after 4, 5)                                               [prompt G7, part 1]
wave 4:  12 Aggregates and collection actions (after 9)                            [prompt G2, part 3]
         13 Commands, events, jobs and scenarios (after 9)                         [prompt G2b]
         14 API, RecordKeyRoute and UI metadata (after 5, 9)                       [prompt G4]
wave 5:  15 Platform records carry keys (after 8, 13, 14)                          [prompt G3, part 3]
wave 6:  16 Fixtures, legacy-orders sample, brownfield e2e and docs (after 3, 11, 15)  [prompt G7, part 2]
wave 7:  17 Integration only (after 10, 12, 16)
```

The prompt's groups are split to fit one Sonnet session (150 turns) each:
- G1 becomes 1, 4 and 5;
- G2 becomes 6, 9 and 12;
- G3 becomes 2, 8 and 15;
- G5 becomes 7 and 10;
- G7 becomes 11 and 16.

The groups of one wave own disjoint files. Single owners per wave:
- **Wave 1:** `src/Karu.Extensions.Sdk/RecordKey.cs` and `src/Karu.Metamodel/` (group 1);
  `src/Karu.Data/Platform/PlatformContracts.cs` and the providers' `*PlatformSql.cs` (group 2); `web/` (group 3).
- **Wave 2:**
  - group 4: `src/Karu.Model/`, `schemas/` and the model docs;
  - group 5: `src/Karu.Data/Migrations/` and the providers' `*TypeMapper.cs`/`*DdlGenerator.cs`;
  - group 6: the providers' `*ValueConverter.cs`, `src/Karu.Data/Dialect/StorageValues.cs`, `src/Karu.Data/Query/`,
    `src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs`, the record read files and `src/Karu.Metamodel/ConditionJson.cs`;
  - group 7: `src/Karu.Extensions.Sdk/` (except `RecordKey.cs`), `src/Karu.Extensions/`, `src/Karu.Extensions.Testing/`,
    `src/Karu.Data/Records/HandlerData.cs` and `src/Karu.Data/Records/RecordCalculations.cs`;
  - group 8: platform migrations, `src/Karu.Data/{Approvals,Audit,Notifications,Platform}/`,
    `src/Karu.Data/Commands/CommandRequestStore.cs` and `src/Karu.Data.SqlKata/PlatformQueryCompiler.cs`.
- **Wave 3:** group 9 owns the write path, group 10 `src/Karu.Extensions.Generator/`, group 11 `src/Karu.Data/Import/`.
- **Wave 4:**
  - group 12: `AggregateWriter.cs`, `CollectionActionStep.cs` and `WriteAudit.cs`;
  - group 13: `src/Karu.Data/{Commands,Events,Jobs}/` (except `CommandRequestStore.cs`) and `src/Karu.Scenarios/`;
  - group 14: `src/Karu.Runtime/` and `src/Karu.Ui/`.

Shared rules for every group:
- **Read first.** Before starting, read AGENTS.md, proposal.md, design.md and the delta specs of this change, plus
  `docs/design/karu-brownfield-plan.md` (B4, B5, B6, B12; Design section 2). Do not edit anything under `openspec/`.
- **Packages.** No new NuGet or npm package.
- **Commits.** Commit as `add-record-keys: group <n>`.
- **Byte-identical output.** `samples/backoffice` (model, snapshot, scripts), the UI metadata golden, integer-keyed JSON
  and wire messages, and every existing golden SQL, DDL and JSON file stay byte-identical. The only exceptions are the
  files design D16 names, and only in the group named there. Never regenerate an existing golden to make a test pass;
  new goldens are written once from reviewed output.
- **Transition.** `RecordKey` converts implicitly from and to `long` (design D2), so code outside your files keeps
  compiling. Replace `long` ids only in the files your group owns, and keep public signatures other groups call until
  the group that owns the caller changes it.
- **Test entities.** Test every path you change with a uuid-keyed and a string-keyed entity as well as an integer one.
  Until group 16, those come from code-built metamodels or test fixture folders, never from the shared samples.
- **PostgreSQL.** PostgreSQL tests use `[PostgresFact]` and `PgSchema` of their own test project, never a fixed schema
  name. Start the `karu-postgres` podman container (`src/Karu.Runtime/README.md`); PostgreSQL cases must run, not skip.
- **Backend gate.** Run it before reporting done. Give `dotnet test` a 600 s timeout (slow `/mnt/d` host), run it in the
  background, and wait on its log:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders`.
- **Frontend gate** (groups 3 and 16, and the parent after a wave that changed `web/` or API JSON):
  `cd web && npm ci && npm run build && npx playwright test`.

## 1. RecordKey and KeyDef

Dependencies: none.

Files:
- New `src/Karu.Extensions.Sdk/RecordKey.cs` (design D2).
- New `src/Karu.Metamodel/KeyDef.cs`, `src/Karu.Metamodel/EntityDef.cs` (optional `key` argument, `[JsonIgnore] Key`,
  `Id == Key.Single`), `src/Karu.Metamodel/FieldDef.cs` (`KeyType`, `ForDeclaredId`; `ForMappedId` gains an optional key
  type), and `ReferenceTarget` in the same file (`KeyType`) (design D4). `Karu.Metamodel` gains no project reference;
  the `KeyType` → `RecordKeyPartType` mapping is group 6's (`KeyValues`).
- Tests: new `tests/Karu.Extensions.Tests/RecordKeyTests.cs` and `tests/Karu.Metamodel.Tests/KeyDefTests.cs`.

- [x] 1.1 `RecordKey` single forms. Cover `Of`, `TryParse`, `Parse`, `Text`, equality and hash, and both implicit
      conversions:
      - integers `1`, `10248` and `9223372036854775807` are accepted; `0`, `-1`, `+1`, `007`, ` 7`, `7 ` and
        `9223372036854775808` are refused;
      - uuids: lowercase accepted, uppercase, braces, no hyphens and the empty string refused;
      - strings: `EU/WEST,2`, `A B`, `%`, `Zürich` and an emoji are accepted as is, the empty string refused;
      - `(long)RecordKey.Of(Guid)` throws `InvalidCastException` naming uuid.
      Verifies the record-keys scenarios "Three single keys", "Empty string key", "Leading zeros", "Uppercase uuid" and
      the extension-sdk scenarios "From and to long" and "Uuid key to long".
- [x] 1.2 Composite form. `Of("A,B", 1)` has text `A%2CB,1`, and `Of("50%", "x")` has `50%25,x`. Round trips go through
      `TryParse` with types. Refused: a wrong part count, `%2c` (lowercase hex), `%41`, a trailing `%`, an empty part,
      and a non-canonical integer part. Verifies "Composite with a comma", "Wrong part count" and "Composite key built
      from parts".
- [x] 1.3 `KeyDef` and metamodel.
      - A code-built entity without a key gets `KeyDef.Surrogate` (int, identity, not assigned).
      - A declared uuid, string and assigned int key is held as given.
      - `ReferenceTarget.KeyType` defaults to int.
      - Serializing `samples/backoffice`'s metamodel produces the same JSON as before: compare with a hash computed from
        the pre-change build and committed in the test, or with the existing serialization test pattern in
        `FixedLengthTests.cs`.
      - The `EntityDef` constructor refuses an assigned key on a child entity.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests --filter "FullyQualifiedName~RecordKey|FullyQualifiedName~SdkBoundary" && dotnet test tests/Karu.Metamodel.Tests`,
then the backend gate.

## 2. Platform migration session hook

Dependencies: none.

Files:
- `src/Karu.Data/Platform/PlatformContracts.cs`: the `IPlatformMigrationProvider.Session` default member, and the
  runner steps of design D12.
- `src/Karu.Data.Sqlite/SqlitePlatformSql.cs` (`Session` returns `SqliteMigrationSessionSql`). Leave
  `src/Karu.Data.PostgreSql/PostgreSqlPlatformSql.cs` unchanged unless it must state `null` explicitly.
- Tests: new `tests/Karu.Data.Sqlite.Tests/PlatformMigrationSessionTests.cs` and
  `tests/Karu.Data.PostgreSql.Tests/PlatformMigrationSessionTests.cs`.

- [x] 2.1 SQLite, with an overriding provider (the `ScriptOverride` pattern of `PlatformMigrationTests.cs`) that appends
      a test script.
      - A script that rebuilds a table other tables reference (create new, copy, drop, rename) succeeds.
      - A script that leaves a dangling reference fails with exit-3 text naming the script and the table, and nothing
        of it is committed.
      - A script that throws after a rebuild leaves the journal unchanged.
      - After each case, `PRAGMA foreign_keys` on a new command of the same connection reads 1.
      Verifies the platform-records scenarios "Failing script leaves foreign keys on" and "Broken reference found
      before commit" (the second without 0007).
- [x] 2.2 PostgreSQL. Startup with the hook absent behaves as before: the journal and checksums are unchanged, with and
      without `platformSchema`. The eight existing `IPlatformMigrationProvider` test doubles compile unchanged.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~PlatformMigration" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~PlatformMigration|FullyQualifiedName~PlatformSchema"`,
then the backend gate.

## 3. Web renderer

Dependencies: none. It must work with today's backend, which sends integer ids, no `recordKey` and no `key` (design D14).

Files:
- `web/src/app/core/metadata.ts` (`RecordBase.id`, `UiField.key`), `web/src/app/core/approvals.ts`
  (`recordId: number | string`, `recordKey?: string`), `web/src/app/core/notifications.ts` (record link `id`; notification
  ids stay `number`), `web/src/app/core/conditions.ts` (no `BigInt` coercion of ids).
- `web/src/app/templates/lookup.ts` (type, and `String()` equality at line 50), `list-template.ts` (`Row.id`),
  `my-approvals.ts` (`recordKey ?? String(recordId)`), `my-notifications.ts`, `form-template.ts` and/or
  `form-fields.ts` (`key: true` editable on create, read-only on edit), `detail-template.ts`.
- Any other template that builds a record URL. Grep `web/src` for `\.id\b`, `recordId` and `/api/` and fix each
  remaining URL to `encodeURIComponent(String(id))`.
- Tests: new `web/e2e/record-keys.spec.ts` (mocked API), `web/e2e/fixtures.ts` (string-keyed mock records: a
  `Territory` entity with metadata for list, detail and a create form whose `id` field has `key: true`), and the
  approval and notification mocks only where they need `recordKey` (grep `recordId` in `web/e2e`).

- [x] 3.1 Types and URLs. `npm run build` passes with the widened types, and no template keeps `id: number` for a
      record id.
- [x] 3.2 Mocked e2e cases:
      - open the territories `EU/WEST,2`, `A B` and `50%`, asserting the API request paths
        (`/api/data/sales/Territory/EU%2FWEST%2C2` and so on) and that each route's last segment decodes to the key;
      - a lookup with a uuid reference shows its option as selected;
      - a My approvals row with `recordKey` `"EU/WEST,2"` links to the territory detail, and a row with only `recordId`
        7 still links to `/catalogue/product/7`;
      - a notification link with a string `record.id`;
      - create a territory with `id` `EU/WEST` (the request body holds it), then the edit form shows `id` read-only.
      Verifies the web-renderer scenarios "Open the record", "String record key", "Detail of a string-keyed record",
      "Lookup keeps a string reference selected", "Create a territory with its code" and "Edit keeps the key read-only".
- [x] 3.3 Run the frontend gate on the full suite. It is the only browser run of wave 1, and the existing smoke tests
      against the real runtime must stay green.

Test: `cd web && npm ci && npm run build && npx playwright test`, then the backend gate (to confirm nothing else moved).

## 4. id syntax, rules and model docs

Dependencies: after group 1.

Files:
- `schemas/app.schema.json` (entity `id`, design D7) and `src/Karu.Model/Diagnostics/Codes.cs` (`IdDeclaration =
  "KARU341"`).
- New `src/Karu.Model/Rules/KeyRules.cs`, registered in `src/Karu.Model/Rules/ModelRules.cs`.
- New `src/Karu.Model/MetamodelBuilder.Keys.cs`, with its call site in `src/Karu.Model/MetamodelBuilder.cs`.
- `src/Karu.Model/MetamodelBuilder.Storage.cs` (the absent-`generate` defaults, design D7) and the storage rule file that
  raises KARU721 (find it with `grep -rn "KeyGeneration\b" src/Karu.Model/Rules`).
- `src/Karu.Model/Rules/QueryRules.cs` (uuid and string literals for ids and references).
- `SchemaCheck` only for the "must be one of" message.
- Docs: `docs/guide/build/entities-and-fields.md` (a new "Ids" section after "Declare an entity": the forms, assigned
  ids on create, JSON form, what is not supported) and `docs/guide/reference/model-files.md` (`id:` in the application
  file, and the `id.generate` pairing in "The storage file").
- Tests: new `tests/Karu.Model.Tests/EntityIdTests.cs` and new `tests/Karu.Model.Tests/StorageKeyPairingTests.cs`.
  Change `tests/Karu.Model.Tests/StorageMetamodelTests.cs` and any test that pins the old KARU721 message (grep
  `KARU721` in `tests/`) only for the reworded message.

- [x] 4.1 Syntax. Load and build each form:
      - `id: int`, `id: uuid`, `{ type: uuid, assigned: true }`, `{ type: string, assigned: true, max: 20 }` and
        `{ type: int, assigned: true }`;
      - check the metamodel key of each;
      - `id: int` builds exactly like no `id:`, with the same metamodel and snapshot.
      Verifies the metamodel scenarios "Declared string id", "Uuid id" and "Reference to a uuid entity", and the
      extension-sdk scenario "Compiler and runtime agree on ids" for the runtime side.
- [x] 4.2 Errors.
      - KARU341 cases: string without `max`, generated string, `max` on uuid, and an assigned id on a child.
      - Schema error for `id: long` and for an unknown key inside `id:`.
      - Every KARU721 pairing of design D7, on mapped entities.
      - A uuid literal in a condition on a uuid reference is accepted; an integer literal there is KARU322.
      Verifies "String id without max", "Generated string id", "Unknown id type", "Assigned id on a child", "Assigned id
      refused", "Assigned id with a generated column" and "Uuid key with identity".
- [x] 4.3 Docs. Every YAML example in the two pages loads (copy each into a temp model in a test, or check them by
      running `karu validate` on a scratch folder and say so in the report), and the KARU341 and KARU721 messages quoted
      there match design D7.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests`, then the backend
gate.

## 5. Managed keys in migrations and the schema check

Dependencies: after group 1.

Files:
- `src/Karu.Data/Migrations/ModelSnapshot.cs` (optional `key`, `assigned`, `max` properties, design D5),
  `src/Karu.Data/Migrations/AlterDiff.cs` (refusal), `src/Karu.Data/Migrations/MappedSchemaCheck.cs` (`FamilyFits` and
  `CheckKey` by key type; reference columns against the target key type).
- `src/Karu.Data.Sqlite/SqliteTypeMapper.cs`, `src/Karu.Data.Sqlite/SqliteDdlGenerator.cs`,
  `src/Karu.Data.PostgreSql/PostgreSqlTypeMapper.cs`, `src/Karu.Data.PostgreSql/PostgreSqlDdlGenerator.cs`.
- Tests: new `tests/Karu.Data.Tests/Migrations/DeclaredIdSnapshotTests.cs`, new
  `tests/Karu.Data.Sqlite.Tests/DeclaredIdDdlTests.cs`, new `tests/Karu.Data.PostgreSql.Tests/DeclaredIdDdlTests.cs`,
  and new `tests/Karu.Data.{Sqlite,PostgreSql}.Tests/MappedKeyTypeCheckTests.cs`. Add new DDL goldens only under new
  names (`golden/declared_id_*.sql`).

- [x] 5.1 Snapshot.
      - Entities with each declared form write the D5 properties in the D5 order and parse back to the same keys.
      - `samples/backoffice/migrations/model-snapshot.json` and every committed `model-snapshot.json` under `tests/`
        parse and re-serialize byte-identical.
      - `karu migrations check samples/backoffice` reports nothing.
      Verifies "Backoffice unchanged" and "Uuid entity in the snapshot".
- [x] 5.2 DDL on both dialects.
      - Create the D5 table for each form and run it on a real database.
      - A uuid row inserted without `id` gets a lowercase version-4 uuid on both dialects: match the canonical pattern,
        and check that the version nibble is 4.
      - A string key outside 1..max is refused by the check.
      - Reference columns to uuid and string targets get the matching type.
      Verifies "Uuid entity on both dialects", "Assigned string entity" and the entity-references scenario "Reference to
      a uuid key" (storage part).
- [x] 5.3 Alter refusal. Changing `Brand` from the default id to `id: uuid`, from assigned to generated, or changing
      `max` is refused with the D5 message by `migrations add` and `migrations check`, and no script is written. Use code
      or temp-folder models, as the existing `AlterDiff` tests do. Verifies "Int to uuid".
- [x] 5.4 Mapped key check on both providers, with tables created in the test. Cover a uuid key on a PostgreSQL `text`
      column, a string key on `varchar(10)` with `max: 20`, a reference to a string key on an `integer` column, and
      matching cases with no error. Verifies the mapped-schema-check scenarios "Uuid key on a text column on
      PostgreSQL", "String key longer than the column" and "Reference to a string key on an integer column".

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~Migration|FullyQualifiedName~Snapshot" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~DeclaredId|FullyQualifiedName~MappedKeyType|FullyQualifiedName~MappedSchemaCheck|FullyQualifiedName~Ddl" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~DeclaredId|FullyQualifiedName~MappedKeyType|FullyQualifiedName~MappedSchemaCheck|FullyQualifiedName~Ddl" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~Migration"`,
then the backend gate.

## 6. Key values, reads and queries

Dependencies: after group 1.

Files:
- New `src/Karu.Data/Records/KeyValues.cs` (design D8), plus `src/Karu.Data/Records/RefValue.cs`, `RecordJson.cs`,
  `RecordReader.cs`, `SnapshotReader.cs`, `FieldRules.cs` (reference values only; assigned ids are group 9) and
  `RecordService.cs`.
  - `RecordService` changes its read methods to `RecordKey`. `Update` and `Delete` take `RecordKey` and pass it on with
    the conversion until group 9 changes the pipeline.
- `src/Karu.Data/Query/QueryResolver.cs`, `ChildQueries.cs`, `QueryParams.cs`, `UserFilters.cs`,
  `src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs` (string-key `COLLATE "C"` tie-break on PostgreSQL, design D9).
- `src/Karu.Data.Sqlite/SqliteValueConverter.cs`, `src/Karu.Data.PostgreSql/PostgreSqlValueConverter.cs`,
  `src/Karu.Data/Dialect/StorageValues.cs`, `src/Karu.Metamodel/ConditionJson.cs`.
- Tests:
  - new `tests/shared/RecordKeyReadScenarios.cs`, run by new `tests/Karu.Data.Sqlite.Tests/RecordKeyReadTests.cs` and
    `tests/Karu.Data.PostgreSql.Tests/RecordKeyReadTests.cs` (mapped tables created in the test: a uuid table with a
    default, a string-keyed table referencing it);
  - new goldens `golden/key_*.sql` per dialect;
  - new `tests/Karu.Data.Tests/Records/KeyValuesTests.cs`.

- [x] 6.1 Values.
      - `FromDb` and `ToDb` per key type on both dialects: PostgreSQL `uuid` ⇄ lowercase string with a `Guid`
        parameter; text keys; `char(n)` keys trimmed.
      - `RecordJson` writes an int id as a number and uuid and string ids as strings.
      - `RefValue` carries the key.
      - One test process uses both providers and checks that a PostgreSQL uuid parameter is not rewritten by the SQLite
        `Guid` handler.
      Verifies the record-keys scenarios "Integer id stays a number" and "String id", and the data-api scenario "Uuid id
      as string".
- [x] 6.2 Reads on both providers:
      - list with default sort, get by key, exists, lookup (display order, and `q` equal to a key);
      - reference display `{ id: "<u>", display }`;
      - `p.` reference parameters and user filters on a uuid reference (a bad value is 400);
      - snapshots and referenced-by.
      - Sorting by the string key gives `B`, `a/1`, `b`, `Ä` on both providers.
      - Existing greenfield golden SQL is unchanged, and the new `key_*` goldens show the `COLLATE "C"` tie-break only for
        string keys.
      Verifies "Territory with a uuid shipper", "Sort by string key", "Read by a string key with a slash" (engine part)
      and the storage-mapping "String key with a slash and a comma" (read part).
- [x] 6.3 Conditions. `ConditionJson` and row filters accept a string value for a uuid or string id or reference and
      refuse a number there.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~KeyValues|FullyQualifiedName~FieldRules|FullyQualifiedName~Condition" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~RecordKey|FullyQualifiedName~Golden|FullyQualifiedName~Reference|FullyQualifiedName~Lookup" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~RecordKey|FullyQualifiedName~Golden|FullyQualifiedName~Reference|FullyQualifiedName~Lookup"`,
then the backend gate.

## 7. SDK, wire format, host bridge and testing fakes

Dependencies: after group 1.

Files:
- `src/Karu.Extensions.Sdk/`: `EntityRecord.cs`, `EventRecord.cs`, `HandlerData.cs` (`IHandlerData`), `WireFormat.cs`
  (`RecordRef`, id read and write), `HandlerResult.cs`, `SubscriberResult.cs`, `Invocation.cs` (`WriteRequest`),
  `Jobs.cs` (`JobRow.Key`, `JobContext.Run(string, RecordKey, ...)`), `Schemas.cs` (`key` on id and reference fields),
  `README.md` (keys, and the rebuild note).
- `src/Karu.Extensions/InProcessInvoker.cs`, `src/Karu.Extensions/SchemaMap.cs`.
- `src/Karu.Data/Records/HandlerData.cs` (implements the new `IHandlerData`; uses the pipeline with the conversion until
  group 9) and `src/Karu.Data/Records/RecordCalculations.cs` (`RecordRef` from `RefValue`).
- `src/Karu.Extensions.Testing/FakeHandlerData.cs`, `FakeJobContext.cs`, `ExtensionTestHost.cs` (design D13).
- Tests: new `tests/Karu.Extensions.Tests/RecordKeyWireTests.cs` and `tests/Karu.Extensions.Tests/EntityRecordKeyTests.cs`,
  and new tests in `tests/Karu.Extensions.Testing.Tests/RecordKeyHelperTests.cs`.

- [x] 7.1 SDK members. Test `Key`, `SourceKey`, `RecordRef.Key` and `JobRow.Key` for int, uuid and string records.
      `Id`/`SourceId` of a non-int record throw naming `Key`. `IHandlerData.Run(string, long)` forwards to the
      `RecordKey` overload. Verifies "Long id of a string record".
- [x] 7.2 Wire.
      - Integer-keyed invocation, event, subscriber and job messages are byte-identical to before: capture them in the
        test from the current output and compare text.
      - A string-keyed record, a uuid reference and a string event source round-trip.
      - The schema marks non-int keys with `"key"` only.
      Verifies "Integer wire unchanged" and "String key on the wire".
- [x] 7.3 Fakes and samples.
      - `FakeHandlerData`, `FakeJobContext` and `ExtensionTestHost` take `RecordKey`.
      - `samples/backoffice/extensions/*` and their tests compile and pass unchanged (`dotnet test` on the sample test
        project). No sample file may be edited; if one has to change, stop and report.
      Verifies "Existing handler unchanged".

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests && dotnet test tests/Karu.Extensions.Testing.Tests && dotnet test samples/backoffice/extensions/Catalogue.Extensions.Tests && dotnet test samples/backoffice/extensions/Customers.Extensions.Tests`,
then the backend gate.

## 8. Platform migration 7

Dependencies: after group 2.

Files:
- New `src/Karu.Data.Sqlite/migrations/sqlite/0007_record_keys.sql` and
  `src/Karu.Data.PostgreSql/migrations/postgresql/0007_record_keys.sql` (design D12), plus their entries in the
  `Scripts` lists of `SqlitePlatformSql.cs` and `PostgreSqlPlatformSql.cs`. Check that the csproj embedding glob picks
  them up.
- `src/Karu.Data/Platform/PlatformQueries.cs` and `PlatformContracts.cs` (the column names), and
  `src/Karu.Data.SqlKata/PlatformQueryCompiler.cs` (`EXISTS`, `r.record_key`, design D12).
- The stores that name the columns: `src/Karu.Data/Approvals/ApprovalRepository.cs`, `ApprovalAuditWriter.cs`,
  `ApprovalPendingService.cs`, `src/Karu.Data/Audit/AuditTrailWriter.cs`,
  `src/Karu.Data/Notifications/NotificationStore.cs` and `src/Karu.Data/Commands/CommandRequestStore.cs`. They bind the
  key as text and read it back as `long` (their C# types are group 15's).
- Goldens (D16): `tests/Karu.Data.PostgreSql.Tests/golden/mapped_approval_pending.postgresql.sql`,
  `golden/approval_pending_platform_schema.postgresql.sql`, `tests/Karu.Data.Sqlite.Tests/golden/mapped_approval_pending.sqlite.sql`.
- Tests:
  - New `tests/Karu.Data.Sqlite.Tests/PlatformMigration7Tests.cs`, `tests/Karu.Data.PostgreSql.Tests/PlatformMigration7Tests.cs`
    and `tests/Karu.Runtime.Tests/PlatformMigration7SchemaTests.cs` (PostgreSQL with `platformSchema`).
  - Fix every test that names `record_id` or `target_record_id` in SQL or pins the journal. Start from
    `grep -rln "record_id\|\[1, 2, 3, 4, 5, 6\]\|6:0006_command_requests" tests`. The expected list is in design D16
    and the inventory: the `PlatformMigration*Tests`, `RegistrySyncTests`, `PlatformSchema*Tests`, `AuditWriterTests`,
    `AuditTrail*`, `NotificationTriggerFixture`, `ApprovalEscalationRunFixture`, `ApprovalCancellationTests`,
    `NotificationDocsTests`, `AuditApiTests`, `SampleAuditApiTests`, `NotificationTriggerApiFixture`,
    `SampleStoredRoleApiTests`, `SampleJobApiTests`, `ScenarioSampleCompatibilityTests`, `CollectionCommandScenarios`
    and `HandlerDataGenerationTests` (only if its `record_id` is platform SQL).
  - List each file changed in the report.
- Docs: `docs/design/platform-tables.md` (remove the "until it is applied" note; fix anything the implementation
  changed) and `docs/guide/host/upgrading.md` (a "Platform migration 7" note under "Upgrading Karu": what it changes,
  the PostgreSQL rewrite and lock, a row-count estimate query, back up first, no down script).

- [x] 8.1 Upgrade with rows, on both dialects. Build a platform database at version 6 by running only scripts 1–6 (the
      `Partial` provider pattern of `PlatformMigration5Tests`), insert one row of every table that touches record 42,
      then start.
      - Journal version 7.
      - Every row kept with key `42`.
      - SQLite `foreign_key_check` is empty, and the `sqlite_sequence` values are kept.
      - Every index and check exists on the key, and no `record_id` remains (catalog query).
      - The pending uniqueness and the non-empty command request check reject bad rows.
      - The record approvals, notification inbox and idempotent replay of record 42 work.
      Verifies "Upgrade from version 6 with rows", "Fresh database" and "Pending uniqueness on the key".
- [x] 8.2 PostgreSQL in a platform schema. Same upgrade with `platformSchema` (`<PgSchema.Name>_karu`), plus a business
      table in the test schema that stays untouched, and the journal in the platform schema. Verifies "Upgrade in a
      platform schema".
- [x] 8.3 SQLite failure. With 0007 replaced by a copy that fails after the first rebuild, startup exits 3, the
      database is still at version 6 with its rows, and `PRAGMA foreign_keys` reads 1. Verifies "Failing script leaves
      foreign keys on" for 0007.
- [x] 8.4 `EXISTS`. The three goldens show the D12 comparison. A pending approval on a mapped `char(5)`-keyed entity,
      built in a PostgreSQL test, is listed. `PlatformNameSourceTests` passes.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Platform|FullyQualifiedName~Approval|FullyQualifiedName~Audit|FullyQualifiedName~Notification" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Platform|FullyQualifiedName~Approval|FullyQualifiedName~Audit|FullyQualifiedName~Notification" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Platform|FullyQualifiedName~Audit|FullyQualifiedName~Notification|FullyQualifiedName~Registry"`,
then the backend gate.

## 9. Single-record writes and assigned keys

Dependencies: after groups 4, 5, 6 and 7.

Files:
- `src/Karu.Data/Dialect/Contracts.cs` (`IWriteBuilder.Update/SoftDelete/HardDelete` take the key value).
- `src/Karu.Data.Sqlite/SqliteWriteBuilder.cs` and `src/Karu.Data.PostgreSql/PostgreSqlWriteBuilder.cs`: the insert
  names an assigned key, and leaves a generated one out and reads it with `RETURNING`.
- `src/Karu.Data/Records/SavePipeline.cs` (`RefId`, `value is long refId` and the other key choke points, `WriteOutcome`
  use, `CheckUnique`, the assigned-key existence check of design D6), `WriteOutcome.cs` (`RecordKey? Id`),
  `RootSave.cs`, `SaveScope.cs` (record ids only; audit entry ids stay `long`), `FieldRules.cs` (assigned `id` on
  create and update, D6), `RecordService.cs` (the calls into the pipeline), `src/Karu.Data/Records/HandlerData.cs`
  (drop the transition conversion), and the error mappers' unique-violation parsing (find them with `grep -rln "ux_"
  src/Karu.Data.*`).
- Tests: new `tests/shared/RecordKeyWriteScenarios.cs`, run by new `tests/Karu.Data.Sqlite.Tests/RecordKeyWriteTests.cs`
  and `tests/Karu.Data.PostgreSql.Tests/RecordKeyWriteTests.cs`; new write goldens `golden/key_write_*.sql` per dialect.

- [x] 9.1 Generated keys on both providers: create a uuid record (mapped with `generate: default`, and managed with the
      group 5 DDL); update and delete it by key. Verifies "Create with a generated uuid", "Uuid key with a database
      default", and the storage-mapping "Identity key" and "Sequence key" (unchanged, still green).
- [x] 9.2 Assigned keys: create, update and delete string and int records.
      - Required key, wrong JSON kind, a non-canonical uuid, `max` counted in characters (`Zürich`, an emoji).
      - A duplicate key, also against a soft-deleted row and in a concurrent-insert race (the unique-violation mapping).
      - Update with a different `id` (`readOnly`) and the same `id` (accepted).
      - A key with `/`, `,`, `%` and a space.
      Verifies "Create a territory", "Missing assigned key", "Duplicate assigned key", "Key too long", "Update cannot
      change the key", "Assigned integer key" and "String key with a slash and a comma" (write part).
- [x] 9.3 References on write: a uuid reference as a JSON string is accepted; a number for it, or a string for an int
      reference, is `type`; an unknown key is `reference`. Verifies "Reference to a uuid key" (write) and "Reference that
      is not a number".
- [x] 9.4 Handler data. A handler's `Create` returns the new uuid or string key, and `Run` on that key works. Integer
      handler tests are unchanged. Greenfield golden write SQL is unchanged.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~FieldRules|FullyQualifiedName~Records" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~RecordKey|FullyQualifiedName~Golden|FullyQualifiedName~Record|FullyQualifiedName~Handler|FullyQualifiedName~Mapped" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~RecordKey|FullyQualifiedName~Golden|FullyQualifiedName~Record|FullyQualifiedName~Handler|FullyQualifiedName~Mapped"`,
then the backend gate.

## 10. Generator and sample extensions

Dependencies: after groups 4 and 7.

Files:
- `src/Karu.Extensions.Generator/Projection.cs` (read `id:` like the builder), `Emission.cs` (`Key`; `Id` only for
  int keys; reference write type), `DataEmission.cs` (typed `Run`/`Create`, `ref` query parameters), `EventEmission.cs`
  (`SourceKey`) and `Resolution.cs` (the `Key` collision rule, design D13).
- `tests/Karu.Extensions.Generator.Tests/golden/sample-generated-sha256.json` (regenerated once, D16).
- Tests: new `tests/Karu.Extensions.Generator.Tests/RecordKeyGenerationTests.cs`, an extension to
  `ProjectionParityTests` for `id:`, and a consumer build of a uuid/string model (the `ConsumerBuildTests` pattern).

- [x] 10.1 Emission. Test with a model holding int, uuid and string entities and references:
      - `Key` on every view, `Id` only on int-keyed views;
      - `SourceKey` on event views;
      - typed `Create` returns `RecordKey` for uuid and string entities and `Int64` for int ones;
      - a reference write type is `RecordKey` only for non-int targets;
      - an entity with a field named `key` gets no generated `Key` and no diagnostic.
      Verifies "Uuid entity view".
- [x] 10.2 Parity. The projection and `MetamodelBuilder` give every entity of each `id:` form the same key type and
      assignment. Verifies "Compiler and runtime agree on ids" (compiler side).
- [x] 10.3 Sample. Regenerate the hash file. Check that the only difference in every generated sample file is the added
      `Key` line (diff the generated text before and after in the report), and that `samples/backoffice` extensions and
      their tests compile and pass unchanged.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Generator.Tests && dotnet test samples/backoffice/extensions/Catalogue.Extensions.Tests && dotnet test samples/backoffice/extensions/Customers.Extensions.Tests`,
then the backend gate.

## 11. Import keys

Dependencies: after groups 4 and 5.

Files:
- `src/Karu.Data/Import/ModelImporter.cs` (keys, design D15; references to uuid and string keys), `ImportYaml.cs`
  (`id:` in the application file), `ImportModel.cs` (`ImportEntityEntry` key fields), and `ImportTypes.cs` (string key
  max).
- Goldens: `tests/Karu.Data.Tests/Import/golden/keys-postgresql/*` and `keys-sqlite/*` (D16), plus new cases
  `golden/keys-uuid-string-{postgresql,sqlite}/`.
- Tests: `tests/Karu.Data.Tests/Import/ModelImporterTests.cs`. Also `tests/Karu.Cli.Tests/DbImportFixtureTests.cs` and
  its goldens, but only if the current fixtures' output changes (report why).

- [x] 11.1 Keys, from hand-built schemas on both dialects:
      - uuid with `gen_random_uuid()` gives `id: uuid` and `generate: default`;
      - uuid without a default gives an assigned uuid;
      - `char(2)`, `varchar(20)`, `text` (max 255 plus the warning) and SQLite `TEXT`/`VARCHAR(20)` give string keys;
      - an assigned int (writable now) and a constant default give `assigned: true`;
      - a timestamp key is left out with a warning;
      - composite keys keep the add-composite-keys warning.
      Every output is a formatter fixed point and builds. Verifies the model-import scenarios "Assigned integer key",
      "Constant default on the key", "Uuid key with a default", "String key" and "Key of an unsupported type".
- [x] 11.2 References. A foreign key to a uuid- or string-keyed imported table becomes a reference. Verifies "Territory
      references a shipper" (hand-built schema).
- [x] 11.3 Fixture import. `DbImportFixtureTests` on both dialects still passes against today's fixtures. The new tables
      arrive in group 16.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~Import" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~DbImport"`,
then the backend gate.

## 12. Aggregates and collection actions

Dependencies: after group 9.

Files:
- `src/Karu.Data/Records/AggregateWriter.cs` (child ids, owner keys, cascades, `LiveIds`, `ExistingIds`),
  `src/Karu.Data/Records/CollectionActionStep.cs`, `src/Karu.Data/Records/WriteAudit.cs` (record key; audit entry ids
  stay `long`).
- Tests: new `tests/shared/RecordKeyAggregateScenarios.cs`, run by new
  `tests/Karu.Data.{Sqlite,PostgreSql}.Tests/RecordKeyAggregateTests.cs`.

- [x] 12.1 A uuid-keyed root with int children, and an int root with uuid-generated children, on both providers:
      - create with children, update (keep, change, remove items by key), delete with cascade;
      - a child item `id` of the wrong JSON kind is 422 `type`;
      - read-only collections.
      Greenfield aggregate tests are unchanged.
- [x] 12.2 Collection actions on a string-keyed root. Audit entries of the root and the children hold the canonical
      keys.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Aggregate|FullyQualifiedName~Collection|FullyQualifiedName~RecordKey|FullyQualifiedName~Audit" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Aggregate|FullyQualifiedName~Collection|FullyQualifiedName~RecordKey|FullyQualifiedName~Audit"`,
then the backend gate.

## 13. Commands, events, jobs and scenarios

Dependencies: after group 9.

Files:
- `src/Karu.Data/Commands/CommandService.cs` (`Run`, `RunForJob`) and `src/Karu.Data/Commands/RecordActions.cs`.
- `src/Karu.Data/Events/EventDispatcher.cs`, `src/Karu.Data/Events/EventPayload.cs`.
- `src/Karu.Data/Jobs/PlatformJobContext.cs`. Run ids stay `long`; row and command record ids become keys.
- `src/Karu.Scenarios/ScenarioRecordResolver.cs`, `ScenarioSeeder.cs`, `ScenarioSteps.cs` (record targets; the
  assignment id stays `long`) and `ScenarioExpectations.cs`.
- Tests: new `tests/shared/RecordKeyCommandScenarios.cs`, run by new
  `tests/Karu.Data.{Sqlite,PostgreSql}.Tests/RecordKeyCommandTests.cs`; new `tests/Karu.Cli.Tests/RecordKeyScenarioTests.cs`
  with a fixture model under `tests/Karu.Cli.Tests/fixtures/scenarios/record-keys/`.

- [x] 13.1 A custom command and a standard command on a string-keyed record. Record actions per key. An event from it
      reaches a subscriber with `SourceKey`, and the subscriber writes to a uuid-keyed entity. A job queries uuid rows
      and runs a command per `JobRow.Key`. Verifies "Handler on a uuid entity".
- [x] 13.2 Scenarios. A scenario file seeds, updates, selects and expects uuid- and string-keyed records, including a
      reference expectation; `karu test` passes on SQLite (and on PostgreSQL when the scenario tests run there).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Command|FullyQualifiedName~Event|FullyQualifiedName~Job|FullyQualifiedName~RecordKey" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Command|FullyQualifiedName~Event|FullyQualifiedName~Job|FullyQualifiedName~RecordKey" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~Scenario"`,
then the backend gate.

## 14. API, RecordKeyRoute and UI metadata

Dependencies: after groups 5 and 9.

Files:
- New `src/Karu.Runtime/RecordKeyRoute.cs` (design D10), `src/Karu.Runtime/ApiEndpoints.cs` (every record route,
  `IdOf`; `ParseId` removed), `src/Karu.Runtime/ApprovalEndpoints.cs` (only the record approvals route's key read).
- `src/Karu.Ui/EffectiveUi.cs` and `src/Karu.Ui/UiMetadata.cs` (`UiField.Key`, omitted when null; the assigned `id`
  field first on forms).
- Tests:
  - new `tests/Karu.Runtime.Tests/RecordKeyRouteTests.cs` and `tests/Karu.Runtime.Tests/RecordKeyApiTests.cs`, with a
    fixture model `tests/Karu.Runtime.Tests/fixtures/record-keys/` (managed `Shipper` with `id: uuid`, `Territory` with an
    assigned string key and `shipper: { ref: Shipper }`, `Region` with an assigned int key). Generate its migrations with
    `karu migrations add`.
  - Postgres counterpart `PostgresRecordKeyApiTests.cs`.
  - New `tests/Karu.Ui.Tests/KeyFieldMetadataTests.cs`.
  - `tests/Karu.Runtime.Tests/RecordByIdApiTests.cs` only for a new `007` case.

- [x] 14.1 Route. Over HTTP, test the keys `A/B` (as `A%2FB`) against `A%2FB` (as `A%252FB`), `A+B`, `A B` (`%20`),
      `A,B`, `50%` (`50%25`), `Zürich`, a malformed escape (`%zz` → 404), and `/Product/007` (404). GET, PUT, DELETE and
      the command route use the raw segment. Verifies the record-keys scenarios "Slash and its escape stay distinct",
      "Plus, space, comma and non-ASCII" and "Non-canonical integer in a URL", and the data-api "Read by a string key
      with a slash".
- [x] 14.2 API. On SQLite and PostgreSQL: create, read, list, update and delete for the fixture entities, with the
      JSON id forms; the record approvals route with a string key (no approvals declared, `items: []`). Every existing
      Runtime test still passes unchanged. Verifies "Create a territory" and "Update cannot change the key" end to end.
- [x] 14.3 UI metadata. The assigned `id` is the first form field with `key: true` (string: `maxLength`; int: `min: 1`).
      Generated ids get no form field. `tests/Karu.Ui.Tests/golden/product-metadata.json` is unchanged.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests && dotnet test tests/Karu.Ui.Tests`,
then the backend gate. The parent runs the frontend gate after wave 4, because the UI metadata changed.

## 15. Platform records carry keys

Dependencies: after groups 8, 13 and 14.

Files:
- `src/Karu.Data/Approvals/*` (`ApprovalRequest.RecordId`, `ApprovalEngine`, `ApprovalDecisionService`,
  `ApprovalStateHooks`, `ApprovalEscalationService`, `ApprovalPendingService` (the `recordKey`/`recordId` item),
  `ApprovalRecordService`, `ApprovalAuditWriter`).
- `src/Karu.Data/Audit/AuditTrailWriter.cs` (`RecordId < 1` check → a key).
- `src/Karu.Data/Notifications/{NotificationStore,NotificationService,NotificationInboxService,DeliveryRunner}.cs` and
  `src/Karu.Data/Commands/CommandRequestStore.cs`: `RecordKey` end to end, removing group 8's `long.Parse`.
- `src/Karu.Scenarios/ScenarioApprovalExpectations.cs`.
- `src/Karu.Runtime/ApprovalEndpoints.cs` (pending JSON, design D11) and `src/Karu.Runtime/NotificationEndpoints.cs`
  (record link `id`).
- `src/Karu.Runtime/README.md` (the API shapes).
- Tests: new `tests/Karu.Runtime.Tests/RecordKeyPlatformApiTests.cs` (extend the group 14 fixture with an approval on
  `Territory`, a notification rule and an idempotent command). New `tests/shared/RecordKeyPlatformScenarios.cs` and
  provider tests for the engine side. The pending-approval and notification test cases that pin key sets are changed
  only to accept the added `recordKey`; list them in the report.

- [x] 15.1 Approvals on a string-keyed territory on both providers: start, pending list (`recordId` and `recordKey`),
      decide, cancel on state exit, escalation, record approvals. Integer items have `recordId` 7 (number) and
      `recordKey` "7". Verifies "Record keys in My pending approvals" (both scenarios), "Record with a string key" and
      "String record key" (platform-records).
- [x] 15.2 Audit, notifications and idempotent commands on a string-keyed record. The audit entry holds the key. The
      notification inbox `record.id` is a string. A notification whose entity is removed from the model shows the key
      text with `detailPage: null`. Idempotent replay works. Verifies "Audit of a string-keyed record", "Link to a
      string-keyed record", "Entity removed from the model" and "Idempotent command on a string-keyed record".

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Approval|FullyQualifiedName~Audit|FullyQualifiedName~Notification|FullyQualifiedName~Idempotent|FullyQualifiedName~RecordKey" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Approval|FullyQualifiedName~Audit|FullyQualifiedName~Notification|FullyQualifiedName~Idempotent|FullyQualifiedName~RecordKey" && dotnet test tests/Karu.Runtime.Tests`,
then the backend gate. The parent runs the frontend gate after wave 5, because the pending approvals JSON changed.

## 16. Fixtures, legacy-orders sample, brownfield e2e and docs

Dependencies: after groups 3, 11 and 15.

Files:
- `samples/legacy-orders/fixtures/sqlite.sql` and `fixtures/postgresql.sql` (`shippers`, `territories`, design D15),
  `samples/legacy-orders/features/sales/sales.app.yaml`, `samples/legacy-orders/infra/storage/sales.yaml`,
  `samples/legacy-orders/README.md`.
- Tests that pin the fixture's tables or the sample's entities:
  - `tests/Karu.Data.Sqlite.Tests/SchemaIntrospectorTests.cs` and `tests/Karu.Data.PostgreSql.Tests/SchemaIntrospectorTests.cs`
    (table lists);
  - `tests/Karu.Cli.Tests/DbImportFixtureTests.cs` and `tests/Karu.Cli.Tests/golden/db-import/**` (entity list, expected
    differences, goldens);
  - `tests/shared/MappedBehaviourScenarios.cs`, with new methods for `Shipper`/`Territory` and one `[Fact]`/
    `[PostgresFact]` each in both `MappedBehaviourTests.cs`;
  - `tests/Karu.Runtime.Tests/LegacyOrdersApiTests.cs` and `tests/Karu.Model.Tests/LegacyOrdersSampleTests.cs`.

  Start from `grep -rln "product_sales\|ProductSales\|order_items" tests web/e2e` and list every file changed in the
  report.
- `web/e2e/brownfield.spec.ts` (the only browser group of wave 6).
- Docs: `docs/guide/build/existing-databases.md`:
  - remove "Text, uuid and composite keys are not supported yet" (keep composite as later);
  - rewrite "Keys" (int, uuid, string, `generate` pairing, assigned keys, the SQLite lowercase uuid rule, `char(n)`
    keys);
  - update "Read the warnings" and "What later changes add" for the new import behaviour.

- [x] 16.1 Fixtures and sample on both dialects.
      - `karu db verify samples/legacy-orders` on a database built from each fixture reports no error.
      - The shared mapped behaviour tests cover list (byte order), get, create, update and delete of `Territory`
        (`EU/WEST,2`, `A+B %`) and `Shipper` (generated uuid), and a territory referencing a shipper.
      Verifies the mapped-schema-check "Fixture with uuid and string keys" and the storage-mapping "Uuid key with a
      database default" and "String key with a slash and a comma" on the sample.
- [x] 16.2 Import of the fixtures. `DbImportFixtureTests` imports `shippers` and `territories` on both dialects, and the
      goldens and the expected differences against the sample are updated once from reviewed output. Verifies the
      model-import "Territory references a shipper" on the real fixtures.
- [x] 16.3 Brownfield e2e on the real runtime (port 5182):
      - open territory `EU/WEST,2` from the list and see it and its shipper;
      - create a territory with code `N/1,X` and open it;
      - edit a shipper.
      Verifies "Territory with a slash and a comma". Then run the frontend gate on the full suite.
- [x] 16.4 Docs. Run every command and YAML example of the changed sections on a scratch copy, and paste real output.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~MappedBehaviour|FullyQualifiedName~SchemaIntrospector|FullyQualifiedName~MappedSchemaCheck" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~MappedBehaviour|FullyQualifiedName~SchemaIntrospector|FullyQualifiedName~MappedSchemaCheck" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~DbImport|FullyQualifiedName~DbVerify|FullyQualifiedName~LegacyOrders" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~LegacyOrders|FullyQualifiedName~Mapped" && dotnet test tests/Karu.Model.Tests --filter "FullyQualifiedName~LegacyOrders" && (cd web && npm ci && npm run build && npx playwright test)`,
then the backend gate.

## 17. Integration only

Dependencies: after groups 10, 12 and 16.

- [x] 17.1 Run the full gate with `KARU_TEST_POSTGRES` set, and confirm from the test logs that no PostgreSQL test was
      skipped:
      `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && openspec validate add-record-keys && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders && (cd web && npm ci && npm run build && npx playwright test)`.
- [x] 17.2 Greenfield byte-identity. `git diff --stat origin/main -- samples/backoffice tests/*/golden src/Karu.Data.*/migrations`
      shows only the files design D16 names, plus the new `0007` scripts and new golden files.
- [x] 17.3 Remaining `long` ids. Grep `src/` for `long id`, `long? id`, `long recordId`, `RecordId`, `Convert.ToInt64`,
      `GetInt64` and `is long`. Report each hit that remains, with why it is not a record key (platform ids, audit entry
      ids, assignment ids, counts).
- [x] 17.4 By hand:
      - upgrade a copy of a `samples/backoffice` SQLite database that has approvals, audit entries and notifications, and
        check the rows and the My approvals page;
      - on PostgreSQL, upgrade a database with `platformSchema`;
      - start the legacy-orders runtime and open territory `EU/WEST,2` in a browser.

## Workflow follow-up

- After apply and review, archive with `/openspec-archive-change add-record-keys` and tick C4 in `docs/karu-brownfield.md`
  (also tick C3, which is archived but still unticked there).
