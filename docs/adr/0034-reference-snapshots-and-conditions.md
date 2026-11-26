---
status: proposed
date: 2026-11-26
decision-makers: Karthick
---

# Reference snapshots and reference conditions

## Context and Problem Statement

An order line has to keep the product's SKU, name, price and tax class as they were when it was ordered. If the line read them through the reference, a later price change would rewrite past orders. The model has no way to say "copy this value from the referenced record", so the ecommerce sample copies the values in C# (`Orders.FromCatalogue`, called by `PlaceOrder` and `EditOrder`). That needs two handler queries, `Catalogue.ProductById` and `Catalogue.CategoryById`, declared in the `data:` lists.

The same handlers also check that the product is `Active` when a line is added (`FromCatalogue`, `Carts.Check`, used by `OpenCart` and `ChangeCart`). A reference can only be checked for being live (ADR-0015) and, for owned targets, visible (ADR-0031). It cannot be checked against a condition on the target.

Neither copy nor check has any logic in it beyond a path and a condition. Should they be model keywords?

## Decision Drivers

* Configuration only (design principle 1): a path and an ADR-0002 condition, with no loops and no branching
* A snapshot must not change after it is taken, and clients must not be able to forge it
* One semantics on every save path: record bodies, child collections, collection commands and handler writes
* No migration for a model that turns an ordinary field into a snapshot of the same type
* The C# hooks keep working for copies or checks that need code (such as the tax rate, which depends on the shipping country)

## Considered Options

* `snapshot: <path>` on a field and `refWhen: <condition>` on a reference field
* A computed field with a "frozen" flag (`computed: X, frozen: true`), filled by a calculation contract
* Keep the copy and the check in C# handlers

## Decision Outcome

Chosen option: "`snapshot` and `refWhen`".

* `sku: { snapshot: product.sku }` declares a field whose value the platform copies from the end of a reference path. The path starts with a reference field of the same entity and may follow further references (`product.category.taxClass`). The field takes its type from the source field. Its value is copied when the record (or child item) is created or that reference changes, and it is read-only otherwise.
* `product: { ref: Catalogue.Product, refWhen: { status: Active } }` declares a condition that the referenced record must meet. The condition uses the ADR-0002 grammar on the target's fields and is checked only when the reference is set or changed, on every write. Trusted platform code is checked too, because the condition is a business check, not a permission.
* Trusted platform code (a handler's nested write, a handler's collection change, a subscriber or a completion) may supply snapshot values when it sets the reference. The supplied values are kept, as ADR-0031 keeps an owner written by trusted code. This lets a replacement order keep the prices of the order it replaces.

Built in change add-reference-snapshot.

### Consequences

* Good, because a reviewer can see in the model which values are frozen and which references are restricted.
* Good, because the copy and the check run in the save transaction, on every save path, before calculations, rules and the handler. A handler sees the copied values.
* Good, because clients cannot set a snapshot (`readOnly`), and handlers cannot change one without changing its reference.
* Good, because turning `sku: { type: string, max: 40, required: true }` into `sku: { snapshot: product.sku }` keeps the same column, so no migration is needed.
* Bad, because a condition checked only when the reference changes is not an invariant. A product can be discontinued while carts and pending orders hold it. Checkout catches that case, because creating the order sets the reference.
* Bad, because a trusted write that re-links a record whose target no longer matches is refused. The sample's `StartReplacement` can no longer replace a paid order that holds a discontinued product (see the design's open question).

## Pros and Cons of the Options

### A computed field with a "frozen" flag

* Good, because it reuses `computed:` and the calculation contract.
* Bad, because the copy still needs a C# calculation, so the line count does not drop.
* Bad, because a calculation receives only its own record (`Calculate(record)`) and cannot read the referenced one, so the contract would need new data access.
* Bad, because a stored computed field is recalculated on every save, so "frozen" would change what `computed` means.

### Keep the copy and the check in C#

* Good, because nothing changes.
* Bad, because every model that snapshots reference data repeats queries, `data:` lists and a status check, and each handler has to remember to make the check.

## More Information

* Design: [openspec/changes/add-reference-snapshot/design.md](../../openspec/changes/add-reference-snapshot/design.md).
* Related: [ADR-0002](0002-structured-conditions.md) (the condition grammar, unchanged), [ADR-0015](0015-references-by-name.md) (references), [ADR-0030](0030-named-field-types-and-shorthand.md) (named types, which a snapshot keeps), [ADR-0031](0031-record-ownership.md) (trusted writes and read-only platform fields), [ADR-0033](0033-collection-commands.md) (collection commands).
