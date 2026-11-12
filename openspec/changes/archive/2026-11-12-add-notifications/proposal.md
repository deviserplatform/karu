# Proposal: add-notifications

## Why

People must be told when something needs them, and the pilot's first case is an approver with a request waiting.
ADR-0027 decides a generic mechanism (rules in the application model, channel adapters bound in the infrastructure
model, rows stored with the business change) and pilot-model questions 17, 21 and 22 settle the MVP: in-app only,
plain substitution of the triggering record's fields. Nothing of it exists yet: approvals and domain events run, but
nobody hears about them unless they open My approvals. Phase 3 stage 3.9 builds it as the last piece of the Phase 3 gate
("a BA configures an approval and a notification in YAML").

## What Changes

- **`notifications:` rules (application model).** A feature declares named rules:
  `trigger` is a domain event (`{ event: ProductRepriced }`, own feature or `Feature.Event`) or an approval event
  (`{ approval: ProductApproval, event: requested | decided | completed, step: <Step>? }`); `to` is exactly one of
  `{ role: Manager }`, `{ approvers: true }` (the assignees of the step that was just activated, `requested` only) or
  `{ requester: true }` (the user who started the approval run, approval triggers only); `message` is a
  localisation-ready label `{ key, text }` whose `{field}` placeholders are plain substitution of the triggering
  record's stored fields (no expressions, no references). Optional `renamedFrom` keeps history across renames.
  Checked at load (new codes KARU818–KARU820). `escalated` and a rule-level `channels:` list are refused (see design D1).
- **Platform tables.** Platform migration 3 (`0003_notifications.sql`, SQLite and PostgreSQL) adds
  `karu_notification_channel`, `karu_notification_definition`, `karu_notification` and `karu_notification_delivery` as
  in `docs/design/platform-tables.md`, plus `next_attempt_at` on deliveries for retries. Startup synchronizes the
  definition registry from the rules and the channel registry from the infrastructure binding (rows never deleted,
  renames kept).
- **Rows in the business transaction.** When a rule fires, the platform writes one notification per distinct
  recipient (persisted users only) with the rendered message snapshot and the record link, and one delivery row per
  default channel, in the same transaction as the triggering write or decision. A rolled-back change leaves none; a
  failing insert rolls the change back. The `inApp` delivery is `Sent` at insert.
- **Channels (infrastructure model and SDK).** `infra/notifications.yaml` (optional; new schema
  `schemas/notifications.schema.json`) binds channel names to adapters and sets `defaults.channels`, which must
  include the in-app channel. Built-in adapters: `InAppChannel` (the bell) and `LogChannel` (writes the message to the
  runtime log, Development only). The Extension SDK gains the JSON-serialisable channel contract
  (`INotificationChannel`, `NotificationChannel`, `ChannelMessage`, `ChannelResult`), and classes implementing it in the
  model's extension projects can be bound by class name (KARU707, KARU928).
- **Delivery after commit.** An in-process delivery worker (no Quartz) sends Pending deliveries of non-in-app channels
  after commit: woken by the committing write and polling, with attempt count, last error, fixed backoff and `Failed`
  after five attempts. A failing or slow adapter never blocks or rolls back the business change. Exercised by the log
  channel and test adapters only.
- **Notifications API.** `GET /api/notifications` (own notifications, newest first, paged, with the unread count),
  `GET /api/notifications/unread`, `POST /api/notifications/{id}/read` and `POST /api/notifications/read-all`; all need a
  signed-in persisted user and never expose another user's rows.
- **UI defaults and renderer.** Metadata carries the platform page `karu.MyNotifications` (route `notifications`, not in
  navigation) and a `notifications` block when the model declares a rule. The renderer shows a bell with the unread
  count in the header and a My notifications page with the message text (as text, never HTML), its time, a link to the
  record and mark-as-read (one and all).
- **Sample.** `ProductAwaitsApproval` in the catalogue: when `ProductApproval` asks its Manager step, its approvers are
  told `Product {sku} ({name}) awaits your approval`; `samples/backoffice/infra/notifications.yaml` binds `inApp` and
  `log` and defaults to both. No application migration (platform tables only).
- No new NuGet or npm package. Not included: email, Teams, Slack or Discord adapters, adapter `settings`/secrets
  (pilot Q11), per-user preferences, digests, quiet hours, approve links, escalation notifications, retention or purge
  of read notifications, push/real-time updates.

## Capabilities

### New Capabilities

- `notifications`: notification rules and their load checks, triggers and recipients, message rendering, storage in
  the business transaction, registries, and the per-user notifications API.
- `notification-channels`: the infrastructure binding of channels, the SDK channel contract and adapter binding, the
  built-in in-app and log channels, and delivery after commit with retries.

### Modified Capabilities

- `model-loading`: the model folder layout includes the optional `infra/notifications.yaml`.
- `audit-trail`: the fresh-database scenario no longer pins the platform migration list to versions 1 and 2.
- `ui-metadata`: the My notifications page and the `notifications` block.
- `web-renderer`: the notification bell and the My notifications page.

## Impact

Relies on ADR-0027 (rules, channels, storage and after-commit delivery; in-app only), ADR-0018 (`{key, text}` labels;
renderer-owned texts keyed), ADR-0026 (contract style: the application model never names an adapter; the channel
contract is platform-owned, JSON-serialisable per ADR-0005), ADR-0025 and ADR-0028 (approval and subscriber work in one
transaction; external effects after commit), ADR-0012 (recipients are persisted sign-in users), ADR-0015 (qualified
names) and ADR-0021 (both dialects). Settles pilot-model questions 17 and 22 as decided, and records question 21 as
in-app only with the open points kept.

Models touched: the application model (`notifications:`), the infrastructure model (`infra/notifications.yaml`), UI
defaults (computed My notifications page and `notifications` block; no UI-model keyword) and the platform tables.

Affected code: `schemas/app.schema.json`, new `schemas/notifications.schema.json`; `src/Karu.Metamodel` (rules, infra
binding); `src/Karu.Model` (loader, builder, rules, codes); `src/Karu.Data` (notification service, stores, delivery
runner, approval engine and event dispatcher hooks, registry sync); both providers' platform migrations;
`src/Karu.Extensions.Sdk` and `src/Karu.Extensions` (channel contract, adapter binding); `src/Karu.Ui`;
`src/Karu.Runtime` (endpoints, worker, log channel, wiring); `web/src/app` and `web/e2e`; `samples/backoffice`; docs
(ADR-0027 amendment, platform-tables.md, pilot-model README, phase-3 plan status, runtime and SDK READMEs).
