# collection-commands Specification

## Purpose
Collection keys and collection commands (ADR-0033): a child collection names the field that identifies its items, and a custom command adds, changes or removes one item by that key without a handler. The command's input is derived from the child entity, and its result is checked, written and audited like a submitted collection.

## Requirements

### Requirement: Collection key declaration
A child collection MAY declare `key: <field>` in its long form. The key MUST name a required, non-computed field of the child entity, other than the owner field, of type `ref`, `string`, `int`, `enum` or `date` (KARU337).

#### Scenario: Cart lines keyed by product
- **GIVEN** `children: { lines: { entity: CartLine, key: product } }` and CartLine with the required reference `product`
- **WHEN** the model is loaded
- **THEN** loading succeeds and the collection `lines` has the key `product`

#### Scenario: A decimal key
- **GIVEN** `children: { lines: { entity: CartLine, key: price } }` and `price` a decimal field of CartLine
- **WHEN** the model is loaded
- **THEN** loading fails with KARU337 at `price` in `key`, naming the allowed types

### Requirement: Collection command declaration
A custom command on an aggregate root MAY declare `collection: { name, action }` with `action` one of `add`, `change` or `remove`. The collection MUST be one of the root's collections and MUST declare a `key`. A collection command MUST NOT declare `input`, `sets`, `transition` or `idempotent`, and needs no handler (KARU338).

#### Scenario: Add without a handler
- **GIVEN** `AddItem: { on: Cart, collection: { name: lines, action: add } }` and `lines` keyed by `product`
- **WHEN** the model is loaded
- **THEN** loading succeeds and AddItem is a custom command with the collection action `add` on `lines`

#### Scenario: A collection without a key
- **GIVEN** the same command and `lines: CartLine` without a key
- **WHEN** the model is loaded
- **THEN** loading fails with KARU338 at `lines` in `collection`, saying the collection must declare a key

#### Scenario: Declared input on a collection command
- **GIVEN** AddItem with `collection: { name: lines, action: add }` and `input: { note: string }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU338 at `input`, saying a collection command takes its input from the child entity

### Requirement: Merge and fields options
`merge` MAY map `int` or `decimal` writable child fields other than the key to `sum`, on `add` and `change` only. `fields` MAY list the writable child fields, other than the key, that the command takes, on `add` and `change` only. Without a handler, `fields` MUST include every required child field that has no `default` and is not a snapshot (KARU338).

#### Scenario: Merge on remove
- **GIVEN** `RemoveItem` with `collection: { name: lines, action: remove, merge: { quantity: sum } }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU338 at `merge`, saying only add and change merge

#### Scenario: Fields that leave a required field unfilled
- **GIVEN** `AddOrderItem` with `collection: { name: lines, action: add, fields: [quantity] }`, no handler, and OrderLine with the required field `sku`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU338 at `fields`, saying `sku` is required and no handler fills it

#### Scenario: A required snapshot is filled by the platform
- **GIVEN** `AddOrderItem` with `collection: { name: lines, action: add, fields: [quantity] }`, no handler, and OrderLine whose only other required field is `sku: { snapshot: product.sku }`
- **WHEN** the model is loaded
- **THEN** loading succeeds

### Requirement: Derived input
A collection command's input SHALL be derived from the child entity: the key, then the other writable child fields or those in `fields`, in child declaration order, with their constraints, requiredness and labels. A `change` command SHALL also take the optional input `new<Key>` of the key's type. A `remove` command SHALL take the key only.

#### Scenario: Change item input
- **GIVEN** CartLine with `product` (key) and `quantity: Quantity`, and `ChangeItem` with the action `change`
- **WHEN** the UI metadata of a cart is requested
- **THEN** the ChangeItem action has the inputs `product` (required), `quantity` (required, minimum 1) and `newProduct` (optional reference to `Catalogue.Product`)

### Requirement: Add an item
An `add` command SHALL add a child with the input values after availability. When an item with that key exists, it MUST add the `merge` fields of the input to that item, or answer 422 `duplicateKey` at the key input when the command declares no `merge`.

#### Scenario: Add a new product
- **GIVEN** an open cart with a line for product P1, quantity 2
- **WHEN** the owner runs AddItem with product P2 and quantity 1
- **THEN** the answer is 200 and the cart has the lines P1 × 2 and P2 × 1

#### Scenario: Add a product that is there
- **GIVEN** the same cart and AddItem declaring `merge: { quantity: sum }`
- **WHEN** the owner runs AddItem with product P1 and quantity 3
- **THEN** the cart has one line for P1, with quantity 5 and the same id as before

#### Scenario: A sum over the maximum
- **GIVEN** a line for P1 with quantity 999999 and `quantity` at most 1000000
- **WHEN** the owner runs AddItem with product P1 and quantity 2
- **THEN** the answer is 422 at `quantity` with the code `max`, and the line is unchanged

### Requirement: Change an item
A `change` command SHALL replace the input fields of the item with the key input. With `new<Key>` set to another key, it MUST remove that item and add one with the new key, or add the `merge` fields to the item that has the new key. A key that is not in the collection MUST be 422 `notFound` at the key input.

#### Scenario: Change a quantity
- **GIVEN** an open cart with a line for P1, quantity 2
- **WHEN** the owner runs ChangeItem with product P1 and quantity 7
- **THEN** the line for P1 has quantity 7 and keeps its id

#### Scenario: Swap to a product that is there
- **GIVEN** a cart with P1 × 2 and P2 × 1, and ChangeItem declaring `merge: { quantity: sum }`
- **WHEN** the owner runs ChangeItem with product P1, quantity 2 and newProduct P2
- **THEN** the cart has one line, P2 × 3, and the line for P1 is soft-deleted

#### Scenario: A product that is not in the cart
- **GIVEN** a cart without a line for P3
- **WHEN** the owner runs ChangeItem with product P3 and quantity 1
- **THEN** the answer is 422 `notFound` at `product`, and nothing is written

### Requirement: Remove an item
A `remove` command SHALL soft-delete the item with the key input. A key that is not in the collection MUST be 422 `notFound` at the key input.

#### Scenario: Remove a line
- **GIVEN** a cart with P1 × 2 and P2 × 1
- **WHEN** the owner runs RemoveItem with product P2
- **THEN** the cart has the line P1 × 2, and an audit entry records the line as Deleted

### Requirement: Collection actions follow the collection rules
A collection action SHALL run after availability. While the collection's `readonlyWhen` holds on the stored root, it MUST answer 409 `notAvailable` at the collection. Its result SHALL be validated, calculated and checked by child rules as a submitted collection, and written with the root in one transaction. Errors of the touched item MUST be reported at the input of the same name.

#### Scenario: Lines of a checked-out cart
- **GIVEN** a cart whose `lines` are read-only while it is CheckedOut, AddItem without `availableWhen`, and the cart CheckedOut
- **WHEN** the owner runs AddItem
- **THEN** the answer is 409 `notAvailable` at `lines`

#### Scenario: A child rule refuses the item
- **GIVEN** a CartLine rule that refuses a quantity above 10, at `quantity`
- **WHEN** the owner runs AddItem with quantity 11
- **THEN** the answer is 422 with a rule error at `quantity`, and nothing is written

### Requirement: Handlers see the proposed collection
A handler of a collection command SHALL receive the collection with the action applied: a new item with id null, a merged or changed item with its new values, and no removed item. A collection the handler replaces MUST win over the action's result.

#### Scenario: Re-price after adding a line
- **GIVEN** an order with a line for P1 and the command AddOrderItem with the action `add`, `fields: [quantity]` and a handler
- **WHEN** the owner runs AddOrderItem with product P2 and quantity 1
- **THEN** the handler sees the line for P1 with its id and a line for P2 with id null and quantity 1, and the lines it returns with `SetChildren` are written
