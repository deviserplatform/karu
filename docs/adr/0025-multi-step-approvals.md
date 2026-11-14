---
status: accepted
date: 2026-10-29
decision-makers: Karthick
---

# Multi-step approvals as platform records declared in the application model

## Context and Problem Statement

The MVP includes workflows (design plan, application model scope). State machines and commands cover single-person decisions, but the pilot needs approvals with several steps: an order always needs a manager, and an order of 5,000.00 or more also needs finance; a return above 500.00 needs finance too. Approvers act in turn, can reject with a comment, and may need to be reminded or escalated. How are these modelled without putting logic in YAML?

## Decision Drivers

* Design principle 1: configuration in YAML, logic in code
* Approvers see "what is waiting for me" and decide with a comment
* Every decision is traceable (design principle 5)
* Familiar model: ServiceNow stores one approval record per approver and step
* No new DSL and no visual flow designer

## Considered Options

* Approval definitions in the application model, stored as platform approval records
* Approval as extra states and commands in each state machine
* A visual flow or workflow DSL
* Approval logic written entirely in C# handlers

## Decision Outcome

Chosen option: "Approval definitions in the application model, stored as platform approval records".

```yaml
approvals:
  OrderApproval:
    on: Order
    trigger: { enters: Submitted }
    steps:
      - { name: Manager, approvers: { role: Manager }, rule: any }
      - { name: Finance, approvers: { role: Finance }, rule: any,
          when: { field: total, op: ge, value: '5000.00' },
          escalate: { after: P3D, to: { role: Admin } } }
    onApproved: ApproveOrder
    onRejected: { command: RejectOrder, input: { reason: $comment } }
```

* An approval is declared on an entity with a `trigger` (the record entering a state), ordered `steps`, `onApproved` and `onRejected`.
* A step names its approvers by role (`approvers: { role: X }`) or by a C# resolver contract of kind `approverResolver`. Its `rule` is `any`, `all` or `{ atLeast: n }`. An optional `when` takes an ADR-0002 condition; a step whose condition is false is skipped, and if every step is skipped the record is approved at once. An optional `escalate` uses an ISO 8601 duration and is carried out by a platform job (ADR-0013).
* When the record enters the trigger state, the platform creates one approval row per approver and step, one step at a time, in the platform table `karu_approval`.
* Approvers decide in a platform page "My approvals" and in an Approvals list on the record, with a comment.
* When the last step approves, the platform runs `onApproved` as the system. The first rejection ends the approval and runs `onRejected` with the approver's comment available as `$comment`. These commands carry the permission `[System]`, so no user can run them directly.
* Moving the record out of the trigger state (for example a cancel) cancels pending approvals.
* **Atomic completion.** The decision, the move to the next step or to completion, the `onApproved` or `onRejected` command (with its rules and handler), the audit entries and the notification rows are written in one database transaction. If any part fails, the whole transaction is rolled back: the approver sees the error and the approval stays pending, so a record is never left half-finished. Event subscribers run inside this transaction (ADR-0028); delivery to external notification channels runs after commit (ADR-0027). The escalation job uses one transaction per approval; a failure is logged and retried on the next run. An Admin can cancel an approval that cannot complete.
* **Storage.** Approvals use generic, normalised platform tables that fit any entity type and any approval definition: a registry of entity types and approval definitions, one request per run on one record, steps, and one assignment per approver and step. The record is referenced by definition and record id, with no database foreign key (the target table varies). Layout, keys and normalisation notes are in [../design/platform-tables.md](../design/platform-tables.md). A later workflow engine reuses the shared tables and registry pattern.
* **Notifications.** Approval events (`requested`, `decided`, `escalated`, `completed`) are triggers for the notification rules of ADR-0027.
* Checks that must hold before anyone is asked to approve (credit limit, stock) are rules on the command that enters the trigger state.

### Consequences

* Good, because approval flows are readable YAML with no logic: steps, roles, one condition and one duration
* Good, because every decision is a stored row with approver, comment and time, and appears in the audit trail
* Good, because the model matches a familiar pattern, so it is easy to explain to BAs
* Good, because anything beyond roles is one named C# contract, not a new language
* Bad, because the platform owns a new table, a new page, a new engine and a new permission token `System`
* Bad, because it covers sequential steps with one rule each; parallel groups inside a step, delegation and reassignment wait for a real case
* Bad, because the last approver can be blocked by a failing on-approved command and sees its error; an Admin can cancel the approval
* Bad, because the platform holds locks for the whole decision, which is short on SQLite and PostgreSQL but must stay short (no external calls inside the transaction)

## Pros and Cons of the Options

### Approval definitions in the application model, stored as platform approval records

* Good, because declarative and traceable
* Bad, because a new platform concept

### Approval as extra states and commands in each state machine

* Good, because it needs nothing new
* Bad, because "two managers must approve" or "finance only above 5,000" cannot be expressed, and every entity would repeat the pattern

### A visual flow or workflow DSL

* Good, because very flexible
* Bad, because it is a new language, which design principle 1 and ADR-0002 rule out

### Approval logic written entirely in C# handlers

* Good, because anything is possible
* Bad, because the common case becomes code, and BAs could not change a threshold without a developer

## More Information

* Source: pilot-model review on 2026-10-29, design plan decision D25, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 3 (it needs commands, state machines and extension contracts).
* Related: ADR-0002, ADR-0013 (Quartz runs the escalation job), ADR-0018 (audit trail), ADR-0023 (commands, `availableWhen`), ADR-0024 (My approvals page).
* The approval-record pattern follows ServiceNow's approval records, from general knowledge, not from their current documentation.
* Decided on 2026-10-29: the completion is one transaction that rolls back on failure; approvals use generic normalised tables; notifications are ADR-0027. These answered pilot-model README questions 15, 16 and 17.
* Open points, not decided here (pilot-model README questions 18 and 19):
  * Delegation and reassignment are left out of the MVP; approver resolution beyond roles is a C# contract of kind `approverResolver`.
  * What escalation does: reassign to the escalation role, or add that role as an extra approver (settled 2026-11-14, see the last amendment below).
  * The `$comment` token joins the small set of fixed tokens in ADR-0023's open point.
* Amended 2026-10-29: atomic completion, storage, notifications.
* Amended 2026-11-02 with change add-handlers-and-events: event subscribers now run inside the completion transaction, and a failing subscriber rolls the decision back like any other part ([ADR-0028](0028-same-transaction-event-subscribers.md)). Delivery to external notification channels stays after commit (ADR-0027).
* Amended 2026-11-08 with change add-approvals-ui: the renderer now has the platform page My approvals (`karu.MyApprovals`, its own `Approvals` navigation group) and an Approvals list on every detail page whose entity has an approval, both computed defaults with no UI YAML keyword (ADR-0007), with an approve/reject dialog taking an optional comment. Decision buttons appear only on the caller's own decidable assignments (`canDecide`, the same predicate as the pending list). Any signed-in user who may read the record sees its whole approval history: every run, step, approver, status and comment.
* Amended 2026-11-14 with change add-jobs-and-escalation: question 19 is settled and built. A step's `escalate: { after: P2D, to: { role: Admin } }` adds the escalation role's users as extra approvers (it does not reassign), once per step, when the step has been Active for the duration (`karu_approval_step.escalate_after`, `escalate_role`, `escalate_at`, `escalated_at`, snapshotted when the step activates). The platform job `karu.ApprovalEscalation` (ADR-0013) runs every minute; for each due step it adds one `Pending` assignment with source `Escalation` per signed-in user with the role who holds no assignment on the step yet (load check KARU821 makes sure the role may read the record), the `Escalated` audit entry and the `escalated` notifications, all in one transaction, so a failure leaves nothing half-done; a failing step is recorded in the job run as `Failed` and does not stop the others. When nobody can be added (no user with the role has signed in) the step stays due and is retried each minute. An approval by an escalation approver approves the step at once, whatever its rule (`any`, `all` or `atLeast`), and cancels the other pending assignments; a rejection ends the request as any first rejection does; the original approvers can still decide while the step is Active. Runs started by an older model commit than the running one are not escalated. My approvals and its navigation group are also shown to a step's escalation role. The sample escalates `ManagerReview` after two days to `Admin` (owner.dev). Still open: escalation that repeats or has several levels, a marker in the renderer that tells an escalation assignment from an original one, a `System` requester so a job command can start an approval, delegation and reassignment.
