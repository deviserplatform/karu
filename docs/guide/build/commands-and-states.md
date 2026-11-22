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
`transition`, `sets`, a `handler`, or (for standard commands) `kind`. A command with only `rules` or `emits` does
nothing and is an error.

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

## Row filters

Permissions decide whether a role may read an entity at all. A row filter decides which records a user sees. It is a
C# contract of kind `rowFilter` that returns a condition for the current user, and the entity names it:

```yaml
entities:
  Product:
    fields:
      # ...
    rowFilter: ProductsForRole

contracts:
  ProductsForRole: { kind: rowFilter, entity: Product }
```

In the sample, `ProductsForRole` hides draft products from Sales and returns no condition for Managers. The platform
adds the condition to every read of the entity: lists, list pages, named queries, lookups, totals and reads by id. A
view or a user filter cannot widen it. A hidden record answers 404 to reads, updates, deletes and commands, as if it
did not exist.

Platform work is not filtered: approval completions, subscriber writes and checks such as uniqueness and references
see every record. SQL queries are never filtered and must say `unfiltered: true` when they read an entity with a row
filter.

A row filter contract declares `entity` only (KARU901). The entity's `rowFilter` must name a row filter for that
entity (KARU909), and a row filter that no entity uses is KARU908.

## Test your commands

Write scenario tests for lifecycles, rules and permissions, and run them with `karu test`. See
[Scenario tests](scenario-tests.md).
