# Proposal: add-record-ownership

## Why

"A customer sees and changes only their own records" is the most common access rule in a shop, and the model has no word for it. In the ecommerce sample, ownership takes:
- four row-filter contracts and their classes (`OwnCustomer`, `OwnCart`, `OwnOrder`, `OwnPayment`), plus a shared `Commerce.Owned` helper;
- two handlers that only stamp and protect the owner field (`RegisterOwner`, `PreserveOwner`);
- owner checks repeated at the top of four more handlers (`ChangeCart`, `PlaceOrder`, `EditOrder`, `TakePayment`);
- "choose your own customer profile" checks in two handlers, because a reference may point at anyone's record.

Each piece is easy to forget, and forgetting one leaks or corrupts another customer's data. The rule itself is configuration: which field holds the owner, and which roles see everything.

## What Changes

- **`ownership:` on an aggregate or plain entity.**
  - `ownership: { field: owner, staff: [Support, Admin] }`: the record belongs to the user whose identity is in the declared string field `owner`. Callers with a `staff` role, and the platform (`System`), see every record.
  - `ownership: { via: order }`: the record belongs to whoever owns the record its reference `order` points at (one hop; the target declares `ownership: { field }`). It uses the target's staff roles.
- **Reads.** The platform ANDs the ownership condition into every read that a row filter narrows today: entity lists, `/api/list` pages, named queries whose source is the entity, lookups, totals and reads by id. An entity may also have a `rowFilter`; both apply.
- **Writes.**
  - Create stamps the owner field with the caller's identity: the subject, else the user name. A client that sends the field gets `readOnly`. A create without an identity is refused. Trusted platform code (a handler's `context.Data.Create`) may set the owner explicitly, for example to keep a customer's ownership when Support starts a replacement order.
  - The owner never changes: update bodies, handler changes and command `sets` cannot touch it.
  - Update, delete and commands on a record the caller does not own answer 404, as for a record a row filter hides.
  - A reference that a caller submits (a record field, a child row field or a command input) must point at a record the caller may see when its target is owned. Otherwise it is the usual `reference` error: "Customer 5 does not exist."
- **Model checks.** `field` must name a declared, writable string field (KARU332). `via` must name a reference to an entity with `ownership: { field }` (KARU333). Exactly one of `field` and `via`, `staff` only with `field`, no ownership on a child entity (KARU334). `staff` roles must be declared (KARU811). A command's `sets` may not target the owner field (KARU335). A sql query that reads an owned entity must say `unfiltered: true` (KARU822).
- **UI.** The owner field is read-only on detail pages and absent from create pages, like state and computed fields.
- **Docs and sample.** The guide's access section documents ownership. The ecommerce sample replaces its four ownership row filters, two owner handlers and the owner checks with `ownership:`.

The owner column keeps its declared name and type, so existing data needs no migration.

## Result in the ecommerce sample

| File | Before | After |
| --- | --- | --- |
| `sales.app.yaml` | 578 | 568 |
| `customers.app.yaml` | 64 | 37 |
| **All application files** | **930** | **893** |
| `Commerce.cs` | 576 | 539 |

Removed:
- C#: the row filters `OwnCustomer`, `OwnCart`, `OwnOrder` and `OwnPayment`, the handlers `RegisterOwner` and `PreserveOwner`, the helpers `Commerce.Owned` and `Commerce.Identity`, and eight owner and own-profile checks in `OpenOwnedCart` (now `OpenCart`), `ChangeCart`, `PlaceOrder`, `EditOrder` and `TakePayment`;
- YAML: their contracts and the explicit `RegisterCustomer` and `UpdateCustomer` commands.

`VisibleProducts` stays, because it filters by status, not by owner. The migration snapshot is unchanged.

The HTTP test changes in two ways. A customer update that sends `owner` now answers 422 `readOnly` instead of 409. Cart grid updates no longer send the owner. It now also checks that another customer gets 404 for an order and for `AddOrderItem` on it. The unit tests of the removed classes, and the handler-level "another customer cannot edit an order" test, are gone; the platform tests cover that behaviour.

## Decisions relied on

- ADR-0031 (new): record ownership in the application model. It amends ADR-0018: a declarative ownership filter beside the row-filter hook.
- ADR-0018: row filters are ANDed after every other condition and hide records on writes (404).
- ADR-0002: the ownership condition is an ordinary condition (`owner eq <identity>`, `order.owner eq <identity>`).
- ADR-0012 and ADR-0021: the caller's identity is the persisted subject (`dev:name`, `oidc:iss|sub`).
- Design principle 1 (configuration in YAML): ownership is a field name and a role list, with no branching.

## Models touched

- Application model: an `ownership` key on entities.
- UI model: none (UI metadata derives the read-only owner field). Infrastructure model: none.
