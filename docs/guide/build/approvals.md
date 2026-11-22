# Approvals

An approval makes a record wait for people's decisions before it moves on. You declare it in the application model:
which entity, which state starts it, the ordered steps with their approvers, and the commands to run when it is
approved or rejected. The platform then creates the approval records, shows each approver their pending decisions,
and runs the outcome command in the same transaction as the last decision. For the reasoning behind this design, see
[ADR 0025](../../adr/0025-multi-step-approvals.md).

## Example

In the sample, a new product starts in `Draft` and needs a Manager's approval and then a Finance approval before it
is published:

```yaml
approvals:
  ProductApproval:
    on: Product
    trigger: { enters: Draft }
    steps:
      - name: ManagerReview
        approvers: { role: Manager }
        rule: any
        escalate: { after: P2D, to: { role: Admin } }
      - name: FinanceReview
        approvers: { role: Finance }
        rule: any
    onApproved: PublishProduct
    onRejected: { command: RejectPublication, input: { reason: $comment } }

commands:
  PublishProduct:
    on: Product
    transition: { from: Draft, to: Active }
  RejectPublication:
    on: Product
    input: { reason: { type: string, max: 2000 } }
    handler: RecordRejection

permissions:
  PublishProduct:    [System]
  RejectPublication: [System]
```

## What you need first

- The entity must belong to the same feature and have **exactly one** state machine (see
  [Commands and states](commands-and-states.md#state-machines)). `trigger.enters` names one of its states.
- The completion commands (`onApproved` and `onRejected`) must be custom commands on that entity whose permission is
  exactly `[System]`. Nobody can run them directly; only the approval does. This is what stops a Manager from
  publishing a product without going through the approval.
- Every role you name must be declared in `app.yaml`.

## Keys

| Key | Meaning |
| --- | --- |
| `on` | The entity the approval runs on. |
| `trigger.enters` | The state that starts an approval run. |
| `steps` | The ordered list of steps. At least one. |
| `onApproved` | The command run when the last step approves. A command name, or `{ command, input }`. |
| `onRejected` | The command run on the first rejection. A command name, or `{ command, input }`. |
| `renamedFrom` | The approval's previous name, so existing runs keep their history after a rename. |

Each step:

| Key | Meaning |
| --- | --- |
| `name` | PascalCase step name, unique within the approval. Required. |
| `approvers` | Who decides: `{ role: <Role> }` or `{ resolver: <Contract> }`. Required. |
| `rule` | How many approvals the step needs: `any` (one), `all` (every assigned approver) or `{ atLeast: <n> }`. Required. |
| `when` | Optional condition on the record. When it is false as the step is reached, the step is skipped. |
| `escalate` | Optional `{ after, to: { role } }`: who else is asked when the step waits too long. |

`input` on a completion binds the approver's comment to a string input of the command: `{ reason: $comment }`.
`$comment` is the only value you can bind, and every required input of the command must be bound. When the approver
leaves the comment empty, `$comment` is empty text. The completion command still checks its input as usual, which
is why the sample's `reason` input is optional.

A step that should apply only to some records uses `when`:

```yaml
      - name: ManagerCheck
        approvers: { role: Manager }
        rule: { atLeast: 2 }
        when: { field: total, op: gt, value: 1000 }
```

Approvers chosen by code use a resolver: a contract of kind `approverResolver` whose `input` is the entity, written
in C# (see [Extensions](extensions.md)):

```yaml
contracts:
  AccountManagers: { kind: approverResolver, input: Order }
```

```yaml
      - name: AccountCheck
        approvers: { resolver: AccountManagers }
        rule: any
```

There is no delegation or reassignment of a step.

## How a run works

1. **Start.** Creating a record whose default state is the trigger state, or moving a record into it from another
   state, starts a run in the same transaction. Updating a record that stays in the state does not start another run.
   Records that are already in the trigger state when you add an approval get no run.
2. **Assign.** The first step whose `when` holds becomes active. The platform assigns it to every user who holds the
   role, or to the users the resolver names. Only one step is active at a time.
3. **Decide.** Each approver approves or rejects, with an optional comment of up to 2000 characters.
4. **Next step.** When the step has enough approvals for its `rule`, the next step becomes active.
5. **Finish.** When the last step approves, the platform runs `onApproved` as System. The first rejection, in any
   step, ends the run and runs `onRejected` with the approver's comment.

The decision, the step changes, the completion command with its rules and handler, events, subscribers and the
audit trail are written together in one transaction. If the completion command refuses (for example a rule fails),
nothing is committed and the assignment stays pending, so the approver can try again once the problem is fixed.

**Cancel.** When a record leaves the trigger state by any other write (a cancel command, for example), or is deleted,
its pending run is cancelled without running either completion command. Decisions already made stay in the history.
In the sample, an Admin can delete a product whose approval is stuck.

## Who can approve

Approvers are looked up among users the platform knows: a user must have **signed in at least once**, and the roles
that count are the ones stored at the user's latest sign-in. If you change a user's roles in `infra/identity.yaml`,
that user must sign in again before the new roles count for approvals.

The assigned users are fixed when the step becomes active. A user who signs in for the first time later is not added
to a step that is already active. If a step would have no eligible approvers (or fewer than `atLeast` needs), the
write that reaches it is refused with 422 `approvalUnavailable` and nothing is saved. In the sample, sign in as
`manager.dev` and `finance.dev` once before creating products.

A user decides only their own assignments, and must still be allowed to read the record. They do not need
permission to run the `[System]` completion command.

## Escalation

`escalate` asks more people when a step waits too long:

```yaml
        escalate: { after: P2D, to: { role: Admin } }
```

- `after` is an ISO 8601 duration in days, hours and minutes only, at least one minute: `P2D`, `PT4H`, `P1DT12H`,
  `PT30M`. Years, months, weeks and seconds are not allowed.
- `to.role` must be a declared role, not `System`, not the step's own role, and (with access checks on) allowed to
  read the entity. Otherwise the model is refused with KARU821.
- A built-in job checks every minute. When a step is overdue, it adds every signed-in user with the escalation role
  who is not already assigned, once. If nobody holds that role yet, it tries again on the next run.
- One approval by an escalation approver approves the step at once, whatever its rule. A rejection ends the run as
  any rejection does. The original approvers can still decide.

To tell the escalation approvers, add a notification rule with the `escalated` event (see below).

## Where users decide

The web UI adds these screens on its own; there is nothing to declare:

- **My approvals**, a page in its own Approvals navigation group, lists the signed-in user's pending decisions with a
  link to each record and Approve and Reject buttons on every row.
- The **detail page** of an entity with an approval shows an Approvals list with every run, step, approver, status
  and comment, and Approve and Reject buttons for the user's own pending assignments.
- Deciding opens a dialog for the comment.

## Notify approvers

Approvals do not send messages by themselves. Add notification rules that trigger on the approval's events
`requested`, `decided`, `escalated` or `completed`:

```yaml
notifications:
  ProductAwaitsApproval:
    trigger: { approval: ProductApproval, event: requested }
    to: { approvers: true }
    message: { key: catalogue.notifications.productAwaitsApproval, text: 'Product {sku} ({name}) awaits your approval' }
```

See [Events and notifications](events-and-notifications.md#notifications).

## When the model changes

A run remembers the model version it started under. If you deploy a new model version while runs are pending, a
decision on an old run answers 409 `modelChanged` and the run stays pending: the platform does not finish old runs
with new logic. Cancel such a run by moving the record out of the trigger state or deleting it, then let it start
again.

## Test your approvals

Scenario tests can create records, sign users in and decide approvals, all in a private database. The sample's
`catalogue.scenarios.yaml` covers the manager and finance steps and the rejection path. See
[Scenario tests](scenario-tests.md).
