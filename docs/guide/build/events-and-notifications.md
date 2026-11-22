# Events, notifications and the audit trail

When something happens to a record, other parts of the application often need to react: write a history record,
update a related record, or tell a person. Karu offers three tools for this. **Domain events** are fired by commands
and handled by C# **subscribers** in the same transaction. **Notifications** tell users in the web UI when an event
fires or an approval needs them. The **audit trail** records every change automatically, without any YAML.

## Domain events

Declare an event under `events:` with the fields it carries, and list it in the `emits` of the commands that fire
it. This is the sample's price change:

```yaml
events:
  ProductRepriced: { fields: { sku: string, price: decimal, percent: decimal } }

commands:
  RepriceProduct:
    on: Product
    availableWhen: { status: Active }
    input: { percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 } }
    handler: ApplyPriceChange
    emits: ProductRepriced
```

- Event fields take the types `string`, `int`, `decimal`, `bool`, `date` and `datetime`.
- Each field is filled by name: from the command's input of that name if there is one, otherwise from the entity field
  of that name, as the record was written. Above, `percent` comes from the input, `sku` and `price` from the product
  after the handler changed the price. For a delete, fields come from the record as it was before.
- The validator checks the match when the model loads. A field that is neither an input nor an entity field, a field
  of another type, a reference or a computed field that is not stored is KARU924. An enum field may fill a `string`
  event field.
- `emits` takes one event or a list, fired in list order after the command's write. A command can emit only events of
  its own feature (KARU923).
- An event fires only when a command that lists it runs and succeeds. The implicit create, update and delete never
  fire events. To fire an event on create, declare an explicit `kind: create` command with `emits` (see
  [Commands and states](commands-and-states.md#create-update-and-delete)).
- An event that no command emits is a warning (KARU927).

## Subscribers

A subscriber is C# code that reacts to an event. Declare an `eventHandler` contract naming the event, then subscribe
it:

```yaml
contracts:
  RecordPriceChange: { kind: eventHandler, event: ProductRepriced }

subscribers:
  - { on: ProductRepriced, handler: RecordPriceChange }
```

- `on` may name an event of another feature (`Catalogue.ProductRepriced`). The handler must be a contract of the
  subscribing feature (KARU925), and its `event` must be the event in `on` (KARU926). Each handler is subscribed once.
- Subscribers run in the transaction of the command that fired the event, one after another, before the response is
  sent (see [ADR 0028](../../adr/0028-same-transaction-event-subscribers.md)).
- A subscriber may create records or run custom commands of its own feature. These writes go through the normal
  checks (field rules, rules, handlers), without a role check. In the sample, `RecordPriceChange` creates a
  `PriceChange` record for each repricing.
- If a subscriber refuses, one of its writes is refused, or its code fails, the whole command is rolled back. The
  user gets 422 with code `subscriber` (or 500 `extensionFailed` for a code failure), and nothing is saved.
- Writes by subscribers may emit further events. Events nested more than 5 levels deep fail the command.

The C# side is described in [Extensions](extensions.md). To call an outside system after a change, see
[Connectors and jobs](connectors-and-jobs.md).

## Notifications

A notification rule tells people when something happens. Declare it under `notifications:` in the feature file:

```yaml
notifications:
  ProductAwaitsApproval:
    trigger: { approval: ProductApproval, event: requested }
    to: { approvers: true }
    message: { key: catalogue.notifications.productAwaitsApproval, text: 'Product {sku} ({name}) awaits your approval' }

  ProductApprovalOverdue:
    trigger: { approval: ProductApproval, event: escalated }
    to: { approvers: true }
    message: { key: catalogue.notifications.productApprovalOverdue, text: 'Product {sku} ({name}) is overdue for approval' }
```

A rule has `trigger`, `to` and `message`, and optionally `renamedFrom` (its previous name, so old notifications keep
their rule after a rename).

### Triggers

| Trigger | Fires when |
| --- | --- |
| `{ event: <Event> }` | a command fires the domain event, after its subscribers ran. Use `Feature.Event` for another feature's event. |
| `{ approval: <Approval>, event: requested }` | a step of the approval becomes active. |
| `{ approval: <Approval>, event: decided }` | an approver approves or rejects. |
| `{ approval: <Approval>, event: escalated }` | an overdue step escalates. The approval must have a step with `escalate`. |
| `{ approval: <Approval>, event: completed }` | the run is approved or rejected, after its completion command ran. |

`requested`, `decided` and `escalated` take an optional `step:` to fire for one step only:

```yaml
    trigger: { approval: OrderApproval, event: decided, step: ManagerCheck }
```

Trigger mistakes, such as an unknown event or step, are KARU818.

### Recipients

`to` holds exactly one of:

| Recipient | Who | Allowed with |
| --- | --- | --- |
| `role: <Role>` | every user with the role | any trigger; needs declared roles, not `System` |
| `approvers: true` | the approvers of the step just activated, or for `escalated` the approvers the escalation added | `requested` and `escalated` |
| `requester: true` | the user who started the approval run | approval triggers |

Recipient mistakes are KARU819. Each recipient gets one notification per firing, the user who caused it included.
Recipients are found among users who have **signed in at least once**, using the roles stored at their latest
sign-in. A user who never signed in gets nothing, and a rule with no recipient is not an error.

### Messages

`message` has a translation `key` (such as `catalogue.notifications.productAwaitsApproval`) and the default `text`.
The text may hold `{field}` placeholders: `id`, a stored field of the record's entity, or a value-object part such as
`{billing.city}`. References and computed fields that are not stored cannot be placeholders, and a stray `{` or `}` is
an error (KARU820). For an event trigger, every entity whose commands emit the event must have the field.

The text is filled in once, when the notification is created, and never changes afterwards. Decimals keep their
scale, dates are written `yyyy-MM-dd` and enum values by name. Do not put a field in a message that the recipient
may not see.

Notifications are written in the same transaction as the change that caused them: if the change is refused,
no notification is created.

### What users see

When the model has at least one rule, the web UI shows a bell with the unread count and a **My notifications** page.
Each notification links to its record's detail page when the user may read it, and can be marked as read.

## Notification channels

Channels carry notifications to where people read them. Bind them in `infra/notifications.yaml`:

```yaml
channels:
  inApp: { adapter: InAppChannel }   # bell and My notifications
  log:   { adapter: LogChannel }     # Development only: writes each notification to the runtime log
defaults: { channels: [inApp, log] }
```

- Without the file, the only channel is `inApp` with the `InAppChannel` adapter.
- Exactly one channel must bind `InAppChannel`, and it must be in `defaults` (KARU707). Every notification is sent
  through every default channel, in order. A rule cannot choose channels.
- `LogChannel` writes each notification to the runtime log. The runtime refuses to start with it outside
  Development, because the log would hold message texts.
- Other adapters are C# classes in your extension projects, named by class name (KARU928 when the class is missing).
  See [Extensions](extensions.md).

In-app delivery happens with the change. Other channels are sent after the change is committed, by a background
worker, so a slow or failing channel never delays or undoes the change. A failed send is retried after 30 seconds,
2 minutes, 10 minutes and 1 hour; after the fifth failed attempt the delivery is marked failed. A delivery can arrive
more than once, so an adapter should tolerate repeats. See [ADR 0027](../../adr/0027-notifications.md).

## Audit trail

The platform records every change in its audit tables, in the same transaction as the change. You write nothing in
YAML for it.

- Each create, update, delete and command writes one audit entry per record it writes, including commands that
  change nothing. Children saved with their parent and records written by subscribers get their own entries, linked
  to the entry that caused them.
- An entry holds the entity, record id, action (`Created`, `Updated`, `Deleted` or `Command`), the command name, who
  did it, the time and the model version.
- Who did it is `User` (with the signed-in user), `System` (approval completions, with the user whose decision
  triggered it; scheduled jobs, with no user) or `Unidentified` when nobody was signed in.
- For each changed field the entry lists the old and new value. A create lists the fields that have a value; a delete
  lists none.
- If the audit cannot be written, the change is rolled back.

The entries are in the platform tables `karu_audit_entry` and `karu_audit_change` of the application database.
Record values appear only in the change rows, so one record's personal data can later be blanked without leaving
traces elsewhere in the trail. The web UI has no audit screen.
