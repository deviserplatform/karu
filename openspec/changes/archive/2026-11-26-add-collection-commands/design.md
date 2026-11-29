# Design: add-collection-commands

## D1. The model form

```yaml
entities:
  Cart:
    aggregate: true
    children:
      lines: { entity: CartLine, key: product, readonlyWhen: { status: CheckedOut } }
commands:
  AddItem:
    on: Cart
    collection: { name: lines, action: add, merge: { quantity: sum } }
    availableWhen: { status: Open }
  ChangeItem:
    on: Cart
    collection: { name: lines, action: change, merge: { quantity: sum } }
    availableWhen: { status: Open }
  RemoveItem:
    on: Cart
    collection: { name: lines, action: remove }
    availableWhen: { status: Open }
```

`key` only exists in the long form of a collection entry. The checks and the derived input live in `CollectionCommandRules`, which runs right after the field-type expansion, so every later rule and the builder see an ordinary `input`. The command rules skip the input checks of a collection command, because the child's field rules already ran. The metamodel keeps it as `ChildCollectionDef.Key` and the command's block as `CommandDef.Collection` (`CollectionActionDef`: collection name, action, merge fields, input fields).

## D2. The key (KARU337)

The key names a field of the child entity that is required, not computed, not the owner field, and of type `ref`, `string`, `int`, `enum` or `date`. Decimals, booleans, datetimes and value fields are refused, because equality on them is unclear or rarely an identity.

Uniqueness is among the live children of one root. It is checked in `AggregateWriter.Validate` on the whole proposed collection, so it covers every save path:
- data API create and update, whose array replaces the collection;
- handler collection changes (`SetChildren`);
- collection commands, whose result goes through the same validation (D5).

The second item with a key already used is 422 `duplicateKey` at `<collection>[<n>].<key>`, naming the first item. There is no database index. Root writes in the runtime platform context are already serialized by the provider's write gate (add-idempotent-commands D4), so two requests cannot both add the same key. A collection that gets a `key` while stored roots hold duplicates still loads. The next save of such a root is refused until the duplicates are fixed.

## D3. The command block (KARU338)

`collection` is allowed on a custom command (not `kind`), on an aggregate root, naming one of its collections that declares a `key`. Each of these is a positioned KARU338 error:
- an unknown collection, or a collection without a `key`;
- `input`, `sets`, `transition` or `idempotent` next to `collection`. The input is derived (D4); combining a collection edit with a state move or `sets` is left for later.
- `merge` on `remove`. A `merge` field that is not an `int` or `decimal` writable child field other than the key. A `merge` value other than `sum` (refused by the schema).
- `fields:` naming the key, an unknown child field or a field that is not writable. `fields:` on `remove`.
- `fields:` that leaves out a required child field without a default when the command has no handler. Nothing would fill it.
- a derived input name `new<Key>` that equals a child field name.

`handler`, `rules`, `emits`, `roles` and `availableWhen` are allowed. `CommandDef` accepts a custom command with only `collection`, which amends ADR-0023's "transition, sets or handler".

## D4. Derived input

The builder expands the block into ordinary `CommandDef.Input` fields before the model rules run, as add-field-types expands short fields:
- `add`: the key, then the writable child fields other than the key (all of them, or those in `fields:`), in child declaration order;
- `change`: the same, then `new<Key>` (`newProduct`): the key's type, optional;
- `remove`: the key only.

Writable means not the owner field, not computed, not a platform field and not a value field, because command inputs hold no value fields. A required value field of the child therefore needs a handler, or the command is KARU338. Each input is the child's `FieldDef` with its constraints, requiredness and default, labelled with the child field's label (`Sales.CartLine.quantity`). `new<Key>` gets the label text "New <key label>". So input validation, reference reachability (ownership), the UI form, the effective UI command and scenarios need no change.

## D5. Where the action runs

`SavePipeline.RunOnce` gains one step after availability:
1. the System check, live and input validation, then the replay check;
2. availability;
3. **the collection action:**
   - a. Read the stored live children of the collection (`AggregateWriter.Read`) and find the item whose key equals the key input. `change` and `remove` without a match are 422 `notFound` at the key input. `add` with a match and no `merge` is 422 `duplicateKey` at the key input.
   - b. Build the new collection as a replace-semantics array: every stored child with its `id` and stored values, then the action. `add` appends an item (or sums the `merge` fields into the match). `change` replaces the matched item's input fields. With `new<Key>`, it removes the item and appends one with the new key, or sums into the item with that key when `merge` is declared and the key is already present (without `merge`, 422 `duplicateKey` at `new<Key>`). `remove` leaves the item out.
   - c. The collection's `readonlyWhen` on the stored root refuses the action with 409 `notAvailable` at the collection, as `ReadOnlyRefusal` does for a client update. This check runs first, before a, so a read-only collection answers 409 to every action, never a 422 about the key.
   - d. Validate the array with `AggregateWriter.Validate` and run `Aggregates.Check`. The touched item's field and rule errors are reported at the input of the same field name (`quantity`). Its errors without a field and any other item's errors keep their `<collection>[<n>].<field>` path. Stored items cannot normally fail, but a newly declared key or a changed rule can make them fail.
4. the existing steps: `sets` (none here), stored calculations, rules, the handler, the write.

A merged sum that breaks the field's `max` is 422 at `quantity`. The `int` overflow guard of the sample's handlers is no longer needed: the field rules already refuse a value above `max`.

Fields that `fields:` leaves out are not validated as required in step 3d. They stay unset on a new item, and an existing item keeps its stored values. The handler must fill them. If it does not, the write-time validation of the plan fails as a handler fault (`ExtensionFailedException`), as for an invalid `SetChildren`.

## D6. What the handler sees (the plan's open question)

Options:
- **A. The action runs before the handler, and the handler sees the result.** A new item has `id` null and only the input fields, merged items have their new values, and a removed item is gone. The handler may replace the collection again with `SetChildren`, which wins (`AggregateWriter.Merge`).
- B. The handler runs first on the stored children, and the action is applied to its result. The handler would have to redo the edit to re-price a new line, which is the code this change removes.
- C. The handler sees both the stored and the proposed collection. This needs a new SDK member, and a handler can already query the stored root through handler data.

Chosen: A. It matches what an update handler already sees (the submitted items, add-handler-child-collections D6). It lets `EditOrder` shrink to re-pricing: a line with `id` null is new and takes the catalogue price, a line with an `id` keeps its snapshot. The `command-handlers` requirement "Handlers read child collections" changes accordingly. For a custom command with a collection action, the handler sees the proposed items of that collection.

When the handler does not replace the collection, the action's plan is written. When it does, the handler's plan is written and validated as any handler change.

## D7. Write, audit and events

The plan from D5 is written by `AggregateWriter.Write` after the root, in the same transaction. A command that changes no root field takes the existing path for "no root changes": children, child audit entries (`Created`, `Updated`, `Deleted`) and one `Command` audit entry. `emits` fire as for any command. An idempotent replay never reaches the action, so a replayed add adds nothing.

## D8. The sample

- **Cart:** `lines` gets `key: product`. `AddItem`, `ChangeItem` and `RemoveItem` become collection commands with `merge: { quantity: sum }` on add and change, and lose their declared input. The line editing and duplicate merging go away. `ChangeCart` stays, smaller, on `UpdateCart`, `AddItem` and `ChangeItem`. It keeps the two checks the model cannot express: a product whose quantity grows must be active (row filters do not apply to references), and an update may only change the lines. It reads the stored lines through `CartById`. `OpenCart` stays on `CreateCart` with the active-product check and the "omit order" check.
- **Order:** `lines` gets `key: product`. `AddOrderItem` (`fields: [quantity]`, merge), `ChangeOrderItem` (`fields: [quantity]`, merge) and `RemoveOrderItem` become collection commands with the `EditOrder` handler. `EditOrder` loses its find, merge and swap code. It takes the catalogue snapshot for lines with `id` null, keeps it for the others, refuses an empty order, checks expiry, re-prices and reserves again.
- **Order line quantity:** `OrderLine.quantity` takes the type `Quantity` (max 1,000,000), so the derived input of the order item commands keeps the limit their declared input had.
- **Measured** by group 7: `sales.app.yaml` and `Commerce.cs` before and after, recorded in the proposal.

## Layer rules

The application model gains two keys and no reference to the UI or infrastructure models. The action is a fixed edit by key, chosen from a closed list. Finding the item, merging and building the array run in C# in the platform. No loops or branching go to YAML. No new dependency.
