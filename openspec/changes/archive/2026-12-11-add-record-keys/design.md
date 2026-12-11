# Design: add-record-keys

## Context

See proposal.md for the why. The brownfield plan ([docs/design/karu-brownfield-plan.md](../../../docs/design/karu-brownfield-plan.md),
decisions B4, B5, B6, B12, Design section 2, change C4) and D28 in
[docs/design/karu-design-plan.md](../../../docs/design/karu-design-plan.md) settle the target. This design confirms them
and decides how they land in the code.

What the code does today:

- **Metamodel.** `FieldType` (`src/Karu.Metamodel/FieldType.cs`) has `Id` and `Ref` but no uuid type.
  - `EntityDef.Id` is `Fields[0]`: either `FieldDef.PlatformId` (managed) or `FieldDef.ForMappedId(column, physicalType)`
    (mapped, `MetamodelBuilder.cs:377-379`).
  - `EntityStorage.KeyGeneration` (`Identity, Default, None, Sequence`) comes from the storage file's `id.generate`
    (`MetamodelBuilder.Storage.cs:59-103`). `none` on a writable entity is KARU721.
  - `ReferenceTarget(QualifiedName, Table, Schema, KeyColumn, Mapped)` describes a reference target.
  - The metamodel is serialized to JSON. `[JsonIgnore]` keeps storage-only members out, so new members must be ignored
    or omitted when they have their default value.
  - The UI (`EffectiveUi`) hides every platform field, `id` included (`f.IsPlatform`).
- **Engine.** Ids are `long` on every path:
  - Records: about 104 lines in `src/Karu.Data/Records`. `SavePipeline.RefId` and `value is long refId` are the choke
    points, `WriteOutcome.Id` is `long?`, `RefValue(long Id, string Display)`, and `RecordJson` writes `FieldType.Id`
    with `Convert.ToInt64`.
  - Query: `QueryResolver.ById/Exists/Matching/Snapshots/ReferencedBy`, `ChildQueries`, the `QueryParams` and
    `UserFilters` reference parsing (`IdPattern` and `long.TryParse`), and lookup `q` matching the id.
  - Writes: `IWriteBuilder.Update/SoftDelete/HardDelete(entity, long id, ...)` (`src/Karu.Data/Dialect/Contracts.cs:60-85`).
    The insert reads the key with `Convert.ToInt64(ExecuteScalar)` (`SavePipeline.cs:147`).
  - Converters: `Id or Ref => stored is long` in both `*ValueConverter.cs`, with `DbType.Int64`.
  - Commands, events, jobs and scenarios also use `long`: `CommandService.Run`, `EventDispatcher.Fire`,
    `EventPayload.Record`, `PlatformJobContext`, `ScenarioRecordResolver`, `ScenarioSeeder` and `ScenarioExpectations`.
- **API.**
  - `ApiEndpoints.ParseId` (`src/Karu.Runtime/ApiEndpoints.cs:410-412`, `long.TryParse(NumberStyles.None)` and `> 0`)
    serves `GET/PUT/DELETE /api/data/{feature}/{entity}/{id}`, `POST /api/command/{feature}/{command}/{id}` and
    `GET /api/approvals/record/{feature}/{entity}/{id}`.
  - The assignment and notification ids (`ApprovalEndpoints.cs:17`, `NotificationEndpoints.cs:55`) are platform ids
    and stay `long`.
  - Nothing reads `RawTarget` yet.
- **Platform.**
  - `record_id`/`target_record_id` are `BIGINT` (`INTEGER` on SQLite) in five tables: migrations `0001` (approval
    request and audit), `0002` (audit entry), `0003` (notification) and `0006` (command request, the only `CHECK
    (record_id > 0)`).
  - `0004` rebuilt `karu_approval_audit` on SQLite. That worked because nothing references that table.
  - `PlatformMigrationRunner` (`src/Karu.Data/Platform/PlatformContracts.cs:27-77`) runs every pending script in one
    transaction from `IPlatformMigrationProvider.BeginInitialization`, with no foreign-key handling.
  - `IMigrationSessionSql` (`Contracts.cs:117-129`; SQLite `PRAGMA foreign_keys = OFF/ON`, `PRAGMA
    foreign_key_check`) is used only by the application `MigrationRunner.cs:68-99`.
  - The pending-approval `EXISTS` (`PlatformQueryCompiler.cs:87-100`) compares `b.<id column> = r.record_id`.
- **SDK.**
  - `EntityRecord.Id` is `long?`; `IHandlerData` has `long Create(...)` and `Run(string, long, ...)`.
  - `EventRecord.SourceId`, `RecordRef(long Id, string Display)`, `WireFormat` (`FieldKind.Id` → `long`) and
    `Invocation.WriteRequest.Run(long)` are `long`, and so are `JobRow.Id`, `JobContext.Run(string, long)`,
    `FakeHandlerData`, `FakeJobContext` and `ExtensionTestHost.Event(long)`.
  - The generator emits `public global::System.Int64? Id => Record.Id;` per entity view (`Emission.cs:54`). Typed
    writes use `Int64` for references, typed `Run`/`Create` use `Int64` (`DataEmission.cs:144,155`), and event views
    emit `SourceId`. `tests/Karu.Extensions.Generator.Tests/golden/sample-generated-sha256.json` pins the hash of every
    generated sample file.
- **Web.** Most of the renderer is already string-safe: route params are strings, and most URLs already use
  `encodeURIComponent(String(id))`. What is left:
  - number types: `core/metadata.ts:92`, `core/approvals.ts:18` (`recordId`), `core/notifications.ts:24`,
    `templates/lookup.ts:9`, `templates/list-template.ts:12`;
  - one `===` comparison (`templates/lookup.ts:50`);
  - the id coercion in `core/conditions.ts:117-119`.
- **Import.** `ModelImporter.cs:132-148` leaves out uuid and string keys and makes assigned integer keys read-only. The
  `keys-postgresql` and `keys-sqlite` goldens pin those warnings.

## Goals / Non-Goals

**Goals:**
- One key value on every path, with one canonical text and one JSON rule. No `long` remains on a path that a
  non-integer key can reach.
- Greenfield output stays byte-identical:
  - `samples/backoffice` (model, snapshot, scripts, UI metadata, API JSON);
  - integer-keyed wire messages;
  - every golden except the ones D16 names.
- Existing extensions compile unchanged.
- Uuid and string keys work the same on SQLite and PostgreSQL.

**Non-Goals:**
- Using the composite key form anywhere except tests (add-composite-keys).
- uuid as the default id, UUIDv7 or any Karu-side uuid generation, int64 ids as JSON strings, unsigned, 128-bit or
  arbitrary-size ids, custom key domains, the rest of the D28 type catalogue (B12, ADR-0045).
- Zero or negative integer keys (D3), assigned keys on child entities (D6), and non-canonical stored uuids on SQLite
  (Risks).
- Changing an existing entity's id type in place (D5).

## Decisions

### D1. Settled decisions, confirmed

The prompt's points (1) to (8), and B4, B5, B6 and B12, are applied as written. Where the literal text needs a
decision, it is recorded here and listed in the proposal:

- D3: strict parsing makes `/Product/007` a 404.
- D5: managed entities may declare `id:`, which needs DDL and snapshot support.
- D6: no assigned ids on child entities.
- D11: pending approvals keep `recordId` and add `recordKey`.
- D13: `Key` on every typed view regenerates the generator hash golden.
- D16: the goldens that change on purpose.
- D18: the docs are spread over the groups that build each subject, not collected in the import group.

### D2. `RecordKey` (SDK)

`src/Karu.Extensions.Sdk/RecordKey.cs`, namespace `Karu.Extensions.Sdk`, BCL only (the SDK boundary test already
forbids package references). The contract that all groups build on:

```csharp
public enum RecordKeyPartType { Integer, Uuid, String }

public sealed class RecordKey : IEquatable<RecordKey>
{
    public static RecordKey Of(long value);            // value >= 1, else ArgumentOutOfRangeException
    public static RecordKey Of(Guid value);            // Guid.Empty allowed; text is ToString("D") (lowercase)
    public static RecordKey Of(string value);          // not null, not empty
    public static RecordKey Of(params object[] parts); // long, int, Guid, string or single-part RecordKey; 1 part = single
    public static bool TryParse(string? text, RecordKeyPartType type, [NotNullWhen(true)] out RecordKey? key);
    public static bool TryParse(string? text, IReadOnlyList<RecordKeyPartType> types, [NotNullWhen(true)] out RecordKey? key);
    public static RecordKey Parse(string text, RecordKeyPartType type);   // FormatException
    public IReadOnlyList<RecordKeyPartType> Types { get; }
    public IReadOnlyList<object> Parts { get; }        // long, Guid or string
    public bool IsComposite { get; }
    public string Text { get; }                        // canonical; ToString() returns it
    public long AsInt64();                             // InvalidCastException naming the part type otherwise
    public Guid AsGuid();
    public string AsString();
    public static implicit operator RecordKey(long value);
    public static implicit operator long(RecordKey key);   // AsInt64()
    // Equals/GetHashCode/==/!= on (Types, Text), ordinal
}
```

- **Integer text.** `^[1-9][0-9]{0,18}$` and at most `long.MaxValue`.
- **Uuid text.** `^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$`.
- **String text.** Any non-empty string, taken as is: no trimming and no normalization.
- **Composite text.** The part texts joined with `,`, where each part escapes `%` → `%25` and then `,` → `%2C`.
  Parsing splits on `,`, unescapes `%25` and `%2C` (case-sensitive hex as written; any other `%` sequence is refused),
  and checks each part against its type.
- **Why a class.** A sealed class rather than a struct, so `default` can never be an invalid key and `RecordKey?` reads
  naturally in the SDK.
- **Why implicit conversions both ways.** `long id = data.Create(...)`, `data.Run(cmd, 7L)` and `RecordRef.Id` keep
  compiling. The conversion to `long` throws for a non-integer key, so a mistake is loud rather than silent.
- **Rejected alternatives.** A `readonly struct`, because its `default` is an invalid key. `string` everywhere, because
  it loses the part types that parsing and SQL binding need. An explicit-only conversion to `long`, because it breaks
  existing `long id = data.Create(...)` code.

### D3. Strict canonical parsing

- **Integers.** One key has exactly one accepted text (review focus: "RecordKey parsing that accepts two forms for one
  key"). `ParseId` accepted `007` and `0`-padded forms through `long.TryParse`; route parsing now uses
  `RecordKey.TryParse`, so `/api/data/catalogue/Product/007` is 404. That is a small greenfield behaviour change
  (**please review**). Integer keys stay positive (≥ 1), as `ParseId`, JSON reference parsing and `record_id > 0` require
  today. D28 calls positivity a domain rule; zero or negative legacy keys are deferred.
- **Uuids.** Lowercase only, in URLs and JSON alike. An uppercase uuid in a body is 422 `type`, in a URL 404.
- **Rejected alternative.** Accepting any `Guid.TryParse` form and canonicalizing it. That gives one key several URLs
  and makes the client's cache keys and equality ambiguous.

### D4. The key in the metamodel

New `src/Karu.Metamodel/KeyDef.cs`:

```csharp
public enum KeyType { Int, Uuid, String }
public enum KeySource { Surrogate, Declared }     // Surrogate = no id: in the model (today's id)
public sealed record KeyDef(IReadOnlyList<FieldDef> Parts, KeySource Source, KeyType Type, bool Assigned,
    KeyGeneration Generation, int? MaxLength)
{
    public static KeyDef Surrogate(FieldDef id);  // Int, not assigned, Identity
    public FieldDef Single => Parts.Count == 1 ? Parts[0] : throw ...;
}
```

`Karu.Metamodel` has no project references and keeps none: the mapping from `KeyType` to the SDK's
`RecordKeyPartType` lives in `Karu.Data` (`KeyValues`, D8), which already reaches the SDK through `Karu.Extensions`.

- **On the entity.** `EntityDef.Key` (`[JsonIgnore]`) is built from an optional constructor argument `key`. `EntityDef.Id`
  stays and equals `Key.Single`.
- **On the id field.** `FieldDef` gains an optional `keyType` (default `Int`, `[JsonIgnore]`). `ForMappedId` and a new
  `FieldDef.ForDeclaredId(KeyType, bool assigned, int? max, string column = "id", string? physicalType = null)` set it.
  `Max` holds a string id's `max`. An assigned id is `ReadOnly = false`, and the write path enforces read-only after
  create (D6).
- **On references.** `ReferenceTarget` gains `KeyType KeyType = KeyType.Int`. The serializer omits a default-valued
  target `KeyType`, or ignores it altogether: group 1 checks with the sample metamodel JSON test that the output is
  byte-identical.
- **Generation.** `KeyGeneration` keeps its storage meaning. For a managed entity with a declared id, `Generation` is
  `Identity` (int), `Default` (uuid) or `None` (assigned).
- **Every use of the id moves to `entity.Key`.** In this change the key always has one part, so code takes `Key.Single`
  for the column. Code must not assume `"id"` or `long`.
- **Rejected alternative.** New `FieldType.Uuid` and `FieldType.StringId` members. They would add arms to every
  exhaustive switch, change the snapshot `fieldType` and the UI metadata `type` of greenfield entities, and say nothing
  about assignment.

### D5. Managed entities with `id:` (**please review**)

The settled text says "an entity may declare `id:`", and D28 wants greenfield ids to be user-definable, so managed
entities get it too. The literal alternative was to refuse `id:` on managed entities with a KARU code until a later
change. It was rejected because `id: uuid` would then be a brownfield-only feature and a later change would have to
reopen this one's snapshot work.

- **DDL** (`*TypeMapper.cs`, `*DdlGenerator.cs`):

  | Key | PostgreSQL | SQLite |
  | --- | --- | --- |
  | int (default) | `bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY` (unchanged) | unchanged |
  | int, assigned | `bigint PRIMARY KEY CHECK ("id" > 0)` | `INTEGER PRIMARY KEY CHECK ("id" > 0)` |
  | uuid | `uuid PRIMARY KEY DEFAULT gen_random_uuid()` | `TEXT NOT NULL PRIMARY KEY DEFAULT (<uuid v4 expr>)` |
  | uuid, assigned | `uuid PRIMARY KEY` | `TEXT NOT NULL PRIMARY KEY` |
  | string (assigned) | `text COLLATE "C" PRIMARY KEY CHECK (length("id") BETWEEN 1 AND <max>)` | `TEXT NOT NULL PRIMARY KEY CHECK (length("id") BETWEEN 1 AND <max>)` |

  The SQLite uuid default writes a random version-4 uuid in lowercase:

  ```sql
  (lower(hex(randomblob(4))) || '-' || lower(hex(randomblob(2))) || '-4' || substr(lower(hex(randomblob(2))), 2) || '-'
   || substr('89ab', 1 + (abs(random()) % 4), 1) || substr(lower(hex(randomblob(2))), 2) || '-' || lower(hex(randomblob(6))))
  ```

  `gen_random_uuid()` is built into PostgreSQL 13 and later; the dev container is 17. Karu itself never makes a uuid,
  so this stays within "no uuid generation in Karu". Reference columns use the target's key type, `uuid`/`TEXT` or
  `text COLLATE "C"`/`TEXT`. Insert reads the key back with `RETURNING` on both dialects, as today.
- **Snapshot (format 2, unchanged number).**
  - An `id` column gains `"key": "uuid"|"string"|"int"`, `"assigned": true` and `"max": n`. They are written only when
    the entity declares something other than the default; `id: int` writes nothing.
  - A reference column gains `"key"` only when the target key is not int.
  - Property order: `references`, `key`, `assigned`, `max`, `owner`.
  - `Parse` treats the new properties as optional, so every existing snapshot reads and writes byte-identical.
- **Alter.** `AlterDiff` compares the new properties. A change to an existing entity's key (type, assignment, max), or
  to a reference column's target key type, is refused with `Changing the id of <Entity> (<old> to <new>) needs a
  reviewed data migration; Karu does not generate it.` A new entity or a new reference is created normally.

### D6. Assigned ids on create and update

- **Create.** `FieldRules` validates a create body's `id` for an assigned key:
  - required;
  - an int must be a JSON integer within `IntegerWidth` and ≥ 1;
  - a uuid must be a canonical JSON string;
  - a string must be a non-empty JSON string, `maxLength` against `max`;
  - wrong JSON kind is `type`.
- **Existing key.** Before the insert, `SavePipeline` runs `SELECT 1 FROM <table> WHERE <key> = @key`, without the live
  condition, and reports `unique` with `"<Label> <key> already exists."`. The database primary key backs this up: a
  concurrent insert of the same key fails on the primary key, and group 9 maps that violation to the same 422 `unique`
  on both dialects, with a test.
- **Update.** An `id` equal to the stored key is accepted and dropped. A different one is 422 `readOnly` ("Id cannot
  be changed."), as `FieldRules` does for other read-only fields.
- **Generated keys.** Unchanged: an `id` in the body is 422 `readOnly` ("Id is generated and cannot be set.").
- **Child entities (**please review**).** Child entities may declare `int` or `uuid` generated ids, not assigned ones
  (KARU341). `AggregateWriter` treats an item with `id` as an existing child and one without as new. An assigned key
  breaks that rule, and replacing it ("create when unknown") changes aggregate semantics, so it waits for
  add-composite-keys, which reworks child identity anyway.

### D7. `id:` syntax and rules

- **Schema.** `schemas/app.schema.json`, entity property `id`, typed `["string", "object"]` (as navigation
  items are, no `oneOf`). A string must match `"pattern": "^(int|uuid|string)$"`; the object form allows `type` (enum `int`, `uuid`, `string`, required), `assigned` (boolean) and `max` (integer ≥ 1),
  with `additionalProperties: false`.
  - `id: long` fails the pattern. Group 4 makes `SchemaCheck` report it as "must be one of int, uuid, string", the way
    enum errors read today, and tests the message.
  - `SchemaKeywordTests` pins the schema file set, not the keywords, so it is unaffected.
- **KARU341** (`Codes.IdDeclaration`, the next free 3xx number after 340). Messages:
  - `A string id needs max, for example id: { type: string, assigned: true, max: 20 }.` (at `id`)
  - `A string id must be assigned: add assigned: true.` (at `id`, or at `assigned: false`)
  - `max applies only to a string id.` (at `max`)
  - `Child entities cannot have assigned ids yet.` (at `assigned`)
- **KARU721** (existing code, reworded and extended). `generate` absent means `identity` for an int id, `default` for a
  generated uuid id and `none` for an assigned id. An explicit value that does not fit is KARU721 at the value:
  - `none` with a generated id: `generate: none means the application assigns the key; declare id: { type: <t>,
    assigned: true } on <Entity>.`
  - `identity`, `default` or `sequence` with an assigned id: `<Entity>'s id is assigned in the application model; use
    generate: none or leave generate out.`
  - `identity` or `sequence` with a uuid id: `A uuid key is generated by a database default; use generate: default.`

  A read-only entity's `generate` is still not checked.
- **Conditions.** `QueryRules` allows uuid and string literals where an id or reference value of such a target appears,
  checked with `RecordKey.TryParse`, still under KARU322.
- **Rule files.** New `src/Karu.Model/Rules/KeyRules.cs`, registered in `ModelRules.cs`. The builder part goes in a new
  partial `MetamodelBuilder.Keys.cs`, with one call site in `MetamodelBuilder.cs`.

### D8. Key values in the engine

- **Raw values.** In row dictionaries and the internal write values, a key or reference is a `long` for an int key (as
  today, so greenfield code paths keep their values) and the canonical `string` for uuid and string keys. Helpers live
  in new `src/Karu.Data/Records/KeyValues.cs`:
  - `RecordKey KeyOf(KeyDef, object raw)`;
  - `object Raw(KeyDef, RecordKey)`;
  - `bool TryRead(JsonElement, KeyDef, out RecordKey)`, which applies the JSON rule.
- **Converters.**
  - PostgreSQL: `FromDb` reads `Guid` → lowercase string and `string` (char(n) trimmed per B13) for keys and refs. Ints
    widen as today.
  - PostgreSQL `ToDb`: a uuid key binds as `Guid` (the column is `uuid`) and a string key as text.
  - SQLite: uuid and string keys are `TEXT` both ways.
  - The Dapper `Guid` handler registered for SQLite binds text. PostgreSQL binds `Guid` natively. Group 6 adds a test
    that runs both providers in one process (the hazard noted for `DateTime`).
- **`RefValue`.** Becomes `RefValue(RecordKey Id, string Display)`. The property keeps its name, so `new RecordRef(r.Id,
  ...)` compiles throughout the transition.
- **`RecordJson`.** Writes an id or reference id as a number for an int key and a string otherwise.
- **Display text.** The fallback "the id as text" is the key's canonical text.

### D9. Reads and queries

- **Get, exists and the rest.** Get-by-key, exists, matching, snapshots, referenced-by, the child queries and the live
  checks bind the raw key value (D8).
- **Sort tie-break.** It is the key column. On PostgreSQL a string key sorts with `COLLATE "C"`
  (`ORDER BY "TerritoryCode" COLLATE "C"`), because a mapped `varchar` column may have another collation. Int and uuid
  keys sort natively; `uuid` order equals the byte order of the lowercase text, which is SQLite's order. Greenfield SQL
  is unchanged.
- **Lookup `q`.** It also matches a record whose key text equals `q` exactly:
  - int: `long` parse, as today;
  - uuid: canonical parse;
  - string: exact equality.
- **Reference parameters.** `QueryParams` and `UserFilters` parse a reference value per its target's key type: int as
  today; uuid and string with `RecordKey.TryParse`, giving 400 with the existing parameter error message for a value
  that does not parse.
- **Conditions.** `ConditionJson` accepts a string value for an id or reference of a uuid or string key.

### D10. URLs: `RecordKeyRoute`

New `src/Karu.Runtime/RecordKeyRoute.cs`: `static bool TryRead(HttpContext ctx, int segmentFromEnd, EntityDef entity,
out RecordKey key)`.

- **Reading.** It reads `ctx.Features.Get<IHttpRequestFeature>()!.RawTarget`, cuts the query string, splits on `/`,
  takes the segment, unescapes it once with a strict UTF-8 percent-decoder, and parses it with the entity's part type.
  (Decided during apply: `Uri.UnescapeDataString` leaves a malformed escape such as `%zz` or an invalid UTF-8 sequence such
  as `%FF` as literal text, while the spec makes a malformed escape an unknown record, 404.)
- **Escapes.** A segment holding a `%` that is not followed by two hex digits does not parse. `+` stays a literal plus,
  because paths never decode `+`.
- **Routes.** The record routes (`/api/data/.../{id}` GET, PUT and DELETE, `/api/command/.../{id}`,
  `/api/approvals/record/.../{id}`) use it. ASP.NET still matches the route on `{id}`; only the value comes from
  `RawTarget`.
- **Why not the route value.** Kestrel decodes everything except `%2F`, so the route value for `A%2FB` and for
  `A%252FB` would both be `A%2FB`. `ApiEndpoints.ParseId` is removed.
- **Tests.** In process, through `TestServer`/`WebApplicationFactory` with the real path: `/`, `%`, `,`, space, `+`,
  `é`/`Zürich`, a trailing slash, and an empty segment.

### D11. Platform API shapes (**please review**)

- **My pending approvals.** Items gain `recordKey` (the canonical text, a JSON string) right after `recordId`.
  `recordId` becomes the key in the entity's JSON form: a number for int keys, so greenfield items only gain a property.
  - When the entity is gone from the model, `recordId` is the key text.
  - The web uses `recordKey ?? String(recordId)`.
- **Notifications.** `record.id` follows the same rule. The text is used when the entity is gone (spec scenario).
- **Assignment and notification ids** in URLs stay `long`; they are platform ids.
- **Rejected alternative.** Renaming `recordId` to `recordKey`, which breaks every API client for no gain on integer
  keys.

### D12. Platform migration 7 and the session hook

- **Hook.** `IPlatformMigrationProvider` gains `IMigrationSessionSql? Session => null;` as a default interface member, so
  the eight test doubles compile unchanged. The SQLite provider returns `SqlitePlatformSessionSql` (amended during apply:
  it is `SqliteMigrationSessionSql` plus `PRAGMA legacy_alter_table = ON` before and `OFF` after, so a rebuild's
  `RENAME` does not re-parse business views, which SQLite refused for the view of samples/legacy-orders); PostgreSQL keeps
  `null`.
- **Runner** (`PlatformMigrationRunner.Initialize`):
  1. Open the connection.
  2. Run `Session?.BeforeScript` on the connection before `BeginInitialization`.
  3. Run the scripts as today.
  4. After the last script and registry sync, run `Session?.ForeignKeyCheck` and fail on any row of a platform table
     (`PlatformNames.All`; rows of business or legacy tables in the same database are ignored, decided during apply so
     that a brownfield database with dangling references still starts): roll back and throw
     `Platform migration <name> left broken references in <table>`, which exits 3 as other platform migration failures
     do.
  5. Commit.
  6. In `finally`, run `Session?.AfterScript` on the connection.

  This happens on every startup. It is cheap, and it means a later rebuild needs no new mechanism.
- **`0007_record_keys.sql`, PostgreSQL.** Runs under `SET LOCAL search_path` (ADR-0043), so it uses unqualified names
  like `0001`–`0006`:

  ```sql
  ALTER TABLE karu_approval_request RENAME COLUMN record_id TO record_key;
  ALTER TABLE karu_approval_request ALTER COLUMN record_key TYPE text COLLATE "C" USING CAST(record_key AS text);
  ALTER TABLE karu_approval_audit RENAME COLUMN target_record_id TO target_record_key;
  ALTER TABLE karu_approval_audit ALTER COLUMN target_record_key TYPE text COLLATE "C" USING CAST(target_record_key AS text);
  ALTER TABLE karu_audit_entry RENAME COLUMN record_id TO record_key;
  ALTER TABLE karu_audit_entry ALTER COLUMN record_key TYPE text COLLATE "C" USING CAST(record_key AS text);
  ALTER TABLE karu_notification RENAME COLUMN record_id TO record_key;
  ALTER TABLE karu_notification ALTER COLUMN record_key TYPE text COLLATE "C" USING CAST(record_key AS text);
  ALTER TABLE karu_command_request DROP CONSTRAINT karu_command_request_record_id_check;
  ALTER TABLE karu_command_request RENAME COLUMN record_id TO record_key;
  ALTER TABLE karu_command_request ALTER COLUMN record_key TYPE text COLLATE "C" USING CAST(record_key AS text);
  ALTER TABLE karu_command_request ADD CONSTRAINT karu_command_request_record_key_check CHECK (record_key <> '');
  ```

  - Indexes, the partial pending index and the unique constraint are rebuilt by `ALTER ... TYPE`. Their names stay,
    except the auto-named unique constraint `karu_command_request_entity_type_id_record_id_command_name__key`, which
    contains `record_id` and is renamed to `karu_command_request_entity_type_id_record_key_command_name_key` (amended
    during apply).
  - The both-or-neither checks follow the rename.
  - Group 8 confirms the auto-generated constraint name `karu_command_request_record_id_check` on the container before
    relying on it, and the upgrade test asserts that no check mentions `record_id`.
- **`0007_record_keys.sql`, SQLite.** Rebuilds the five tables in dependency-safe order with the 0004 pattern:
  1. `CREATE TABLE <t>_new` with the same columns, except `record_key TEXT` / `target_record_key TEXT`, and every
     `CHECK`, `REFERENCES` and `AUTOINCREMENT` as the current definition (0001/0002/0003/0006, and 0004 for the
     approval audit).
  2. `INSERT ... SELECT ..., CAST(record_id AS TEXT), ...`
  3. Copy `sqlite_sequence` where the table uses `AUTOINCREMENT`.
  4. `DROP TABLE <t>`, then `ALTER TABLE <t>_new RENAME TO <t>`.
  5. Re-create every index of the table, with the same names.

  `karu_command_request` gets `CHECK (record_key <> '')` instead of `CHECK (record_id > 0)`. Child tables
  (`karu_approval_step`, `karu_approval_audit.request_id`, `karu_audit_change`, `karu_notification_delivery`, the
  `karu_audit_entry.cause_entry_id` self-reference) keep pointing at the table by name, which is why foreign keys must
  be off (`PRAGMA foreign_keys` is a no-op inside a transaction).
- **Platform names.** The scripts use unqualified names. C# uses `PlatformNames` only, so the source check in
  `PlatformNameSourceTests` stays green. The hook SQL contains no table names.
- **Pending-approval `EXISTS`.**
  - PostgreSQL: `CAST(b.<key> AS text) COLLATE "C" = r.record_key`. The cast gives the canonical text for bigint, uuid,
    text and `char(n)` (`bpchar` to text drops the padding, matching B13). The explicit collation avoids PostgreSQL's
    "could not determine which collation" error against a mapped column of another collation.
  - SQLite: `CAST(b.<key> AS TEXT) = r.record_key`.
  - The three goldens change (D16).
- **Store SQL.** Groups 8 and 15 split it:
  - Group 8 renames the columns in `PlatformQueries`/`PlatformContracts`. The stores bind the record key as text and
    parse it back with `long.Parse` while their C# types are still `long`.
  - Group 15 turns those types into `RecordKey` end to end.

### D13. SDK, wire format and generator

- **SDK members.**
  - `EntityRecord.Key` (`RecordKey?`). `EntityRecord.Id` stays `long?` and throws `InvalidOperationException` ("The key
    of <Entity> is <type>, not an integer; use Key.") for a non-integer key.
  - `RecordRef(RecordKey Key, string Display)`, keeping a `long Id` property.
  - `EventRecord.SourceKey`, keeping `SourceId`.
  - `JobRow.Key`, keeping `Id`, and `JobContext.Run(string, RecordKey, ...)`, keeping the `long` overload.
  - `IHandlerData`: `RecordKey Create(...)` (was `long`; `long id = data.Create(...)` still compiles via D2) and
    `void Run(string, RecordKey, ...)`. `Run(string, long, ...)` becomes a default interface member that forwards.
  - `WriteRequest` and `SubscriberResult.RunWrite` carry a `RecordKey`.
- **Wire.**
  - Ids follow the JSON rule (number for int, string otherwise), so integer messages are byte-identical.
  - The schema sent to extensions marks a non-int key with `"key": "uuid"|"string"` on the id field and on references.
    The property is omitted for int, so integer schema bytes are unchanged too.
- **Testing helpers.** `FakeHandlerData`, `FakeJobContext` and `ExtensionTestHost` accept and record `RecordKey`.
  Their recorded calls keep a `long Id` member next to `Key`, so `samples/backoffice/extensions/*Tests` compile
  unchanged; group 7 picks the exact shape under that constraint.
- **Generator (**please review**).**
  - Every entity view emits `public global::Karu.Extensions.Sdk.RecordKey? Key => Record.Key;`. It is skipped, with no
    diagnostic, when a field's property is already named `Key`, so existing models never gain a collision.
  - Views of int-keyed entities keep `Id`; views of uuid- and string-keyed entities have no `Id`.
  - Event views emit `SourceKey` with the same collision rule.
  - Typed `Run`/`Create` and reference write types use `RecordKey` for non-int targets and `Int64` otherwise.
  - Query parameters of type `ref` follow the target.
  - The projection reads `id:` exactly as the builder does, covered by a parity test.
  - Because `Key` is new on every view, every generated sample file's hash changes, and group 10 regenerates
    `sample-generated-sha256.json`.
  - The alternative was to emit `Key` only for entities that declare `id:`. That keeps the hash file, but contradicts
    the settled "typed records expose Key".

### D14. Web

- **Group 3 owns the contract types:**
  - `RecordBase.id: number | string`, `RefValue.id: number | string`, `Row.id: number | string`;
  - pending item `recordId: number | string; recordKey?: string`;
  - notification `record.id: number | string`;
  - `UiField.key?: boolean`.
- **URLs and equality.** Every record URL and API path uses `encodeURIComponent(String(id))`, and lookup selection
  compares `String(a) === String(b)`.
- **Conditions.** `core/conditions.ts` stops coercing ids to `BigInt`: an id or reference value compares as its string
  form.
- **Forms.** A form field with `key: true` is an input in create mode and read-only in edit mode.
- **Compatibility.** Every change stays compatible with today's backend, which sends no `recordKey` and no `key`, so
  the smoke suite stays green in every wave.
- **Tests.** Mocked e2e tests cover string ids with `/`, `,`, space and `%`. Angular's router writes `,` unescaped in the
  address bar, so tests assert the decoded segment and the API request path, not the address bar text.

### D15. Import, fixtures and sample

- **Import keys.** `ModelImporter` maps:
  - a uuid key with a function default to `id: uuid` and storage `generate: default`;
  - a uuid key without a default to `id: { type: uuid, assigned: true }`;
  - a string-family key (`text`, `varchar(n)`, `char(n)`, SQLite `TEXT`/`VARCHAR(n)`/`CHAR(n)`) to `id: { type:
    string, assigned: true, max: <length> }`. A key without a length gets `max: 255` and a warning `review max of the
    string key <column>`;
  - an integer key the database does not generate to `id: { type: int, assigned: true }`, which is now writable.

  `ImportEntityEntry` carries the key type, assignment and max, and `ImportYaml` writes `id:` first in the entity,
  before `fields`, in the order the formatter keeps. Other key types (timestamp, decimal, ...) are left out with a
  warning. Foreign keys to uuid- and string-keyed tables become references.
- **Fixtures.** Two new tables in both fixtures:
  - `shippers`: `shipper_id` uuid on PostgreSQL / `TEXT` on SQLite with the D5 default, `company_name` not null,
    `phone`. Three rows with fixed lowercase uuids.
  - `territories`: `"TerritoryCode" varchar(20)` primary key, `description` not null, and `shipper_id` referencing
    `shippers`. Rows `EU/WEST,2`, `NA-EAST` and `A+B %`.
- **Sample.** `samples/legacy-orders` maps them:
  - `Shipper` with `id: uuid`, `generate: default` and `delete: hard`;
  - `Territory` with `id: { type: string, assigned: true, max: 20 }`, `shipper: { ref: Shipper }` and `delete: hard`.

  Earlier tables and their goldens are untouched.

### D16. Goldens and fixtures that change on purpose

- `tests/Karu.Data.PostgreSql.Tests/golden/mapped_approval_pending.postgresql.sql`,
  `tests/Karu.Data.PostgreSql.Tests/golden/approval_pending_platform_schema.postgresql.sql` and
  `tests/Karu.Data.Sqlite.Tests/golden/mapped_approval_pending.sqlite.sql` change because of settled point (5).
- `tests/Karu.Extensions.Generator.Tests/golden/sample-generated-sha256.json` changes because of D13.
- `tests/Karu.Data.Tests/Import/golden/keys-postgresql/*` and `keys-sqlite/*` change with the import keys.
- `tests/Karu.Data.Tests/Import/golden/references/diagnostics.txt` changes by one line (amended during apply): its left-out
  table had a `char(2)` key, which D15 now imports, so the fixture's key became a timestamp to keep the left-out case.
- The legacy-orders fixture import goldens and the introspector table lists change because of the two new tables.
- Tests that pin the platform journal (`[1..6]`, the script-name list, `StartsWith("6:...")`) gain version 7.

Everything else must stay byte-identical. Group 17 checks this with `git diff --stat origin/main` over `samples/backoffice`,
`tests/*/golden` and the migration folders.

### D17. Parity hazards and their tests

- **Sort order.** Strings sort by byte order (`COLLATE "C"` on PostgreSQL), and uuid order matches lowercase text:
  group 6, scenario "Sort by string key", shared behaviour tests.
- **Uuid case.** PostgreSQL returns canonical lowercase. A non-canonical text on SQLite is not reachable by key (Risks):
  group 6 tests that a read returns lowercase on both.
- **`char(n)` keys.** Reads are trimmed (B13), and the `EXISTS` cast also trims: group 8 adds a PostgreSQL golden and an
  approval on a `char(n)`-keyed fixture entity, built in the test.
- **Dapper `Guid` handler.** It binds text on SQLite and must not touch PostgreSQL `uuid` parameters: group 6, one
  process with both providers.
- **Key length.** The unit is characters (`length()` on both, which counts code points). A test with `Zürich` and an
  emoji checks `max`: group 9.

### D18. Docs

Each doc goes to the group that builds its subject (tasks instruction):

- `docs/guide/build/entities-and-fields.md` (a new "Ids" section) and `docs/guide/reference/model-files.md` (`id:` and
  the storage `id.generate` pairing) go to group 4;
- `docs/design/platform-tables.md` is updated with this proposal (the prompt asks for it). Group 8 removes its "until it
  is applied" note once 0007 exists, and fixes anything the implementation changed. `docs/guide/host/upgrading.md`
  (0007 and its lock warning) goes to group 8 as well;
- `src/Karu.Runtime/README.md` (the API shapes) goes to group 15;
- `docs/guide/build/existing-databases.md` goes to group 16.

The prompt grouped all docs under G7. Spreading them keeps every group's docs with its tests.

### D19. ADR-0045

`docs/adr/0045-record-keys-and-typed-single-ids.md`, accepted on 8 December 2026, with a row in `docs/adr/README.md`. Written with this
proposal and accepted by the decision-maker before apply.

## Risks / Trade-offs

- **A missed `long`.** About 60 files change signature, and a `long` left on a key path throws at run time for uuid and
  string keys. Mitigation: the implicit conversion throws loudly; each group tests its paths with a uuid- and a
  string-keyed entity; group 17 greps `src/` for `long id`/`long recordId`/`Convert.ToInt64` on key paths and reports
  every remaining hit with a reason.
- **`0007` locks and rewrites five tables.** On PostgreSQL `ALTER TYPE` rewrites the table under an `ACCESS EXCLUSIVE`
  lock; large `karu_audit_entry` tables take minutes. Mitigation: upgrading.md tells hosts to back up, plan a window and
  estimate from `SELECT count(*) FROM karu_audit_entry`. SQLite copies the tables in one transaction.
- **SQLite foreign keys left off.** Mitigation: the hook restores them in `finally`; a test fails a script mid-way and
  reads `PRAGMA foreign_keys`.
- **Pending-approval `EXISTS` loses the index on the business table.** It compares `CAST(b.key AS text)`. The list scans
  each readable entity once per page of pending items. That is acceptable for approval volumes, and a typed comparison
  per key type is a later optimization.
- **Non-canonical stored uuids on SQLite.** Uppercase text in a mapped SQLite uuid column reads back lowercased, but
  get-by-key compares text exactly, so such rows are listed and not reachable. This is documented in
  existing-databases.md as a legacy-value case (deferred, B12).
- **Strict URLs.** `007` becomes 404. Clients always used canonical ids, so the risk is low; it is listed for review.
- **Binary compatibility.** `IHandlerData.Create` changes its return type, so extensions must be rebuilt against the
  new SDK. They are source compatible. ADR-0045 and the SDK README note it.

## Migration Plan

1. Hosts back up the database. The new runtime applies platform migration 7 at startup. PostgreSQL rewrites five
   tables under lock; SQLite rebuilds them with foreign keys off.
2. Application databases and models without `id:` need nothing: their snapshots and scripts are unchanged.
3. Rollback means restoring the backup: 0007 has no down script, and an older runtime cannot read `record_key`.
4. Extension authors rebuild against the new SDK. Code that reads `Id`/`SourceId` keeps working for integer keys.

## Open Questions

None that change the specs or the groups. The please-review points are D3, D5, D6, D11, D13 and D16.
