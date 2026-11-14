---
status: accepted
date: 2026-10-29
decision-makers: Karthick
---

# A generic notification mechanism with pluggable channels; in-app only for the MVP

## Context and Problem Statement

People need to be told when something needs them: an approver has a request waiting, an order was shipped, a return was refused. Teams will want that in different places: email, Teams, Slack, Discord or another messaging service. The MVP should not build every channel, but it must not hard-code one either. How are notifications modelled?

## Decision Drivers

* Many channels, added later without changing models or the platform core
* The MVP stays small: "just simple notification"
* Rules about who is told what are configuration (BAs), delivery is code (developers)
* A notification is part of a business change: it must not be lost or sent for work that rolled back
* Texts are localisation-ready (ADR-0018)
* Open-source only; no paid messaging services in the platform

## Considered Options

* A platform notification service with declared rules and pluggable channel adapters
* Notifications written as C# event handlers per case
* In-app notifications hard-coded, with no channel abstraction
* Email only

## Decision Outcome

Chosen option: "A platform notification service with declared rules and pluggable channel adapters".

**Rules (application model).** A feature declares what notifies whom:

```yaml
notifications:
  ApproverAsked:
    trigger: { approval: OrderApproval, event: requested }
    to: { approvers: true }
    message: { key: orders.notifications.approvalRequested, text: 'Order {number} ({total}) needs your approval' }
  OrderShipped:
    trigger: { event: OrderShipped }
    to: { role: Sales }
    message: { key: orders.notifications.shipped, text: 'Order {number} was shipped' }
```

* `trigger` is a domain event or an approval event (`requested`, `decided`, `escalated`, `completed`).
* `to` is `{ role: X }`, `{ approvers: true }` (the approvers waiting on the triggering approval) or `{ requester: true }`.
* `message` is a localisation-ready label (`{key, text}`, ADR-0018). `{field}` placeholders are plain substitution of the triggering record's fields: no expressions and no logic.
* An optional `channels: [...]` restricts the channels for one rule; otherwise the defaults in the infrastructure model apply.

**Channels (infrastructure model and C#).** The platform SDK defines one channel contract: send a notification (recipient, subject, body, link) and report success or failure. It is JSON-serialisable (ADR-0005), so a channel can later run out of process or in another language. `infra/notifications.yaml` lists the channels in use and binds each to an adapter, with its settings, and sets the default channels. Email, Teams, Slack, Discord and others are adapters added when needed.

**MVP scope.** The MVP delivers **in-app** notifications only: a bell with an unread count and a "My notifications" page. A **log** channel exists for development. The mechanism, the rules and the channel contract are complete from the start, so the first external adapter (email is the likely one) is an extension, not a platform change. *(Interpretation of "for MVP just simple notification"; confirm.)*

**Storage and delivery.** The platform writes a notification row and one delivery row per channel in the same transaction as the business change that triggered it (ADR-0025). Delivery to external channels runs after commit, with an attempt count and the last error, and retries on failure. A rolled-back change therefore produces no notification, and a committed one is never lost. Tables are in [../design/platform-tables.md](../design/platform-tables.md).

**Not in the MVP.** Per-user channel preferences, digests, quiet hours and read receipts from external channels.

### Consequences

* Good, because a new channel is an adapter plus a binding, with no model or platform change
* Good, because rules are readable configuration and delivery stays in code
* Good, because notifications follow the transaction: none for rolled-back work, none lost for committed work
* Good, because the same mechanism serves approvals, events and later jobs
* Bad, because the platform owns a new service, three tables and two pages
* Bad, because only in-app delivery exists at first, so people must open the app to see anything
* Bad, because placeholders are a small templating feature that must stay limited to field substitution

## Pros and Cons of the Options

### A platform notification service with declared rules and pluggable channel adapters

* Good, because it is generic, as asked, and the MVP cost is small
* Bad, because of the platform surface above

### Notifications written as C# event handlers per case

* Good, because anything is possible
* Bad, because every notification needs a developer, and each handler repeats channel and template code

### In-app notifications hard-coded, with no channel abstraction

* Good, because simplest
* Bad, because every later channel would reshape the code that sends notifications

### Email only

* Good, because it is the most common channel
* Bad, because it needs mail infrastructure from day one, and it leaves out Teams, Slack and Discord

## More Information

* Source: pilot-model review on 2026-10-29, design plan decision D27, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 3, with approvals.
* Related: ADR-0005, ADR-0013 (jobs may trigger notifications later), ADR-0018 (label keys), ADR-0025 (approval events and transaction), ADR-0026 (the channel contract is platform-owned, not a per-app port).
* Decided 2026-11-13: email is the first external channel; notifications stay on their own My notifications page, and read notifications are kept (no retention purge).
* Open points: the email adapter and its settings; whether a notification can carry action links that approve directly from a message (not in the MVP); retention of read notifications.
* Amended 2026-11-12 with change add-notifications: built is the in-app part and the delivery machinery. `notifications:` rules (`trigger` on a declared event or on an approval with `event: requested | decided | completed` and an optional `step`; `to: { role | approvers | requester }`; `message` with `{field}` placeholders; `renamedFrom`), the platform tables `karu_notification_channel`, `_definition`, `karu_notification` and `_delivery`, the SDK channel contract (`INotificationChannel`, `ChannelMessage`, `ChannelResult`; adapters bound by class name in `infra/notifications.yaml`), the built-in `InAppChannel` and `LogChannel` (Development only), and the bell with an unread count plus the My notifications page. Rows are written in the business transaction; deliveries other than in-app are `Pending` and sent by an in-process worker after the commit, with retries after 30 s, 2 min, 10 min and 1 h and `Failed` after the 5th attempt (at-least-once). The delivery table has one column the platform-tables draft lacked, `next_attempt_at`. A rule does not take `channels:` (the sketch above allows it): naming channels in the application model would make it reference the infrastructure model, which the layer rule forbids, so every rule uses the defaults of `infra/notifications.yaml`. `escalated` is not yet an approval event. The sample notifies the Managers when a product awaits approval. Still open: the first external channel with its settings and secrets syntax, a delivery admin view for `Failed` rows, per-rule channel choice without naming infrastructure (for example abstract urgency classes that infra maps to channels), user preferences and digests, retention of read notifications, localised value formatting in message texts, and approve links from a message.
* Amended 2026-11-14 with change add-jobs-and-escalation: `escalated` is now an approval event (`trigger: { approval: ProductApproval, event: escalated }`, optional `step`). It fires in the escalation transaction (ADR-0025). `to: { approvers: true }` of an `escalated` rule means only the approvers that escalation added, not the original assignees; `role` and `requester` work as for the other events. The sample's `ProductApprovalOverdue` tells owner.dev `Product {sku} ({name}) is overdue for approval`. Delivery, retries and channels are unchanged; the escalation notification is written in the same transaction as the new assignments.
