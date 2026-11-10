# Proposal: add-children-and-value-objects

## Why

ADR-0009 puts aggregates and value objects in the application model. ADR-0022 says that deleting a root soft-deletes
its children. The pilot model needs both: Customer with addresses and an Address value object, Order with lines,
Return with lines. The metamodel has only flat entities today, so a BA cannot say "an order owns its lines" or "a
billing address is five fields that belong together". Phase 3 stage 3.7 builds them before the conditions/audit
change (3.8) that depends on them.

## What Changes

- **Value objects.** A feature declares `valueObjects: { Address: { fields: ... } }` with scalar fields (`type`,
  `required`, `min`, `max`, `values`, `precision`, `scale`, `default` on enums, `renamedFrom`). An entity field
  `billing: { value: Address, required: true }` (or `Feature.Address` across features) holds one. It is stored as
  flattened nullable or NOT NULL columns `billing_line1`, `billing_city`, ... (pilot-model question 3). It travels
  in JSON as a nested object (`"billing": { "line1": ..., "city": ... }` or `null`) and is validated part by part
  (`billing.city`). Query paths, user filters and views can use `billing.city`. Value objects hold no
  references, nested value objects, computed fields or unique fields, and are not allowed in command inputs or
  event payloads.
- **Aggregates.** `aggregate: true` and `children: { addresses: CustomerAddress }`, or the long form
  `{ entity: CustomerAddress, readonlyWhen: <condition on the root> }`. A child entity belongs to exactly one
  collection of one root in the same feature. Nesting is one level only. Its table gets a platform owner column
  (`customer_id`, NOT NULL, foreign key and index), which is not exposed in JSON or UI.
  - Children are read and written only through the root. The root's GET returns each collection as an array
    ordered by id, and POST and PUT accept the arrays. A PUT diffs the collection: an item with an `id` updates
    that child, an item without one creates a child, and a missing child is soft-deleted. A collection key left out
    of a PUT keeps the children unchanged. Root and children are validated and written in one transaction.
    Errors use paths such as `addresses[1].address.city`.
  - Child entities get no `/api/data`, list, lookup or command endpoints, no pages or navigation, no commands,
    permissions, state machines, approvals, queries or subscribers of their own. No reference field may target
    them. Their own `rules` and computed fields run on each child save.
  - `readonlyWhen` on a collection is evaluated on the stored root. While it is true, a PUT that changes the
    collection is 409 `notAvailable`. Records carry `_readOnly: [<collection>]` so the UI can draw it.
  - Deleting a root soft-deletes its live children in the same transaction with the same `deletedAt`. A record
    that live records still reference cannot be deleted, as today; references from live children count.
- **Migrations** (through add-alter-migrations, no snapshot format change): value-object parts are snapshot
  columns named `billing.line1`. Adding, dropping or renaming a value-object field (`renamedFrom`) or one of its
  parts alters every table that uses it. A new collection creates its child table after the root. Making an
  existing entity a child, or a child a plain entity, is refused.
- **UI defaults (no UI keyword):**
  - Form and detail fields of type `value` carry their part fields.
  - Default list pages leave value-object fields out of the columns; declared grids can use `billing.city`.
  - Detail and create pages of a root carry `children`: each collection's label, entity and child form fields,
    drawn as an editable nested grid after the sections.
  - The renderer adds value-object fieldsets and child grids, using compiled templates and theme tokens.
- **Extensions:** value-object fields reach rules, calculations and handlers as nested objects in the wire
  record, the untyped view and generated typed records. A child's contracts see the child. Children in the root's
  extension input wait for a later change.
- **Sample:** a new feature `customers` with Customer (aggregate, `billing: Address`, status Active/Blocked with
  BlockCustomer/UnblockCustomer) and children `addresses: { entity: CustomerAddress, readonlyWhen: { status:
  Blocked } }`, where CustomerAddress has `address: Address`. Reasons: it is the pilot target's own
  customers feature; one example covers a value object both on a root and inside a child; it reuses the state
  machine for the collection's `readonlyWhen`; and it leaves Product, its approval and its tests untouched.
  Product.dimensions or a Bundle aggregate in catalogue would change Product's JSON and dozens of tests.
  **BREAKING (sample):** the sample gains a second feature, a fourth migration script and a `Customers` navigation
  group. Sample-based tests and the dev database follow (`karu migrate` applies the new script).
- No new NuGet or npm package. Not included: `requiredWhen` and field `readonlyWhen` (3.8), orders/returns
  features, nested children, child reordering, restore, children in root extension input, child endpoints.

## Capabilities

### New Capabilities

- `value-objects`: declaring value objects and value fields, their flattened storage, JSON shape and validation,
  and their query paths.
- `aggregates`: aggregate roots and child collections, the restrictions on child entities, nested reads and
  writes through the root, collection `readonlyWhen`, and the soft-delete cascade.

### Modified Capabilities

- `data-api`: reading one record returns its child collections.
- `schema-migrations`: refused changes now also cover an entity becoming or leaving a child collection.
- `named-queries`: paths into value-object fields.
- `extension-sdk`: value-object fields in contract records.
- `ui-metadata`: no pages for child entities, value fields with parts, list columns without value fields, child
  collections on detail and create pages, and default navigation without child entities.
- `web-renderer`: value-object fieldsets, nested child grids, and smoke tests for both.

## Impact

Relies on ADR-0022 (soft delete and cascade, referenced records cannot be deleted), ADR-0023 (implicit
create/update/delete with server-enforced `readonlyWhen`, now also on a child collection) and pilot-model question 3
(value objects as flattened columns). It follows ADR-0009 (aggregates and value objects in the application model),
ADR-0006 and add-alter-migrations (pure SQL alter scripts), ADR-0007 (UI defaults computed at runtime), ADR-0008
(compiled templates, theme tokens), ADR-0015 (references by name), ADR-0018 (label keys) and ADR-0021 (both
dialects).

Models touched: the application model (`valueObjects`, `value`, `aggregate`, `children`) and computed UI defaults.
There are no UI-model keywords and no infrastructure changes.

Affected code: `schemas/app.schema.json`; `src/Karu.Metamodel`, `src/Karu.Model` (builder, rules, codes);
`src/Karu.Data` (snapshot, alter diff, records, pipeline, queries); both dialect providers (DDL and writes);
`src/Karu.Extensions*` (wire record, schema map, generator); `src/Karu.Ui`; `src/Karu.Runtime` (endpoints);
`web/src/app` and `web/e2e`; `samples/backoffice`; and docs (ADR-0022/0009 amendments, pilot-model README, runtime
README).
