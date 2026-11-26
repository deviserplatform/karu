# Proposal: add-collection-commands

## Why

Handlers can now read and replace a root's child collections (add-handler-child-collections). But the most common collection edits are still C# with no business logic in them: add a line, change its quantity, swap its product, remove it. In the ecommerce sample:
- `ChangeCart` and the `Carts` helper find a cart line by product, add, change or remove it, merge duplicate products and rewrite the whole collection with `SetChildren`. That is about 60 lines for `AddItem`, `ChangeItem`, `RemoveItem` and the grid update.
- `EditOrder` repeats the same find, merge and swap logic for `AddOrderItem`, `ChangeOrderItem` and `RemoveOrderItem` before its real work: re-pricing the order and reserving stock again.
- Each command declares its inputs by hand (`product`, `quantity`, `newProduct`), copied from the child entity.

The model already knows the collection and its child fields. What it lacks is the item's identity within the collection (the product of a line) and the edit a command makes.

## What Changes

- **A collection key.** `children: { lines: { entity: CartLine, key: product } }` names the child field that identifies an item in its collection. Two live items of one root MUST NOT share a key. Every save path refuses a duplicate with 422 `duplicateKey`: data API create and update, handler collection changes and collection commands.
- **Collection commands.** A custom command declares `collection: { name: lines, action: add | change | remove }` and needs no handler.
  - `add` adds an item. With `merge: { quantity: sum }`, adding a key that is already there adds the quantities instead. Without `merge`, it is 422 `duplicateKey`.
  - `change` replaces the fields of the item with that key. The optional input `new<Key>` (for example `newProduct`) moves the item to another key. The old item is removed and a new one added, or merged into the item that already has that key when `merge` is declared.
  - `remove` removes the item with that key.
  - A key that is not in the collection is 422 `notFound` at the key input.
- **Derived input.** The command's input comes from the child entity: the key, then the other writable child fields (or only those listed in `fields:`), then `new<Key>` for `change`. A collection command does not declare `input`. The UI form, the API and scenarios use the derived input like any declared one.
- **Order of checks.** The action runs after availability, on the stored live children. The collection's `readonlyWhen` refuses it like a client update (409). The resulting collection is then checked like a submitted collection: field rules, child calculations and child rules. A command handler, if there is one, sees the collection with the action applied and may still replace it.
- **Model checks.** KARU337 checks the collection `key`. KARU338 checks the `collection` declaration of a command.
- **Docs and sample.**
  - The guide documents collection keys and collection commands.
  - In the ecommerce sample, `AddItem`, `ChangeItem` and `RemoveItem` become collection commands. The line editing and duplicate merging in `ChangeCart` and `EditOrder` go away. `EditOrder` keeps re-pricing and re-reservation. `ChangeCart` stays, smaller, with the active-product check and the "only lines change" check, because the model cannot express them.

Not in this change: a database index on collection keys, partial changes (keeping fields the request leaves out), merge operations other than `sum`, and per-line buttons in the collection grid.

## Behaviour changes in the ecommerce sample

Measured by group 7 (`../samples/ecommerce`, branch `feat/optimization-model-vocabulary`):

| File | Before | After |
| --- | --- | --- |
| `features/sales/sales.app.yaml` | 561 lines | 548 lines |
| `extensions/Ecommerce.Extensions/Commerce.cs` | 525 lines | 467 lines |
| of which the cart code (`Carts`, `OpenCart`, `ChangeCart`) | 65 lines | 39 lines |
| of which `EditOrder` | 48 lines | 17 lines |

The three cart and three order item commands lose their declared input. `Carts` no longer merges, limits or rewrites lines, and `ChangeCart` no longer edits them. `RemoveItem` has no handler. `EditOrder` keeps the expiry check, the empty-order refusal, the snapshot or catalogue price per line, the re-pricing and the re-reservation. `MaxLineQuantity` and the `int` overflow guards are gone.

Behaviour changes:
- A cart or order update that lists one product twice is 422 `duplicateKey` at `lines[1].product`. Before, the handler merged the two lines silently.
- Swapping the product of a cart or order line gives the new line a new id, and the line comes last. Before, the line kept its id and position.
- A product that is not in the cart or order is 422 `notFound` at `product`. Before, it was a handler error without a field.
- A quantity above 1,000,000 after a merge is 422 `max` at `quantity`. Before, it was a handler error without a field. To keep that limit on orders, `OrderLine.quantity` now has the type `Quantity` (min 1, max 1,000,000) instead of `Catalogue.Units` (min 1). The column does not change, and `migrations check` passes.
- `EditOrder` no longer checks the order status itself. The commands' `availableWhen` already refuses a paid order with 409.

The scenarios are unchanged. A cart has no unique field, so a scenario cannot name one in `on`; `tests/http_test.py` covers the cart commands, including the `duplicateKey` and `notFound` answers. `ui_test.cjs` needs no change.

## Decisions relied on

- ADR-0033 (new): collection keys and collection commands. Amends ADR-0023: a custom command may change a child collection without a handler.
- ADR-0009 and add-children-and-value-objects D5/D6: aggregates, children saved in the root's transaction, replace semantics.
- add-handler-child-collections D4–D6: handler collection changes and what a handler sees.
- ADR-0023: commands, availability and the order of checks.

## Models touched

- Application model: `key` on a child collection; `collection` (with `name`, `action`, `merge`, `fields`) on custom commands.
- UI model: none. Collection commands appear as ordinary record actions with their derived input.
- Infrastructure model: none.
