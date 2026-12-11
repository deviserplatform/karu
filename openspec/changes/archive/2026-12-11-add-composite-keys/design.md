# Design: add-composite-keys

## Context

See proposal.md for the why. The brownfield plan ([docs/design/karu-brownfield-plan.md](../../../docs/design/karu-brownfield-plan.md),
decisions B4, B12, Design section 2 "Composite specifics", change C5) and `add-record-keys` (archived) settle the
target. This design decides how it lands in code already shaped for it.

What the code already does, after `add-record-keys`:

- **`KeyDef`** (`src/Karu.Metamodel/KeyDef.cs`) already holds `IReadOnlyList<FieldDef> Parts`; only `Single` (throws
  above one part) and the single `Type`/`MaxLength`/`Generation`/`Assigned` properties assume one part. The design
  comment on the record already says "In this change it always has one part" — this change removes that limit.
- **`RecordKey`** (`src/Karu.Extensions.Sdk/RecordKey.cs`) already has the composite form, `Of(params object[])`,
  `TryParse(text, IReadOnlyList<RecordKeyPartType>, ...)` and tests (`record-keys` spec, "Composite key text"). No SDK
  change is needed.
- **Single-key choke points that assume one part:**
  - `KeyValues.KeyOf/Raw` take a `KeyType`/`KeyDef` and a single raw value; `KeyValues.KeyTypeOf(FieldDef)` returns one
    `KeyType?`.
  - `QueryResolver.ById/ExistsKey/UniqueCountKey/MatchingKeys/SnapshotsOfKeys/ReferencedByKey` and `ChildQueries.*Key`
    all build a single `RCompare(idField, Op.Eq, StoredKey(...))`.
  - `IWriteBuilder.Insert/Update/SoftDelete/HardDelete/KeyExists` (`Contracts.cs`) take one `RecordKey id` and both
    providers' write builders render `WHERE "id" = @id`.
  - `RecordKeyRoute.TryRead` parses the URL segment with `RecordKey.TryParse(text, KeyValues.PartType(entity.Key.Type), ...)`
    — one part type.
  - `AggregateWriter`/`ChildQueries` match a child row by its own single id (`child.Id.Name`), with the owner column
    bound separately.
- **Reference targets** (`ReferenceTarget.KeyType`, a single `KeyType`) and `FieldDef.ForMappedId`/`ForDeclaredId`
  already assume one part; this is unchanged, because this change refuses references to composite-keyed entities.

## Goals / Non-Goals

**Goals:**
- `KeyDef` and `RecordKey` carry two or more parts end to end: read, write, aggregate, collection-command, audit,
  notification and idempotent-command paths.
- No change to any public signature a single-key caller already uses (`IWriteBuilder`, `QueryResolver`,
  `RecordKeyRoute`, the SDK): a composite key is still one `RecordKey`, so every signature that already takes
  `RecordKey` keeps working; only the bodies that assumed one column change.
- Greenfield and existing single-key brownfield output stay byte-identical.

**Non-Goals (B12, carried from the brownfield plan and ADR-0046):**
- References to composite keys, multi-column joins and foreign keys.
- Composite roots with children of their own.
- Approval rules on composite-keyed entities.
- `date`/`datetime` key parts, generated key structs, and any further D28 catalogue item.
- Changing an existing entity's key shape in place (an alter from `id:` to `key:` is refused like other unsupported
  key alters, following `add-record-keys` design D5).

## Decisions

### D1. `KeyDef` for several parts

- `Type`, `MaxLength` and `Generation` stay meaningful only for a single-part key (`Parts.Count == 1`); a composite
  key's `Type` is unused and `Generation` is always `KeyGeneration.None` (every part is assigned, `add-record-keys`
  D6 extended: no part of a composite key is ever generated).
- `KeyDef` gains `IReadOnlyList<KeyType> PartTypes { get; }`, one per `Parts[i]` (an `int`/`string`/`uuid` field's own
  `KeyType`, or a reference field's `Target!.KeyType`). `Single` keeps throwing above one part, so every place that
  already calls `Single` continues to fail loudly if a composite key reaches it by mistake, instead of silently
  taking the first column.
- `KeyDef.Composite(parts)` factory mirrors `Surrogate`: every part a declared field, `Source = Declared`,
  `Assigned = true`, `Generation = None`.
- Rejected alternative: a separate `CompositeKeyDef` type. It would duplicate every signature that takes `KeyDef`
  (write builders, `MappedSchemaCheck`, the generator) for no behavioural gain, since every consumer already reaches
  the key through `EntityDef.Key`.

### D2. Key values for several parts

`KeyValues` gains:
- `RecordKey KeyOf(KeyDef key, IReadOnlyDictionary<string, object?> row)`: for one part, delegates to the existing
  `KeyOf(KeyType, object)`; for several, reads each part's raw value from `row` by its field name and builds
  `RecordKey.Of(part0, part1, ...)` using `PartTypes`.
- `IReadOnlyList<object> RawParts(KeyDef key, RecordKey id)`: the storage-form value of each part, in order (a
  reference part's raw form is its target's key, exactly as a plain reference field's value is today).
- `KeyOf(KeyDef, object raw)` (single raw value) stays and throws `InvalidOperationException` when `key.Parts.Count >
  1`, naming `KeyOf(KeyDef, IReadOnlyDictionary<string, object?>)` instead, so a caller that forgot to branch fails at
  once rather than reading the wrong column.

### D3. Multi-column conditions: `Keys.Match`

New `src/Karu.Data/Query/KeyMatch.cs` (shared by `QueryResolver` and `ChildQueries`, which already both depend on
`Karu.Data.Query`): `RCondition Match(Scope scope, EntityDef entity, RecordKey id, IValueConverter? values)` (and an
owner-qualified overload for children) returns:
- one `RCompare(column, Op.Eq, stored)` for a single-part key (today's behaviour, byte-identical SQL);
- `RAll` of one `RCompare` per part, in key order, for a composite key.

`QueryResolver.ById/ExistsKey/UniqueCountKey/MatchingKeys/SnapshotsOfKeys/ReferencedByKey` and
`ChildQueries.OwnedByKey/LiveIdsOfKey` call it instead of building one `RCompare` directly. `MatchingKeys`'s `IN` list
cannot express a composite tuple in one clause portably across SQLite and PostgreSQL without row-value syntax
support that SqlKata does not render identically on both; it is rewritten as an `OR` of per-key `AND` groups
(`RAny` of `RAll`s) when the key has more than one part, covered by its own golden SQL.

- **Sort tie-break.** `QueryResolver.AddIdTieBreak` appends one `ResolvedSort` per key column, in key order, instead
  of one. For a single-part key this is the existing single sort entry.
- **Rejected alternative.** A dialect-level composite `IN` using `(a, b) IN ((1,2),(3,4))`. PostgreSQL supports row
  values; SQLite's support is version-dependent and untested in the fixed `Microsoft.Data.Sqlite` version Karu pins.
  The `OR`-of-`AND` rewrite works identically on both and keeps `SqlKataQueryCompiler` dialect-neutral (ADR-0003).

### D4. Write builders: multi-column WHERE

`IWriteBuilder.Update/SoftDelete/HardDelete/KeyExists` keep their signature (`RecordKey id`). Both providers'
implementations change their `WHERE "id" = @id` line to:
- one `"<column>" = @id` for a single-part key (unchanged rendering, unchanged golden SQL);
- `"<col0>" = @id0 AND "<col1>" = @id1 ...` for a composite key, binding `KeyValues.RawParts`.

`Insert` is unchanged in shape: a composite key's parts are already named fields in `values` (every part is required
and assigned, so the caller already supplies them, exactly as today's single assigned key does), and
`IsGenerated(entity, field)` in the update path now checks membership in `entity.Key.Parts` instead of comparing to
`entity.Id.Name`, so no key part can be updated.

### D5. Aggregates and collection commands: matching by every key column

`AggregateWriter`/`ChildQueries` read, update and soft-delete a child by its own key, with the owner bound separately
today (`Owned(child, ownerId)` plus a single id comparison). For a composite child:
- `ChildItem.Id` is still one `RecordKey` (now with as many parts as the child's key), unchanged shape.
- The "owned by this root" check and the "which stored item is this" check share the same multi-column match (D3):
  when one key part is the owner reference, binding it from `rootId` and the rest from the submitted item's key is
  one `Match` call with each part's source chosen per part (owner parts from `rootId`, the rest from the item).
- A new item (an array entry without `id`, add-record-keys's rule) is not applicable the same way for a composite
  child whose non-owner key parts are given directly in the body, not generated: an item is "new" when no live row
  matches its full given key (owner plus every other part), not by the presence of an `id` property. This is a
  genuine behavioural difference from a single-key child and is covered by its own aggregates spec scenarios ("Order
  line as a composite child"). `AggregateWriter.Validate` branches on `collection.Entity`'s key shape: a single-key
  child keeps today's `id`-presence rule; a composite child looks up each item's full key among `cp.ExistingIds`
  (computed from the submitted values, not read from an `id` field, since the child has none).
- `CollectionActionStep` (collection commands, ADR-0033) is unaffected in shape: its own `key: <field>` is a single
  field used for duplicate detection within one save, unrelated to the child entity's own composite key; add,
  change and remove still address one item by that single field's value, and the write underneath uses the same
  multi-column match as any other write once the target row is found.

### D6. Model and rules

- **Schema.** `schemas/app.schema.json` entity property `key`: an array of two or more field names, mutually
  exclusive with `id` (`not: { required: ["id", "key"] }` or an equivalent rule-level check, whichever the existing
  `id`/`key` schema shape makes simpler — resolved during apply, not a spec-level decision).
- **KARU342** (`Codes.CollectionKey`'s neighbour; the next free KARU3xx code after KARU341). One code covers: an
  unsupported part type, both `id` and `key` declared, a reference to a composite entity, approval rules on one,
  children on one, and a composite entity as a child of anything but a single-key root. Each message names the
  specific rule, as KARU721's existing pattern reuses one code for several related pairings.
- **Builder.** `MetamodelBuilder.Keys.cs` (from `add-record-keys`) gains the `key:` branch: resolves each named field
  (already-built `FieldDef`s, so field order and types are known), checks the allowed part types, and builds
  `KeyDef.Composite`. The entity's `Fields` list keeps every key field as an ordinary, visible, read-only-after-create
  field; no synthetic `id` field is added.
- **Storage.** A mapped entity with `key:` has no `id:` entry in the storage file (`MetamodelBuilder.Storage.cs`); its
  key fields are ordinary entries under `columns:`, exactly like any other stored field. `MappedSchemaCheck.CheckKey`
  (renamed as needed) compares `entity.Key.Parts.Select(p => p.Column)`, in order, against the table's primary key
  columns or a unique index covering exactly that ordered set.

### D7. URLs and platform records

- **`RecordKeyRoute`.** `entity.Key.Type` (one `KeyType`) is replaced by `entity.Key.PartTypes` (D1) in the
  `RecordKey.TryParse` call; the multi-part overload already exists. No change to escaping or decoding.
- **Platform records** (audit, notifications, idempotent command requests) already store `record_key` as the
  canonical `RecordKey.Text` (`add-record-keys`); a composite key's text is just its composite form. No platform
  migration or store change.
- **Web.** No contract change: `RecordBase.id` is already `number | string`; a composite key's JSON id is a string
  (its composite text), exactly like today's string ids. The Playwright test proves round-tripping a key with a
  comma and a slash through `encodeURIComponent`, which already escapes both.

### D8. Import

`ModelImporter` (D15 of `add-record-keys`, left the composite case out with a forward-reference warning) gains:
- a composite primary key, every column importable as a key part, with no referencing foreign key → `key: [...]` in
  the entity, each part a plain field or a reference per D15's existing per-column rules;
- the same key, but referenced by another table's foreign key → `readOnly: true` with a warning (the referencing
  foreign key itself becomes plain fields, D15's existing rule for "a foreign key to a table outside the import"
  reused for "a foreign key to a composite key").

## Risks / Trade-offs

- **`MatchingKeys`'s `OR`-of-`AND` rewrite is less efficient than a single `IN`.** It matters only for bulk
  reference-check and snapshot reads of composite-keyed entities, which this change limits to at most one hop
  (composite entities cannot be referenced, so the list is always short: a save's own child rows). Mitigation: no
  further optimization planned; golden SQL documents the shape so a future change can revisit it if volumes grow.
- **A missed single-part assumption.** Any code that still calls `entity.Key.Single`, `entity.Key.Type` or
  `KeyValues.KeyOf(KeyDef, object)` on a composite key throws loudly (D1, D2), rather than silently reading one
  column. Mitigation: every group tests its paths with a composite-keyed fixture entity, and the final task group
  greps for `\.Key\.Single\b`, `\.Key\.Type\b` and `KeyOf(entity\.Key, [^,)]+\)` outside the files that intentionally
  guard the single-key case.
- **Composite child "new vs existing" rule differs from a single-key child's `id`-presence rule (D5).** Documented in
  the aggregates spec delta and tested with an add, a change and a removal in one save.
- **Binary/behavioural compatibility.** No SDK, API or wire-format change, so this risk class from `add-record-keys`
  does not recur here.

## Migration Plan

1. Existing single-key entities (greenfield and brownfield) are unaffected: `KeyDef.Parts.Count == 1` keeps every
   existing code path, SQL and JSON byte-identical.
2. A model adding `key: [...]` to a new entity needs no migration of existing data; it is a new table.
3. There is no supported path to turn an existing single-key entity into a composite one, or back, in place (D6's
   alter refusal, consistent with `add-record-keys` D5).
4. `samples/legacy-orders` and its fixtures grow `order_details`; `samples/backoffice` is untouched.

## Open Questions

None that change the specs, the approach or the task breakdown. Two implementation choices are left to apply time,
named in D6 and D3 because they do not change externally observable behaviour or the task groups: the exact
JSON-Schema shape for the `id`/`key` mutual exclusion, and whether `KeyMatch` lives in a new file or an existing one.
