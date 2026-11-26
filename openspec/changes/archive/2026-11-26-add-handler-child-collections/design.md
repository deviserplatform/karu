# Design: add-handler-child-collections

## D1. Collections are part of the entity schema, not fields

`EntitySchema` gains `Collections` next to `Fields`. A collection is not a `FieldKind`, because a field has one value and the wire format of a field has one shape per kind. `SchemaMap.Entity(entity, model)` adds the collections. The one-argument overload stays without them, so calculations, rules and subscriber targets are unchanged. Command-handler contracts use the overload with collections.

## D2. Loaded or not

A record carries a collection only when its input held it. `Children` on a collection the record does not carry throws. If it returned an empty list instead, a handler could read an unloaded collection as empty and then write `SetChildren` from it, which would delete every child. The runtime always loads all collections for command-handler records and handler data query rows.

## D3. Wire format

The record writes each collection it carries after its fields: `"lines":[{…child wire format…}]`. A handler's collection change travels in the existing `changes` object under the collection name, as an array of effect objects (a reference as its id, plus an optional `id`): `"changes":{"note":"x","lines":[{"id":5,"product":2,"quantity":4},{"product":9,"quantity":1}]}`. A collection name never equals a field name (the model enforces this, and `EntitySchema` checks it), so the invocation result format needs no new property.

## D4. Where the change is applied

`SavePipeline.Handle` separates collection changes from field changes. It validates them with `AggregateWriter.Validate`, with the stored root (null on create) as owner. Ids must name the root's live children. A validation problem is the handler's fault and throws `ExtensionFailedException`, as a misfit field change does. Child calculations and rules run in step d (`Aggregates.Check`) together with the root's rules, and their errors make the save Invalid. The resulting plan replaces the submitted plan for those collections (`AggregateWriter.Merge`) and is written after the root, with child audit entries. A custom command whose handler changes only collections writes no root row, but still writes children and audit.

## D5. readonlyWhen

`ReadOnlyRefusal` runs on the client's submission before the handler, as before. The handler's plan never goes through it, the same way commands may change fields whose `readonlyWhen` holds. Handlers are trusted code that enforce their own business rules.

## D6. What the handler sees

- Create: the submitted items. Their ids are null and their references are resolved to display text.
- Update: the submitted items for the submitted collections, and the stored live children for the others.
- Custom command and delete: the stored live children.

Computed child fields that are not stored are calculated; stored ones are as read. Submitted items hold no stored calculations yet.

## D7. Handler data

`QueryCore` attaches each collection's live children (`AggregateWriter.Read`) before it builds the SDK record. `Normalize` turns sequences into lists, so `Create("Order", { lines = [...] })` reaches `SavePipeline.Create` as an ordinary body with a collection array.

## D8. Folding an existing entity into its root

`AlterDiff` used to refuse every entity that becomes a child. A child's owner column is a required reference to the root, named after the root (`order_id`), with a foreign key and an index. When the old table already has exactly that column (field name, `ref` type, NOT NULL, same target table), the diff adopts it as the owner and diffs the remaining fields as usual. Other cases are still refused, with a message naming the reference that would be needed. Data in the adopted column is kept, so existing lines stay attached to their roots.

## Layer rules

No YAML change and no new dependency. Loops and branching stay in C#.
