---
status: proposed
date: 2026-11-26
decision-makers: Karthick
---

# Collection keys and collection commands

## Context and Problem Statement

Handlers can read and replace a root's child collections, but the common edits are still written in C#: add a line, change its quantity, swap its product, remove it. Each handler finds the line by its product, merges duplicates and rewrites the whole collection, and each command copies its input from the child entity. The ecommerce sample does this twice, for carts and for orders. Should the model express "edit one item of a collection, identified by a field"?

## Decision Drivers

* The edit has no business logic, only an item's identity and a closed set of actions
* One rule for duplicate items, whichever path saves the collection
* The command's input should follow the child entity, not be copied
* Handlers that do real work (pricing, stock) must still see and shape the result

## Considered Options

* A collection `key` and `collection: { name, action }` on a custom command
* Generic "patch" endpoints for child items (add, change and remove by child id)
* Keep the edits in handlers

## Decision Outcome

Chosen option: "A collection `key` and `collection: { name, action }` on a custom command".
- `key` names the child field that identifies an item. Two live items of one root never share it, on every save path (`duplicateKey`).
- `action` is `add`, `change` or `remove`. `merge: { field: sum }` folds an add, or a change to another key, into the existing item. `fields` limits the inputs when a handler fills the rest.
- The input is derived from the child entity. The action runs after availability, follows the collection's `readonlyWhen`, and is validated and written like a submitted collection.
- A handler sees the collection with the action applied, and may replace it.

This amends ADR-0023: a custom command may consist of a collection action alone, besides a transition, `sets` or a handler.

Built in change add-collection-commands.

### Consequences

* Good, because cart-style editing needs no C#, and a handler like order re-pricing keeps only its business logic.
* Good, because duplicate items are refused the same way on the data API, in handlers and in commands.
* Bad, because adding a key to an existing collection does not fix stored duplicates. Such a root cannot be saved until its duplicates are fixed.
* Bad, because there is no database index on the key. Uniqueness relies on the serialized root writes of the runtime platform context.
* Bad, because a swap to another key creates a new item, so the item's id and audit history do not carry over.

## Pros and Cons of the Options

### Generic patch endpoints for child items

* Good, because no new command keys are needed.
* Bad, because a child id is not what a client knows (it knows the product), availability and roles would need a second home, and handlers would not run.

### Keep the edits in handlers

* Good, because there is no platform work.
* Bad, because every aggregate with lines repeats the find, merge and rewrite code, and duplicate rules differ per handler.

## More Information

* Design: [openspec/changes/add-collection-commands/design.md](../../openspec/changes/add-collection-commands/design.md).
* Related: ADR-0009 (aggregates), ADR-0023 (commands and conditions), ADR-0032 (idempotent commands).
