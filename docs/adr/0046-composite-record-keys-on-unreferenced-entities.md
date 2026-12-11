---
status: accepted
date: 2026-12-11
decision-makers: Karthick
---

# Composite record keys on unreferenced entities (extends D28)

## Context and Problem Statement

`add-record-keys` (ADR-0045) gave every entity one canonical key, with one part. Legacy line-item and link tables —
an order's line items, keyed by `(order_id, product_id)` — have no single column that identifies a row, and
`karu db import` (ADR-0044) leaves such tables out. The brownfield plan's C5 (`docs/design/karu-brownfield-plan.md`,
decisions B4, B12, Design section 2 "Composite specifics") scopes a composite key to entities that nothing
references, so the single-key semantics ADR-0045 settled do not reopen. How does a composite key fit the metamodel,
`RecordKey`, reads, writes and aggregates that ADR-0045 already built?

## Decision Drivers

* ADR-0045's single-key paths, SDK surface, API shapes and platform `record_key` columns stay unchanged
* `RecordKey`'s composite text form (already defined and tested by `add-record-keys`) is used, not redesigned
* No reference, join or foreign key needs more than one column, because every reference target still has a one-part
  key
* SQLite and PostgreSQL behave alike (ADR-0021)
* No new package

## Considered Options

* A composite key of an entity's own fields, limited to entities that nothing references and that have no children
  of their own
* Composite keys everywhere, including as reference targets and with multi-column foreign keys
* A synthetic single surrogate key under every composite natural key, with the natural columns as a unique
  constraint only
* Generated key structs in the SDK and generator for composite keys

## Decision Outcome

Chosen option: **a composite key of an entity's own fields, limited to entities nothing references**, because it
covers real line-item and link tables without redesigning reference, join or foreign-key handling.

* **Application model.** `key: [field, ...]` on an entity declares a natural key of its own fields, in key order,
  instead of the surrogate or declared `id`. Key fields are required, always given by the caller (Karu generates no
  part), read-only after create (changing one is 422 `readOnly`), and of type `int`, `string` (with `max`), `uuid`,
  or a reference to an entity with a single-part key. `date`, `datetime`, `decimal`, `bool` and `enum` parts are
  refused, because D28's temporal and flag semantics have no canonical key text yet.
* **No entity may reference a composite-keyed entity.** It also has no children of its own, and approval rules on it
  are refused, because the pending-approval `EXISTS` compares a single escaped key column. It may itself be a child
  of a single-key root: a root still has one surrogate or declared id.
* **Infrastructure.** A mapped entity with `key:` has no `id:` entry; its key columns are the key fields' columns,
  in order, and `MappedSchemaCheck` compares them, in order, with the primary key or a unique index.
* **`RecordKey`.** The composite form ADR-0045 already defined (parts joined by `,`, `%` escaped as `%25` and `,` as
  `%2C`) is built and parsed on live paths for the first time: `RecordKey.Of(part, ...)`.
* **Reads.** Get-by-key is an `AND` of equalities, one per key column; the sort tie-break appends every key column,
  in order, after any declared sort.
* **Writes.** `INSERT` takes every key column as given. `UPDATE` and `DELETE` match every key column plus the live
  condition. Aggregate and collection-command row matching uses every key column of a composite child, never one.
* **SDK.** No generated key structs: the existing `RecordKey.Of(...)` already expresses any number of parts, so
  extensions need no new type.

### Deferred from D28 and from this decision

* References to composite keys, and multi-column joins and foreign keys
* Composite roots with children of their own
* Approval rules on composite-keyed entities
* `date`, `datetime`, `decimal`, `bool` and `enum` key parts
* Generated key structs in the SDK or generator for composite keys

### Consequences

* Good, because line-item and link tables with multi-column keys become modellable and importable
* Good, because `RecordKey`'s composite form, defined ahead of need by ADR-0045, needs no format change
* Good, because every reference, join and foreign key stays single-column; no change to `ReferenceTarget` or the
  write builders' column resolution beyond the key match itself
* Bad, because a composite entity cannot be looked up from elsewhere by reference, which real schemas sometimes want
  (deferred, not ruled out forever)
* Bad, because `MatchingKeys`' bulk lookup cannot use a single portable `IN` across SQLite and PostgreSQL for a
  composite key and is rewritten as an `OR` of per-key `AND` groups, which is less efficient at scale
* Neutral, because greenfield and existing single-key brownfield behaviour, SQL and JSON are unchanged

### Confirmation

The change `add-composite-keys` implements this decision:

* Metamodel and rule tests for `key:` declaration, its restrictions and refusals.
* Golden SQL per dialect for composite reads and writes.
* Shared behaviour tests for a composite-keyed entity as a child of a single-key root: create, update (keep, change,
  add, remove by full key), delete with cascade.
* `samples/legacy-orders` gains `order_details` (`order_id`, `product_id`, `quantity`) as a child of `orders`.
* A Playwright test on the legacy-orders sample with a composite detail URL round trip and a key part containing a
  comma and a slash.
* `samples/backoffice` and every existing single-key golden stay byte-identical.

## Pros and Cons of the Options

### Composite keys limited to entities nothing references

* Good, because it needs no change to reference resolution, joins or foreign keys
* Good, because the composite text form already exists and is only now exercised
* Bad, because a later need to reference such an entity needs a new change

### Composite keys everywhere

* Good, because it reaches the full D28-adjacent target in one step
* Bad, because every reference column, join and foreign key becomes potentially multi-column, which touches far more
  of the engine for no current need

### A synthetic surrogate under a natural composite key

* Good, because every existing single-key path keeps working unchanged
* Bad, because it hides the natural key from the API and SDK, against the settled "a composite key is given by the
  caller and visible"; it also adds a column the brownfield mapping cannot always add to an existing table

### Generated key structs

* Good, because call sites would be typed per entity
* Bad, because `RecordKey.Of(...)` already expresses any number of parts without a generated type, and a struct per
  composite shape would multiply the generator's surface for no behavioural gain

## More Information

* Source: [../design/karu-brownfield-plan.md](../design/karu-brownfield-plan.md), decisions B4 and B12, Design
  section 2 "Composite specifics", change C5 (add-composite-keys).
* Extends D28 ([../design/karu-design-plan.md](../design/karu-design-plan.md), "Logical types and entity identity"):
  D28 left composite ids to a separate design; this ADR is that design, limited as above.
* Relies on ADR-0015 (references by name: the refusal that no reference may target a composite-keyed entity extends
  its resolution rules), ADR-0033 (collection commands: a collection's own single-field `key:` is a distinct concept
  from an entity's `key: [...]`, unaffected by this decision), ADR-0042 (storage mapping) and ADR-0045 (record keys
  and typed single ids, including the composite `RecordKey` text form this decision exercises).
