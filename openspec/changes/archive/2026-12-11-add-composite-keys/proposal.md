# Proposal

## Why

Legacy line-item and link tables are keyed by more than one column (`order_id, product_id`), and nothing references
them. `add-record-keys` (C4) gave Karu one canonical key per entity but only a single part; such tables stay out of
`karu db import` and cannot be modelled at all. Change C5 of the brownfield plan
([docs/design/karu-brownfield-plan.md](../../../docs/design/karu-brownfield-plan.md), decisions B4, B12, Design
section 2 "Composite specifics") adds a composite key of an entity's own fields, limited to entities nothing
references, so these tables become modellable without reopening single-key semantics.

## What Changes

- **`key: [field, ...]` on an entity.** Declares a natural key of its own fields in key order instead of the surrogate
  `id`. Key fields are required, always given by the caller (never generated), read-only after create (changing one
  is 422 `readOnly`), and of type `int`, `string` (with `max`), `uuid`, or a reference to an entity with a single-part
  key. `date`, `datetime`, `decimal`, `bool` and `enum` parts are refused. Rules use KARU3xx (KARU342, the next free
  code after KARU341).
- **No entity may reference an entity with `key:`.** Such an entity also has no children of its own, and approval
  rules on it are refused. It may itself be a child of a single-key root (an aggregate root still has one surrogate
  or declared single id).
- **Infrastructure.** A mapped entity with `key:` has no `id:` entry; its key columns are the key fields' columns, in
  order, and `MappedSchemaCheck` compares them, in order, with the primary key or a unique index.
- **`RecordKey` composite form, already defined by `add-record-keys`.** Parts in key order joined by `,`, `%` escaped
  as `%25` and `,` as `%2C`; a reference part is its target's single key. This change is the first to build and parse
  it on live paths (`RecordKey.Of(parts...)`).
- **Metamodel.** `KeyDef` gains several parts (`Parts.Count > 1`); references, joins and foreign keys stay
  single-column, because every reference target still has a one-part key (unchanged by this rule).
- **Reads.** Get-by-key expands to an `AND` of equalities over every key column; the sort tie-break appends every key
  column in order; golden SQL per dialect (SQLite and PostgreSQL).
- **Writes.** `INSERT` takes every key column as given (never generated). `UPDATE` and `DELETE` match every key
  column plus the live condition. `AggregateWriter` and collection commands match the rows of a composite child entity
  by every key column. Audit, notifications and idempotent command requests store the composite form in `record_key`.
- **SDK.** No generated key structs; extensions build and match composite keys with `RecordKey.Of(...)` and
  `RecordKey` parts; no new SDK surface beyond what `add-record-keys` already shipped.
- **API and web.** Composite keys travel in detail URLs and lookups through the existing `RecordKeyRoute` and
  `encodeURIComponent`; no new route shape.
- **Import.** `karu db import` emits `key:` for a composite primary key when no imported table references it, and
  otherwise keeps the table `readOnly` with a warning; a foreign key to a composite key becomes plain fields with a
  warning (unchanged from `add-record-keys`, now exercised against a real composite key).
- **Fixtures.** `samples/legacy-orders` gains `order_details` (`order_id`, `product_id`, `quantity`), a child of
  `orders`, in both fixture scripts and the sample model.
- **ADR-0046** "Composite record keys on unreferenced entities (extends D28)", status Proposed, naming the deferrals:
  references to composite keys, multi-column joins and foreign keys, composite roots with children, approvals on
  composite entities, date key parts, generated key structs.
- Greenfield output (`samples/backoffice`: model, snapshot, scripts, goldens) stays byte-identical; every existing
  greenfield and single-key brownfield golden SQL and JSON file is unaffected except where this change's own new
  fixtures and goldens are added.

## Capabilities

### New Capabilities
- `composite-keys`: the `key: [...]` declaration and its restrictions (allowed part types, no reference to such an
  entity, no children of its own, no approval rules on it), and composite key behavior in reads (AND of equalities,
  sort tie-break), writes (insert, update, delete, aggregate and collection-command row matching) and platform
  records.

### Modified Capabilities
- `metamodel`: `KeyDef` carries several parts for a composite key; `EntityDef.Key.Single` stays reserved for
  single-part keys; a reference target's key type is still restricted to a single-part key.
- `storage-mapping`: a mapped entity with `key:` has no `id:` entry; its key columns are checked, in order, against
  the primary key or a unique index.
- `entity-references`: a reference, a query `from`, a command `on`, an approval `on` and a child owner may not name an
  entity that declares `key:`.
- `aggregates`: a composite-keyed entity may be a child of a single-key root; it has no children of its own; child row
  matching (read, update, soft-delete, cascade) uses every key column, not just one.
- `model-import`: a composite primary key that no imported table references is emitted as `key:`; one that is
  referenced stays `readOnly` with a warning; a foreign key to a composite key becomes plain fields with a warning.

## Impact

- New: `docs/adr/0046-composite-record-keys-on-unreferenced-entities.md`; golden SQL and JSON for composite reads,
  writes and import, per dialect; `samples/legacy-orders` fixtures and sample additions (`order_details`).
- Changed: `src/Karu.Metamodel/KeyDef.cs` (parts already a list; validation of `Single` callers that assume one
  part), `src/Karu.Model/Rules/KeyRules.cs` and `MetamodelBuilder.Keys.cs` (composite declaration, part-type and
  reference-refusal rules), `src/Karu.Data/Query/{QueryResolver,ResolvedQuery,ChildQueries}.cs` and
  `src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs` (multi-column equality and sort), both providers'
  `IWriteBuilder` implementations (multi-column WHERE), `src/Karu.Data/Records/{SavePipeline,AggregateWriter}.cs`
  (composite child matching), `src/Karu.Data/Migrations/MappedSchemaCheck.cs` (ordered key-column comparison),
  `src/Karu.Data/Import/ModelImporter.cs` (composite key emission), `web/src/app` (no shape change expected; the
  Playwright test proves it), `src/Karu.Model/Diagnostics/Codes.cs` (KARU342).
- APIs: composite detail URLs use the existing `RecordKeyRoute` percent-decoding; no new endpoint shape.
- Dependencies: none added.

## Decisions relied on

- ADR-0045 (record keys and typed single ids): the canonical `RecordKey`, its composite text form, JSON rule and
  URL handling, all defined there and only exercised live by this change.
- ADR-0033 (collection commands): the collection-level `key: <field>` is a separate, single-field concept from an
  entity's own `key: [...]`; this change does not alter collection commands.
- ADR-0042 (storage mapping): mapped entities, their storage file and `MappedSchemaCheck`.
- ADR-0015 (references by name): the refusal rule that no reference may target a composite-keyed entity extends this
  ADR's resolution rules.
- ADR-0046 (new with this change): composite record keys on entities nothing references, extending D28.
