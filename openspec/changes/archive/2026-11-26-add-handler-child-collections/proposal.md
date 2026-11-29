# Proposal: add-handler-child-collections

## Why

Karu already supports aggregate roots (`aggregate: true` with `children`), and the data API saves a root with its collections in one transaction. Command handlers cannot use them:

- `SchemaMap.Entity` and `EntityRecord` hide the children, so a handler cannot read an order's lines.
- `HandlerResult` can only `Set` fields of the root, so a handler cannot add, change or remove lines.
- Handler data (`IHandlerData`) can only create roots, and `HandlerDataRules` refuses `creates` on a child.

An application that keeps its lines inside the root (carts, orders) must otherwise model the lines as standalone entities, with their own pages, permissions, row filters and queries.

## What Changes

- **SDK.**
  - `EntitySchema.Collections`: the collection name mapped to the child's schema (without the owner field).
  - `EntityRecord.Children(collection)` and `HasChildren(collection)`. `FromJson`, `Create` and `WriteTo` read and write collection arrays. An unknown name throws `UnknownFieldException`. A known collection the record was not given throws `InvalidOperationException`, so an unloaded collection is never mistaken for an empty one.
  - `HandlerResult.SetChildren(collection, items)` and `CollectionChanges`. The data API's replace semantics apply: an item with an `id` updates that live child, an item without one adds a child, and a child left out is deleted.
  - `ChildEffects`: the wire form of a collection change. It travels in the invocation result's `changes`, under the collection name, as a JSON array.
- **Runtime.**
  - Command-handler records carry every collection. Create and update handlers see the submitted collections (on update merged with the stored ones the body leaves out). Custom and delete handlers see the stored ones.
  - A handler's collection change is validated as a submitted collection. It runs the child calculations and rules and is written in the same transaction. The collection's `readonlyWhen` does not apply to it.
  - Handler data query rows carry their children, and `Create` accepts collection arrays.
- **Testing.** `ExtensionTestHost.Record` builds roots with children. `HandlerOutcome.CollectionChanges` and `Children(name)` expose the replaced collections.
- **Migrations.** `karu migrations add` lets an existing entity become a child when its table already has a required reference to the root under the owner field's name. That column becomes the owner column unchanged. Without such a column, the change is still refused. This is how the ecommerce sample folds `CartLine` and `OrderLine` into their roots.
- **Generator.** No change. Typed projections ignore collections, and handlers read them through `Record.Children`.

Not in this change: typed children in generated projections, collection changes from event subscribers, and handler data creates of a child on its own. A child is still created through its root.

## Decisions relied on

- ADR-0004 (untyped records), ADR-0005 (one invoker interface and JSON wire format).
- add-children-and-value-objects D5/D6 (children saved inside the root's transaction, replace semantics).
- Transaction-scoped handler data (`IHandlerData`, on this branch).

## Models touched

- Application model: none. No new YAML keys; existing `aggregate`/`children` declarations become visible to handlers.
- UI model: none.
- Infrastructure model: none.
