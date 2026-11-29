# Commands, states and access

Commands are the things users can do to a record. Every entity has create, update and delete without you writing
anything. You add your own commands for business actions such as "Publish product" or "Block customer", give an
entity a lifecycle with a state machine, attach business rules written in C#, and decide which roles may do what.
The server enforces all of it; the web UI only shows the buttons the server allows. For the reasoning behind this
design, see [ADR 0023](../../adr/0023-standard-commands-and-conditions.md).

## Create, update and delete

Every entity gets three standard commands for free:

- **create** adds a record. State fields start at their `default`.
- **update** changes a record's fields. It never changes a state field.
- **delete** is a soft delete: the record gets a `deletedAt` time and disappears from every list, query and lookup,
  but the row stays in the database. A record that live records still refer to cannot be deleted, and deleting an
  aggregate root deletes its children too. A unique value becomes free again once its record is deleted. See
  [ADR 0022](../../adr/0022-soft-delete.md).

Standard commands fire no events. To attach a handler, rules, events or a condition to one of them, declare it
explicitly with `kind`:

```yaml
commands:
  DeleteOrder:
    on: Order
    kind: delete
    availableWhen: { status: Draft }
```

An explicit standard command replaces the built-in one for that entity and still uses the entity's `create`,
`update` or `delete` permission; it has no permissions entry of its own. It may declare `handler`, `emits`,
`availableWhen` (not on `kind: create`) and `rules` (not on `kind: delete`). It cannot declare `transition`, `input`
or `sets`. Each entity has at most one command per kind.

## State machines

A state machine gives an entity a lifecycle. It names an enum field and lists, for each state, the states it may
move to. The field must declare a `default`, the state of a new record:

```yaml
entities:
  Product:
    fields:
      status: { type: enum, required: true, values: [Draft, Active, Discontinued], default: Draft }

stateMachines:
  Product.status:
    Draft:  [Active]
    Active: [Discontinued]
```

Every move needs at least one command that makes it, declared with `transition`:

```yaml
commands:
  PublishProduct:
    on: Product
    transition: { from: Draft, to: Active }
  DiscontinueProduct:
    on: Product
    transition: { from: Active, to: Discontinued }
```

The validator checks both directions: a transition that is not an allowed move is an error, and so is an allowed
move that no command makes. `from` may be a list, for example `transition: { from: [Draft, Submitted], to: Cancelled }`.

A state field is read-only to create and update. A client that sends it gets a `readOnly` error. It changes only
through commands. The detail page draws the states as a progress bar.

If an entity has more than one state machine, every command with a transition adds `field:` to say which one:

```yaml
  MarkPaid:
    on: Order
    field: payment
    transition: { from: Open, to: Paid }
```

## Custom commands

A custom command runs on one record. It names its entity with `on` and does at least one of these things: a
`transition`, `sets`, a `handler`, a `collection` edit, or (for standard commands) `kind`. A command with only `rules`
or `emits` does nothing and is an error.

| Key | Meaning |
| --- | --- |
| `on` | The entity the command runs on: `Product`, or `Feature.Entity`. |
| `transition` | `{ from, to }`: the state move it makes. |
| `field` | The state field of the transition, when the entity has several state machines. |
| `availableWhen` | A condition on the record; the command is available only while it holds. |
| `input` | Fields the user fills in when running the command, declared like entity fields. |
| `sets` | Entity fields the command sets: `$input.<name>`, `$now` or `$user`. |
| `rules` | Rule contracts checked when the command runs, after the entity's rules. |
| `handler` | A command handler contract (C#) that may change the record. |
| `collection` | Adds, changes or removes one item of a child collection. See [Collection commands](#collection-commands). |
| `emits` | An event, or a list of events, fired after the write. See [Events and notifications](events-and-notifications.md). |
| `kind` | `create`, `update` or `delete`: replaces a standard command (see above). |

This sample command asks for a reason and stores it:

```yaml
commands:
  BlockCustomer:
    on: Customer
    transition: { from: Active, to: Blocked }
    input: { reason: { type: string, required: true, max: 200 } }
    sets:  { blockReason: $input.reason }
```

`sets` values:

| Token | Sets | Allowed on |
| --- | --- | --- |
| `$input.<name>` | the value of a declared input of the same type | any field of that type; the input's `max` must not exceed the field's (KARU809) |
| `$now` | the current time | `date` and `datetime` fields |
| `$user` | the name of the user running the command | `string` fields, and only when `app.yaml` declares roles |

`sets` cannot set a state field (use `transition`) or a computed field. In the web UI a command with `input` opens a
dialog built from its input fields.

`availableWhen` hides and refuses the command while its condition is false. This sample command exists only for
business customers:

```yaml
  VerifyTaxNumber:
    on: Customer
    availableWhen: { segment: Business }
    handler: CheckTaxNumber
```

The condition syntax is described in [Writing conditions](entities-and-fields.md#writing-conditions). It may use the
entity's fields and paths through references, but not query parameters.

When a command runs, the platform checks its input and its availability (the record's state and `availableWhen`),
applies `sets` and the transition, runs the rules and finally the handler. Everything happens in one transaction: if
any step refuses, nothing is written. A wrong state or a false `availableWhen` answers 409 `notAvailable`; invalid
input answers 422 with an error on each input field.

## Collection commands

Most edits of an aggregate's collection are the same few steps: add a line, change its quantity, swap its product,
remove it. A collection command does them without C#. The collection must declare a
[`key`](entities-and-fields.md#children-aggregates), which the command uses to find the item:

```yaml
entities:
  Cart:
    aggregate: true
    fields:
      status: { type: enum, required: true, values: [Open, CheckedOut], default: Open }
    children:
      lines: { entity: CartLine, key: product, readonlyWhen: { status: CheckedOut } }
  CartLine:
    fields:
      product: Catalogue.Product
      quantity: { type: int, required: true, min: 1, max: 1000 }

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

The three actions:

| Action | Input | What it does |
| --- | --- | --- |
| `add` | the key, then the other fields | Adds an item. When an item with that key is there, `merge` adds the listed fields to it (one line for P1 with quantity 5 instead of two lines). Without `merge` it is 422 `duplicateKey` at the key input. |
| `change` | the key, the other fields, then `new<Key>` | Replaces the fields of the item with that key; the item keeps its id. `new<Key>` (here `newProduct`, optional) moves the item to another key: the old item is deleted and a new one added, or, with `merge`, the fields are added to the item that already has that key. |
| `remove` | the key only | Deletes the item with that key. |

A key that is not in the collection answers 422 `notFound` at the key input, for `change` and `remove`.

**Input.** A collection command does not declare `input`. Its input comes from the child entity: the key, then the
other fields the user can set (not computed, not the owner field, not value fields), in the child's order, with their
types, constraints, requiredness and labels. `change` adds the optional `new<Key>` input, labelled "New <key label>".
The web UI dialog, the API and scenarios use this input like declared input.

**Options.**
- `merge: { quantity: sum }` lists `int` or `decimal` fields that are summed into an existing item. Only `add` and
  `change` merge. A sum above the field's `max` is 422 at `quantity`.
- `fields: [quantity]` limits the input to the listed fields (the key is always taken). A required field the command
  does not take stays unset on a new item, and an existing item keeps its stored value. The command's handler must then
  fill it (see [Extensions: Child collections in handlers](extensions.md#child-collections-in-handlers)).
- Snapshot fields are never input: the platform copies them when the item is added, or when a `change` moves it to a
  new key ([Snapshots](entities-and-fields.md#snapshots)). A required snapshot needs no `fields` entry and no handler.

**Order of checks.** The command checks its input and availability as usual. Then the collection's `readonlyWhen`
answers 409 `notAvailable` at `lines` while it holds. The action runs on the stored items, and the resulting collection
is checked like a submitted one: field rules, the key, child calculations and child rules. An error of the item the
command added or changed is reported at the input of the same name (`quantity`). Then come the entity's rules, the
handler and the write. The items are written with the record in one transaction, with a child audit entry for each
item and one `Command` entry for the record. `emits` fire as for any command.

A collection command may also have `handler`, `rules`, `emits`, `roles` and `availableWhen`. Each of these is an error
(KARU338):
- `kind` (a collection command is a custom command), a collection the entity does not have, or one without a `key`;
- `input`, `sets`, `transition` or `idempotent` next to `collection`;
- `merge` or `fields` on `remove`; a `merge` field that is not an `int` or `decimal` field the command takes, or the key;
- `fields` naming the key, an unknown, computed, value or snapshot field;
- a required child field without a default that the command does not take, when it has no handler to fill it (a
  snapshot does not count: the platform fills it);
- a child field named `new<Key>`, which would clash with the derived input.

## Idempotent commands

A client that loses the answer to a command sends it again. For a checkout or a payment, a second run would create a
second order or charge twice. Make such a command idempotent: give it a request key input and name it in
`idempotent`.

```yaml
commands:
  Checkout:
    on: Cart
    handler: PlaceOrder
    idempotent: requestKey
    input:
      requestKey: { type: string, max: 128, required: true }
    availableWhen: { status: Open }
```

The client sends a new key for each new request and the same key when it retries. The platform then does this:

- **First run.** The command runs as usual. When it succeeds, the platform stores the key, the record, the caller
  and a fingerprint of the other inputs, in the same transaction.
- **Retry.** The same key on the same record, from the same user with the same other inputs, answers like a success
  with the record as it is now. Nothing runs again: no handler, no write, no audit entry and no event. The check
  comes before `availableWhen`, so the retried checkout succeeds although the cart is no longer Open.
- **Reused key.** The same key with other inputs, or from another user, is refused with 409 `requestKeyReused`.
- **Failure.** A run that fails stores nothing, so the client may retry with the same key.

A key belongs to one command on one record, so `checkout-1` on two carts are two requests. Handlers need no replay
logic of their own. They still receive the key in their input, for example to pass it on to a payment provider.

`idempotent` must name a required string input of a custom command (KARU336). Replays need the runtime's platform
tables, so they work in the runtime and in `karu test`. Prove a replay in a scenario with `count`; see
[Scenario tests](scenario-tests.md#expect-the-result).

## Read-only records

`readonlyWhen` on the entity stops updates of a record while the condition holds:

```yaml
  Product:
    fields:
      # ...
    readonlyWhen: { status: Discontinued }
```

A plain update of a discontinued product is refused with 409 `notAvailable`. Delete and the entity's commands are not
affected. For a single field, use the field's `readonlyWhen` (see
[Field conditions](entities-and-fields.md#field-conditions)).

## Business rules

A rule is a check written in C# that runs on the server for every save. Declare it as a contract of kind `rule`
whose `input` is the entity, then list it on the entity or on a command:

```yaml
entities:
  Product:
    fields:
      # ...
    rules: [PremiumNeedsWarranty]

contracts:
  PremiumNeedsWarranty: { kind: rule, input: Product }
```

- Entity rules run on create, on update and on every custom command of the entity. Command rules run after them,
  only for that command.
- Rules run after the field checks pass and after stored computed fields are calculated. If a field check fails, no
  rule runs.
- All rules run and their errors are collected. Each error is reported on the field it concerns, with code `rule`, for
  example "Premium products need at least 12 warranty months." on `warrantyMonths`.
- A rule listed on the wrong entity, a calculation listed as a rule, a repeated rule or rules on a `kind: delete`
  command are KARU904 errors.

The C# side is described in [Extensions](extensions.md).

## Command handlers

A handler is C# code that changes the record a command saves. Declare a `commandHandler` contract on the entity and
name it in the command's `handler`:

```yaml
contracts:
  ApplyPriceChange: { kind: commandHandler, input: Product }

commands:
  RepriceProduct:
    on: Product
    availableWhen: { status: Active }
    input: { percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 } }
    handler: ApplyPriceChange
    emits: ProductRepriced
```

The handler runs last, after the rules pass. It receives the record and the command's input and may accept, refuse
with errors (code `handler`), or return changes to the record's own fields. After a change, stored computed fields are
recalculated and the entity's rules run again. A handler cannot change the id, a state field or a computed field. A
handler on `kind: delete` may only accept or refuse. A `handler` that names something other than a command handler
for the command's entity is KARU921.

A handler may also call an outside service through a port; see [Connectors and jobs](connectors-and-jobs.md).

## Access control

Declaring `roles` in `app.yaml` turns access checks on:

```yaml
roles: [Sales, Warehouse, Support, Manager, Finance, Admin]
```

Then each feature says who may do what under `permissions`. An entity takes `read`, `create`, `update` and `delete`
role lists; a command takes one role list:

```yaml
permissions:
  Product:            { read: [Sales, Warehouse, Support, Manager, Admin, Finance], create: [Manager], update: [Manager], delete: [Admin] }
  Brand:              { read: [Sales, Manager], create: [Manager], update: [Manager], delete: [Admin] }
  DiscontinueProduct: [Manager]
  RepriceProduct:     [Manager]
  PublishProduct:     [System]
  BrandSummary:       [Manager]
```

- **Deny by default.** A missing entry or list allows no one. Sales is in Brand's `read` list but not in its
  `delete` list, so a Sales user cannot delete a brand. A command without an entry gets a warning (KARU812): no role
  may run it.
- **Roles must be declared** in `app.yaml`. An undeclared role is an error that lists the declared ones.
- **Queries.** A YAML query is read with the `read` list of its `from` entity and takes no entry of its own. A SQL
  query needs its own role list (see [Queries and reports](queries-and-reports.md)).
- **Lookups** need `read` on the target entity, so a user who may not read brands cannot pick one either.
- **`[System]`** marks a custom command that only the platform runs: approval completions and scheduled jobs. No user
  can run it, whatever their roles. `System` is written alone, never mixed with other roles, never in `app.yaml` and
  never on entity lists.
- **Explicit standard commands** (`kind: delete` and so on) use the entity's lists and take no entry.

Users and their roles come from `infra/identity.yaml`: development users for local work, and an OpenID Connect
provider for real sign-in. A model that declares roles must have this file. See [Identity](../host/identity.md).

A model without `roles` runs with access checks off: anyone may read and change everything except `[System]`
commands, and the runtime logs a warning at startup. Use this only for early prototypes.

The web UI follows the permissions: pages a user may not read are left out of the navigation, and each record shows
only the buttons that its state, `availableWhen` and the user's roles allow. Use `karu ui <folder> --user <name>` to
see the UI as one development user sees it (see [The UI](ui.md)).

## Owned records

Often a user should see and change only their own records: a customer's profile, carts and orders. Declare that with
`ownership` on the entity, instead of writing a row filter and handlers:

```yaml
entities:
  Customer:
    fields:
      owner: { type: string, max: 300, unique: true }
      name: string
    ownership: { field: owner, staff: [Support, Admin] }
  PaymentAttempt:
    fields:
      order: Order
      amount: Money
    ownership: { via: order }
```

- **`field`** names a string field of the entity that holds the owner. The platform fills it when a record is created,
  with the signed-in user's identity: their subject (`dev:ann`, `oidc:<issuer>|<sub>`), or their user name when there is
  no subject. Declare the field yourself, so its length and uniqueness are yours. `unique: true` gives each user at most
  one record, such as one customer profile.
- **`staff`** lists the roles that see and change every record, for example support agents. The platform's own work
  (scheduled jobs, approval completions, subscribers and handler data) always sees every record.
- **`via`** names a reference field: the record belongs to whoever owns the record it points at. A payment attempt
  belongs to the owner of its order. The referenced entity must have `ownership` with `field`. It cannot itself be owned
  `via` another entity.

What the platform does for an owned entity:

- **Reads.** Lists, list pages, named queries, lookups, totals and reads by id return only the caller's records. A
  caller who is not signed in sees none. The ownership is added like a row filter, and an entity may have both.
- **Writes.** Updates, deletes and commands on someone else's record answer 404, as if it did not exist. A request that
  sends the owner field gets `readOnly` ("Owner is set from the signed-in user and cannot be sent."). The owner never
  changes after create: a handler that changes it fails the request, and `sets` cannot target it (KARU335).
- **References.** When a user submits a reference to an owned entity, it must be one of their records. This applies to
  a record's fields, its child rows and command inputs. A cart's `customer` can only be the user's own profile. Another
  user's record gives the usual error: "Customer 7 does not exist."
- **Handlers.** A handler's `context.Data.Create` may set the owner field, for example to give a replacement order the
  original customer's ownership when a support agent starts it. Without it, the new record belongs to the user who
  made the request. References that handlers write are not checked.
- **UI.** The owner field is read-only on detail pages and does not appear on create pages.

The checks: `field` must be a declared string field that is not computed and has no `default`, `readonlyWhen` or
`requiredWhen` (KARU332). `via` must be a reference to an entity owned by `field` (KARU333). An ownership has
exactly one of `field` and `via`, `staff` only with `field`, and child entities have none (KARU334). Staff roles must
be declared in `app.yaml` (KARU811).

## Row filters

Permissions decide whether a role may read an entity at all. A row filter decides which records a user sees. Most
row filters are plain conditions, and you write them in YAML. Only a filter that needs code is a C# contract.

### A row filter in YAML

`rowFilter` takes a `where` condition and an optional `staff` list. This hides every product that is not active from
everyone except the catalogue, warehouse and support staff and admins:

```yaml
entities:
  Product:
    fields:
      status: { type: enum, values: [Draft, Active, Discontinued] }
      # ...
    rowFilter:
      where:
        status: Active
      staff: [CatalogueManager, Warehouse, Support, Admin]
```

- **`where`** is a condition on the entity's fields and reference paths (such as `brand.country`), written as in
  `availableWhen` (see [ADR 0002](../../adr/0002-structured-conditions.md)). A caller sees a record only while it
  holds.
- **`staff`** lists the roles that see every record. Leave it out when nobody is exempt.

`karu fmt` writes the filter in this block style, also when you write it on one line.

A filter takes no parameters. A condition cannot compare one field with another, and it cannot use the user's name.
Use a [contract](#a-row-filter-in-c) for those.

#### With ownership

An entity may have `rowFilter` and [`ownership`](#owned-records). A caller who is not exempt must pass both: the
filters are ANDed. Each has its own `staff` list, so a role that is staff for one is still filtered by the other.

The platform's own work (scheduled jobs, approval completions, subscribers and handler data) is never filtered by
either. This is the platform caller `System`. A user whose role claim is named `System` is not that caller and is
filtered like anyone else. Do not list `System` in `staff` (KARU909).

#### What it applies to

The platform adds the condition to every read of the entity: lists, list pages, named and report queries, lookups,
totals and reads by id. A view or a user filter cannot widen it. A hidden record answers 404 to a read, and also to
an update, a delete and a command, as if it did not exist; nothing is written. A role without permission for the
operation still gets 403 first.

Checks such as uniqueness and references see every record. A `sql` query is never filtered and must say
`unfiltered: true` when it reads an entity with a row filter or an ownership.

#### Checked at load

The model fails to load (KARU909) when:

- a `staff` role is not declared in `app.yaml`, or is `System`;
- the condition uses `{ param: ... }`;
- the condition names a field the entity does not have, or compares a field with a value it does not allow;
- the entity is a child entity. Its rows are reached through the parent.

A YAML filter needs no extension and no contract. An entity has either `rowFilter` in YAML or a contract name, not
both. For the reasons behind this, see [ADR 0037](../../adr/0037-row-filters-in-yaml.md).

### A row filter in C#

Write a contract when the filter needs code: it depends on the user's name beyond what `ownership` covers, or on data
the condition grammar cannot express, such as comparing two fields. The contract is of kind `rowFilter`, returns a
condition for the current user, and the entity names it:

```yaml
entities:
  Product:
    fields:
      # ...
    rowFilter: ProductsForRole

contracts:
  ProductsForRole: { kind: rowFilter, entity: Product }
```

In the backoffice sample, `ProductsForRole` hides draft products from Sales and returns no condition for Managers.
The platform adds the condition in the same places as above, and a hidden record answers 404 in the same way. The
contract receives the user's name and roles, and decides for itself who is exempt.

A row filter contract declares `entity` only (KARU901). The entity's `rowFilter` must name a row filter for that
entity (KARU909), and a row filter that no entity uses is KARU908.

For records that belong to one user, use [`ownership`](#owned-records) instead of either form.

## Test your commands

Write scenario tests for lifecycles, rules and permissions, and run them with `karu test`. See
[Scenario tests](scenario-tests.md).
