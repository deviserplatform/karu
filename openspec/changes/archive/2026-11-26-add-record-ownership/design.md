# Design: add-record-ownership

## Context

Row filters (ADR-0018, change add-conditions-audit-row-filter) already give one place where reads are narrowed: `RowFilterSource.For(entity, caller)` returns a condition that every compiled read ANDs last (`QueryResolver.Live`), and `RecordService.Hidden` turns a hidden record into 404 before an update, delete or command. Ownership is a fixed kind of row filter, so it plugs into the same place instead of adding a second read path.

## D1. The model form

```yaml
entities:
  Customer:
    fields:
      owner: { type: string, max: 300, unique: true }
    ownership: { field: owner, staff: [Support, Admin] }
  PaymentAttempt:
    fields:
      order: Order
    ownership: { via: order }
```

- `field` names a declared field of the entity. The author declares the field, so its name, its length and its `unique` stay in the model, and the column is unchanged for existing data. It must be a `string` field that is not computed, has no `default`, `readonlyWhen` or `requiredWhen`, and is not a state field (KARU332).
- `via` names a declared reference field whose target declares `ownership: { field }` (KARU333). There is one hop only: a chain of `via` entities is rejected, because each hop is a join in every read.
- Exactly one of `field` and `via`. `staff` is allowed only with `field`, because a `via` entity uses its target's roles. A child entity takes no ownership: its rows are reached through its root (KARU334).
- `staff` lists declared roles (KARU811); `System` is not listed, because the platform always sees every record (KARU813).
- The keyword is `ownership`, not `ownedBy`: the metamodel already calls a child entity's root reference its owner field (`EntityDef.OwnerField`).

## D2. The identity

The owner value is `Caller.Subject ?? Caller.Name`, the value handlers already see as `context.User`. For a signed-in user the subject is `dev:<name>` or `oidc:<issuer>|<sub>`, which is stable when display names collide.

## D3. Reads

`RowFilterSource.For` builds the ownership condition before invoking any row-filter contract:
- a caller with a `staff` role, or with the `System` role (the job caller), gets none;
- a caller with an identity gets `<path> eq <identity>`, where the path is `field`, or `via.<target field>`;
- a caller without an identity (anonymous, `Caller.Unrestricted`) gets `id isNull`, which matches nothing. Contract row filters also filter `Caller.Unrestricted`, so this is consistent.

When the entity also has a `rowFilter`, the result is `All(ownership, contract)`. Every caller of `For` (lists, named queries, lookups, read by id, `Hidden`) therefore gets ownership with no other change. Handler and job data access stays unfiltered, as it is for row filters.

## D4. Create and the owner field

The builder marks the owner field `ReadOnly`, so `FieldRules` reports `readOnly` when a body sends it ("Owner is set from the signed-in user."), never requires it, and never writes it on update. `SavePipeline.Create` then adds the owner value:
- in a trusted scope (`PlatformOrigin` set: a handler's nested create, a subscriber, a completion), a value in the body is taken and checked with the field's rules, so `PlaceOrder` and `StartReplacement` can copy the cart's or the original order's owner;
- otherwise the caller's identity is stamped. With no identity the create is Invalid: `{ field: owner, code: required, "Sign in to create a Customer." }`.

A handler may not change the owner field (the change check refuses it like a state field). A command's `sets` may not target it (KARU335). So the owner is set once, at create.

## D5. References to owned records

When a caller submits a reference to a record of an owned entity, the reference must point at a record the caller may see under D3. This applies to root fields on create and update, to child-row fields, and to command inputs. A miss is the usual `reference` error ("Customer 5 does not exist."), so a caller cannot probe for other users' records. References written by trusted code (handlers, subscribers, completions, jobs) are not checked. Contract row filters still do not apply to reference checks, as the row-filters spec says; only ownership does.

This removes the "choose your own customer profile" checks: a cart's `customer` can only be the caller's own profile.

## D6. UI

`EffectiveUi` treats the owner field like a state field: read-only on the detail page, left out of create sections. The web client never sends read-only fields.

## D7. What is not in this change

- `HandlerContext.Roles`. No handler left in the sample needs it, so it is deferred to the change that first does.
- Ownership chains (`via` through a `via` entity) and owner transfer. Transfer would need a command that changes the owner field and an audit decision, so it waits for a use case.
- Contract row filters on reference checks (for example "only Active products"); change add-reference-snapshots covers that with `refWhen`.

## D8. Testing

- Model tests: each new code at its key, a valid fixture's metamodel (`Ownership`, read-only owner field), and KARU822 for a sql query over an owned entity.
- Data tests on SQLite, and on PostgreSQL when `KARU_TEST_POSTGRES` is set:
  - two users each see only their own records in lists, queries, lookups and totals, and get 404 for the other's record by id;
  - staff see all; `via` filters through the reference;
  - create stamps the identity and refuses a sent owner;
  - update cannot change the owner;
  - a reference to another user's owned record is a `reference` error; a trusted nested create may set the owner.
- UI tests: the owner field on the detail and create pages.
- The ecommerce sample: scenarios, extension tests and the HTTP test still pass after the C# is removed.
