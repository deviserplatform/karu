# Proposal: add-reference-snapshot

Implementation order: change 5 of the vocabulary plan, after add-collection-commands (archived) and before add-command-cascades. Independent of add-yaml-row-filters.

## Why

An order line keeps the product's SKU, name, price and tax class as they were when it was ordered, so that later catalogue changes do not rewrite past orders. The model has no keyword for "copy this value from the referenced record", and none for "the referenced record must meet this condition". So the ecommerce sample does both in C#:

| Code | What it does | Where it is used |
| --- | --- | --- |
| `Orders.FromCatalogue` (8 lines) | reads the product and its category, checks `status == Active`, copies `sku`, `name`, `price` and the category's `taxClass` | `PlaceOrder`, and `EditOrder` for each new line |
| `Carts.Check` (11 lines) | refuses a cart line whose product is not `Active` | `OpenCart`, `ChangeCart` |
| `data:` lists | `Catalogue.ProductById` and `Catalogue.CategoryById` for these reads | `OpenCart`, `ChangeCart`, `PlaceOrder`, `EditOrder` |

Neither part has logic beyond a path and a condition. Because they live in handlers, each handler has to remember to call them. A product that is added through a save path without a handler is not checked.

## What Changes

- **Snapshots.** A field may be `{ snapshot: <path> }` instead of having a type:
  ```yaml
  OrderLine:
    fields:
      product: { ref: Catalogue.Product, refWhen: { status: Active } }
      sku: { snapshot: product.sku }
      name: { snapshot: product.name }
      unitPrice: { snapshot: product.price }
      taxClass: { snapshot: product.category.taxClass }
  ```
  - The path starts at a reference field of the same entity and may follow further references.
  - The field takes the type and constraints of the field at the end of the path, including a named type such as `Tax.TaxClass`. It is required when every step of the path is required.
  - The platform copies the value when the record or child item is created, or when its reference changes. This happens in the save transaction, before calculations, rules and the handler, so a handler sees the copied value.
  - After that the field is read-only: a body that sends it gets `readOnly`, and a handler that changes it without changing the reference fails.
  - Trusted platform code that sets the reference may supply the value. For example, a replacement order keeps the old prices.
- **Reference conditions.** A reference field may declare `refWhen: <condition>`:
  - The condition is ADR-0002, on the target's fields and reference paths, without parameters.
  - It is checked only when the reference is set or changed: on create, on an update that changes it, on a new or re-linked child item, on a collection command's added item, and on a handler's or trusted write.
  - A target that does not match is the error `reference` with the message "Product 4 is not available.".
- **Collection commands.** A required snapshot field counts as filled, so a collection command without a handler need not list it in `fields` (KARU338).
- **UI metadata and generator.**
  - A snapshot field is read-only on detail pages and left out of create pages, like the owner field.
  - Generated typed accessors use the source's type.
- **Sample** (`../samples/ecommerce`):
  - The four `OrderLine` fields become snapshots, and `CartLine.product` and `OrderLine.product` get `refWhen: { status: Active }`.
  - `Carts.Check` and its two `Catalogue.ProductById` entries go away.
  - `FromCatalogue` loses its status check and the `sku` and `name` copies. `EditOrder` uses `FromLine` for every line, so its `CategoryById` and `ProductById` entries go away.
  - `PlaceOrder` still reads the price and tax class, because it prices the order before the order exists.
  - The tax rate stays in C#, because it depends on the shipping country.
  - `samples/backoffice` stays unchanged, and fixture models under `tests/` test the new keywords.

### Behaviour changes (sample)

- A product that is discontinued while it is in a cart can still grow there (AddItem merges into the existing line, so the reference does not change). Checkout refuses it, because creating the order line sets the reference. Today the cart refuses the growth.
- The checkout refusal message becomes the platform's "Product 4 is not available.", reported as a handler error. Today it is "A product is no longer available.".
- `ReplaceOrder` on a paid order that holds a discontinued product is refused, because the replacement's lines set the reference again. Today it succeeds. This is the open question in design D9.

### Line counts (sample, measured after group 6)

| | Before | After |
| --- | --- | --- |
| Feature YAML (`features/*/*.app.yaml`) | 606 | 605 |
| of which `sales.app.yaml` | 391 | 390 |
| C# (`Commerce.cs`) | 467 | 455 |
| `Catalogue.ProductById` and `Catalogue.CategoryById` entries in `data:` lists | 6 | 2 (PlaceOrder) |

The YAML count barely drops because `karu fmt` writes a reference with `refWhen` in block style (four lines instead of
one); the four snapshot fields replace four typed fields one for one. The C# loses `Carts.Check`, the status check and
the `sku` and `name` reads of `FromCatalogue`, and the catalogue reads of `EditOrder`.

## Decisions relied on

- ADR-0034 (new): snapshots and reference conditions, when they apply, and trusted writes.
- ADR-0002: the condition grammar and its null semantics, unchanged.
- ADR-0015: references by name, liveness on write, unchanged.
- ADR-0030: named types, which a snapshot field inherits from its source.
- ADR-0031: read-only platform fields and the values trusted code may supply on create, reused.
- ADR-0033: collection commands, whose derived input already leaves out read-only child fields. KARU338 is amended.
- ADR-0011: the editor schemas are the validator's schemas. `field` gains `snapshot` and `refWhen`.

## Models touched

- Application model: `snapshot` on entity and child-entity fields, `refWhen` on reference fields.
- UI model: none (UI metadata derives read-only from the application model).
- Infrastructure model: none.
