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
* Checks that must hold before anyone is asked to approve (credit limit, stock) are rules on the command that enters the trigger state.

### Consequences

* Good, because approval flows are readable YAML with no logic: steps, roles, one condition and one duration
* Good, because every decision is a stored row with approver, comment and time, and appears in the audit trail
* Good, because the model matches a familiar pattern, so it is easy to explain to BAs
* Good, because anything beyond roles is one named C# contract, not a new language
* Bad, because the platform owns a new table, a new page, a new engine and a new permission token `System`
* Bad, because it covers sequential steps with one rule each; parallel groups inside a step, delegation and reassignment wait for a real case
* Bad, because the on-approved command runs without a user, so its failure needs handling (see open points)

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
* Open points, not decided here (pilot-model README questions 15 to 20):
  * `karu_approval` links to the record by entity name plus id, with no real foreign key, because Karu has no polymorphic references. Is that acceptable, or does each approval definition get its own table?
  * If `ApproveOrder` fails when the platform runs it, the approvals are done but the record stays in the trigger state. Proposal: retry, then mark the approval "completion failed" and show it on an admin page.
  * Notifications: how approvers learn they have work (a `Notifier` port, or in-app only for the MVP).
  * Delegation and reassignment (left out of the MVP) and what escalation does (reassign, or add the escalation role as approver).
  * The `$comment` token joins the small set of fixed tokens in ADR-0023's open point.
