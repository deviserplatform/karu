---
status: accepted
date: 2026-11-26
decision-makers: Karthick
---

# Record ownership in the application model

## Context and Problem Statement

"A user sees and changes only their own records" is the most common row-level rule. With only the row-filter hook of ADR-0018, a model needs these for every owned entity:
- a row-filter contract and its C# class;
- a create handler that stamps the owner and an update handler that protects it;
- owner checks at the top of every command handler;
- checks that a submitted reference points at the caller's own record.

The ecommerce sample spends four row filters, two handlers and six repeated checks on this. Each one is easy to forget, and a forgotten one leaks or corrupts another user's data. Should ownership be a model keyword?

## Decision Drivers

* Configuration only (design principle 1): a field name and a role list, no branching
* One enforcement point for reads, writes and references, so no path forgets it
* No migration for models that already store an owner column
* The row-filter hook keeps working for rules that are not ownership

## Considered Options

* An `ownership` keyword, enforced through the row-filter path
* A built-in row-filter contract that models name like any other (`rowFilter: Karu.Owned`)
* Leave ownership to extensions

## Decision Outcome

Chosen option: "An `ownership` keyword, enforced through the row-filter path".

* `ownership: { field: owner, staff: [Support, Admin] }` on an entity: the declared string field holds the owner's identity (the persisted subject, else the user name). Staff roles and the platform see every record.
* `ownership: { via: order }`: the record belongs to the owner of the record it references (one hop).
* The ownership condition is ANDed with the entity's row filter, if any, wherever row filters apply today: lists, named queries, lookups, totals, reads by id, and the 404 for hidden records on update, delete and commands.
* Create stamps the owner from the caller; the field is read-only for clients and handlers afterwards. Trusted platform code may set it on create.
* A reference that a caller submits to an owned entity must point at a record the caller may see.

Built in change add-record-ownership. It amends ADR-0018: the row-filter hook gets a declarative sibling for ownership.

### Consequences

* Good, because the most common access rule is one line per entity, and the platform enforces it on every path, including references.
* Good, because the owner column is declared by the author, so its name, length and uniqueness stay in the model and existing data needs no migration.
* Bad, because there are now two sources of row filtering. They are combined in one method (`RowFilterSource.For`), so every read path gets both or neither.
* Bad, because ownership is fixed to one user per record. Shared records (teams, tenants) still need a row filter. Owner transfer is not supported yet.

## Pros and Cons of the Options

### A built-in row-filter contract

* Good, because it reuses the `rowFilter:` key with no new keyword.
* Bad, because the contract cannot say which field to compare or which roles are staff without arguments, which `rowFilter:` does not have. It would also not cover the create stamp or reference checks.

### Leave ownership to extensions

* Good, because there is no platform work.
* Bad, because every model writes the same filters and checks again, and the sample shows how many places that touches.

## More Information

* Design: [openspec/changes/archive/2026-11-26-add-record-ownership/design.md](../../openspec/changes/archive/2026-11-26-add-record-ownership/design.md).
* Related: ADR-0002 (conditions), ADR-0012 (identity), ADR-0018 (row-filter hook).
