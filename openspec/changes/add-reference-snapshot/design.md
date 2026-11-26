# Design: add-reference-snapshot

## Context

- References (ADR-0015): a `ref` field stores the target's id. On write it must point at a live record (`SavePipeline.CheckReferences`, `AggregateWriter.CheckReferences`, the command input check in `SavePipeline.RunOnce`), and for an owned target at a record the caller may see (`SavePipeline.Reachable`, ADR-0031).
- Paths: `RowFilterCondition.FieldOf` (`src/Karu.Data/RowFilters/RowFilterCondition.cs`) walks `brand.name` through references to a terminal field. Query paths compile to joins through the query compiler.
- Read-only platform fields: the owner field (ADR-0031) is `ReadOnly`. A body that sends it gets `readOnly`, a handler that changes it fails, and trusted platform code may supply it on create (`SavePipeline.Owner`).
- Save order (create and update): field validation, reference checks, child collections (`Aggregates.Validate`), stored calculations, `requiredWhen`, rules, handler, write. Collection commands build the proposed collection in `CollectionActionStep` before the rules and the handler.
- Conditions: `ConditionDef`, evaluated in SQL on one record by `SavePipeline.Matches`, as for `availableWhen` and ownership.

## Goals / Non-Goals

**Goals:**
- Copy values from a reference path into a field when the reference is set, and keep them read-only after that.
- Restrict which records a reference may be set to, with an ADR-0002 condition.
- Both on every save path, in the save transaction, with the same responses on SQLite and PostgreSQL.

**Non-Goals:**
- Recopying when the source changes later (that is a live path, which queries already offer).
- Snapshots of a reference, a whole value field or a computed field that is not stored.
- `snapshot` or `refWhen` on command inputs.
- Conditions that compare the target with the referring record (no field operand, as in ADR-0037).
- A custom message for `refWhen`.
- Changing `samples/backoffice`.

## Decisions

### D1. Snapshot shape and load checks

- `snapshot: <path>` is the fourth way to give a field its kind, next to `type`, `ref` and `value`. It has no short form.
- The path has two or more segments.
  - The first is a reference field of the same entity, not the owner reference of a child entity.
  - Each middle segment is a reference field of the entity reached so far.
  - The last segment is a stored scalar field or a value-object part (`customer.billing.city`). It is not a reference, a whole value field, `id`, `deletedAt` or a computed field that is not stored. The walk is `FieldOf`'s, moved to where both the loader and the runtime can use it.
- A snapshot field may declare `renamedFrom` only. Any other key, such as `type`, `required` or `readonlyWhen`, is KARU339 at that key.
- KARU339 also covers:
  - an unknown segment (did-you-mean),
  - a snapshot field named in a command's `sets` or as an ownership `field`,
  - a snapshot field used as a collection `key`,
  - a snapshot field on a command input,
  - a cycle (a snapshot whose path ends at a snapshot that leads back to it).
- Schema (`schemas/app.schema.json`): `field` gains `snapshot` (a dotted path pattern) and `refWhen` (`#/definitions/condition`). The description says a field gives one of `type`, `ref`, `value` or `snapshot`. Keep within the keywords allowed by `SchemaKeywordTests`.

### D2. Snapshot type and storage

- The builder resolves snapshots after every entity's own fields are built, following snapshot-of-snapshot chains in dependency order.
- The field copies the source's type and value constraints: `min`, `max`, `values` and their labels, `precision`, `scale`, and the named type (ADR-0030), so the generator and `Label.ForEnumValue` treat it as that type.
- It does not copy `unique`, `default`, `computed`, `readonlyWhen` or `requiredWhen`.
- It is required when the first reference, every middle reference and the source field are required. Otherwise it is optional. So the column is NOT NULL exactly when the path always gives a value.
- `FieldDef` gains `Snapshot` (the path, the first reference field and the source field) and is `ReadOnly`.
- Storage: an ordinary column of the derived type. `ModelSnapshot` is built from `FieldDef`, so replacing `sku: { type: string, max: 40, required: true }` with `sku: { snapshot: product.sku }` (where Product's `sku` is `string(40)`, required) gives no migration. If the source's type changes later, the snapshot column changes in the same generated migration.

### D3. When a snapshot is copied

A snapshot is copied from its first reference when that reference is set. The copy happens in step 1, right after the reference checks of D7, so that calculations, `requiredWhen`, rules and the handler see the value, and the fast path without them writes it.

| Save path | Copied when |
| --- | --- |
| Create of a root record | always (a null reference gives null) |
| Update of a root record | the submitted reference differs from the stored one |
| Child item in a submitted collection | the item is new (no id), or its reference differs from the stored item's |
| Collection command (`add`, `change`) | the action adds an item, including the new item of a `change` with `new<Key>` |
| Handler change of a root reference (step b) | the handler's value differs from the record's, and the record is overlaid and recalculated as today |
| Handler-replaced collection | as for a submitted collection |
| Nested create, subscriber, completion | as for create, update and collections |

- An item or record whose reference does not change keeps its stored snapshot values. They are not written again, and the handler's record carries the stored values, so `EditOrder` can price every line from its snapshot.
- Reading: per save, one compiled read per reference field and collection. It selects every snapshot path of that reference from the target by id (`id IN (...)` for a collection), with the joins that query paths use, through the query compiler (no raw SQL). Middle records are live, because a record with live references cannot be deleted (soft-delete).

### D4. Read-only, and values supplied by trusted code

- Clients: a body (root or child item) that sends a snapshot field gets `readOnly` with "<Label> is copied from <Reference label> and cannot be set.", as for the owner field.
- Trusted platform code (`scope.PlatformOrigin` set: a handler's nested write, a subscriber, a completion; and a handler's own changes and replaced collections) may send a snapshot value in the same write that sets or changes its reference.
  - That value is checked with the field's rules and kept instead of the copy, per field. Fields it leaves out are copied.
  - This is how a replacement order keeps the old order's prices.
- Trusted code that sends a snapshot value without a reference change must send the stored value. Otherwise the handler fails: "the handler changed 'sku', a snapshot of product.sku; it is copied when product is set." An equal value is ignored, so `EditOrder` may send its lines back unchanged.

### D5. Reference conditions: shape and load checks

- `refWhen: <condition>` on a reference field of an entity or child entity. It is an ADR-0002 condition on the target's fields and reference paths, checked like a query `where` (paths and value types).
- KARU340 covers:
  - a parameter (`{ param: ... }`),
  - `refWhen` on a non-reference field or a snapshot field,
  - `refWhen` on a command input,
  - a path problem (with the condition checker's message).
- A collection command's derived key input keeps no condition of its own. The check runs on the item the action adds (D6).

### D6. Reference conditions on writes

- Checked when the reference is set or changed, on the same save paths and under the same "changed" rule as D3, after liveness and ownership and before the copy. A null reference is not checked; `required` covers it.
- Evaluated with `Matches(target, id, condition)` in the save transaction, so the SQL is the condition compiler's on both providers.
- Checked for trusted platform code too. The condition is a business check, and the only exemption for trusted code is permission-like (ownership visibility, ADR-0031). This matches `RunOnce`'s rule that trusted callers bypass only user permissions.
- Failure:
  - `reference` with "<Target label> <id> is not available.". The message names the submitted id, not the display text, so it shows nothing of a record the caller may not see. It reports at the field, at `lines[1].product` for an item, and at the key input for a collection command.
  - In a nested write, the failure is the existing handler data failure (422 `handler`, with that message).
  - In a handler's own change of a reference, the failure is 422 `reference` at the field, not an extension failure: it is a business refusal, not a handler bug.

### D7. Order of the checks in step 1

For each reference that is set or changed: live, then ownership visibility (caller writes only), then `refWhen`, then the snapshot copy. Errors join the field errors in field order, as today. A reference with an error copies nothing.

### D8. UI metadata, generator and SDK

- UI metadata (`src/Karu.Ui/EffectiveUi.cs`): a snapshot field is read-only on detail pages, absent from create pages, and read-only in child grids, as the owner field is.
- Generator (`Projection.ReadFields`, `Resolution.cs`): a snapshot field is emitted with the source's C# type (one shared enum for a named enum type). Resolution follows the path across features, as reference resolution does. A snapshot that cannot be resolved is left to the loader's KARU339.
- SDK: no new API. A handler reads snapshot fields like any field.
- Collection commands: the derived input already leaves out read-only child fields. The KARU338 check "without a handler, `fields` must include every required child field without a default" also accepts snapshot fields (amended requirement).

### D9. Open question (please review)

Should `refWhen` apply to trusted platform writes?
- The proposal says yes (D6): `PlaceOrder` then needs no status check, because creating the order's lines checks it.
- The cost: `StartReplacement`, which re-creates a paid order's lines, refuses a replacement while any of its products is discontinued.
- The alternative is to exempt trusted writes, as ownership visibility is. Then `StartReplacement` keeps working, but `PlaceOrder` keeps its one-line status check, and `refWhen` no longer says "every reference was valid when set".
- A third option is for the sample to drop discontinued lines in `StartReplacement` (C#) and keep D6.

Implemented as D6 and the accepted ADR-0034 say: trusted writes are checked. The sample's `tests/http_test.py` pins
the consequence (`ReplaceOrder` on a paid order that holds a discontinued product is 422 `handler`, "Product N is not
available."). The third option stays open as a sample-only change.
