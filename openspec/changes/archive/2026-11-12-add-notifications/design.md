# Design: add-notifications

## Context

See proposal.md for the why. What exists today:

- Approvals (`src/Karu.Data/Approvals`): `ApprovalEngine.Activate` creates the request and activates the first eligible
  step (`StepActivated` audit, one assignment per frozen user); `Decide` records a decision, progresses or rejects, and
  `Complete` runs the onApproved/onRejected command through a callback. Everything runs in the caller's `SaveScope`;
  only `RootSave` (record and command services) and `ApprovalDecisionService` commit. Role recipients exist already:
  `PlatformUserStore.ForRole(role, IApproverDirectory, ...)` returns persisted users currently configured with a role.
- Events (`src/Karu.Data/Events/EventDispatcher.cs`): `Fire` builds the payload and runs subscribers in model order,
  but skips an event with no subscribers (`if (subscribers.Count == 0) continue;`). It receives the source entity, id
  and the `written` record values.
- Platform tables: embedded per-provider scripts `0001_approvals.sql`, `0002_audit.sql` (`SqlitePlatformSql` /
  `PostgreSqlPlatformSql.Scripts`), run by `PlatformMigrationRunner` with `PlatformRegistrySynchronizer` in the same
  locked transaction. The synchronizer handles `karu_entity_type` and `karu_approval_definition` and picks the table
  with a two-way ternary (`table == PlatformTable.EntityType ? ... : "karu_approval_definition"`).
- `ApprovalRuntimeContext` is the runtime platform context: it enables the approval hooks, the audit trail and the
  root write gate on every pipeline; standalone services in tests omit it.
- Infrastructure model: `ModelLoader` reads `infra/datasources.yaml` and optional `infra/identity.yaml`, each against its
  schema; `MetamodelBuilder.Identity.cs` builds `IdentityDef` (`Karu.Metamodel.Infra`), exposed as
  `BuildResult.Identity`, never on `AppModel`. `SchemaKeywordTests` pins the schema file set (five files).
- Extensions: `ExtensionLoader.Load(loaded, model)` discovers projects under `extensions/`, loads assemblies
  (`ExtensionAssembly`) and matches model contracts (`ContractMatcher`); the runtime refuses to start on its errors.
- UI: `ApprovalsUi` adds the platform page `karu.MyApprovals` (route `approvals`) and its nav group after the feature
  pages; record links use `<Entity>Detail` when the caller may read the entity. `UiMetadata` serializes with
  `WhenWritingNull`. The renderer header (`web/src/app/app.ts`) holds the title and the user menu.
- Endpoints: `ApprovalEndpoints` shows the pattern for platform reads: authenticate first (401 `unauthenticated`), then
  400 `unknownParameter` / `invalidPaging`, `{items,total,page,size}`.

## Goals / Non-Goals

**Goals:** one rule mechanism for domain and approval events; notification rows that commit and roll back with the
business change; a channel contract and binding complete enough that the first external channel is an extension
project plus one YAML line; delivery that can never block or undo a business change; per-user privacy on every read
and write of a notification.

**Non-Goals:** external adapters, adapter settings and secrets (pilot Q11), preferences, digests, quiet hours,
approve links, escalation (Phase 4), retention/purge, push or real-time updates, a delivery admin view, notifications
for implicit CRUD.

## Decisions

### D1. Choices made for this change (please review)

The clarify round timed out, so the recommended option was taken for each question:

1. **Approval events:** `requested` (each step activation), `decided` (each approve or reject) and `completed` (run
   approved or rejected, after its completion command), with an optional `step` filter on `requested` and `decided`.
   `escalated` is a load error until escalation exists. Rejected: `requested` and `completed` only; `requested` only.
2. **Adapters:** built-ins `InAppChannel` and `LogChannel`, plus classes implementing the SDK channel contract in the
   model's extension projects, bound by simple class name (D9), tested with fixture adapters. Rejected: built-ins only
   (the first external channel would then need a platform change, against ADR-0027).
3. **Delivery machinery:** an in-process hosted worker (no Quartz): woken after every commit and polling every 5 s,
   claim-then-send, fixed backoff 30 s / 2 min / 10 min / 1 h, `Failed` after 5 attempts, resumes Pending rows after a
   restart (D10). Rejected: one attempt only, retries left to the jobs change.
4. **Rule-level `channels:`** (ADR-0027 allows it) is left out: the schema refuses it and every rule uses the infra
   defaults. A rule naming channel names would make the application model reference the infrastructure model, which
   the layer rule forbids. Recorded as an ADR-0027 amendment and an open point (a later change could name abstract
   "urgency" classes that infra maps to channels). Rejected: building it as written.

Decided here without asking (low stakes, reversible before apply):

5. `to.approvers` means the assignees of the step that was just activated, so it is valid with `requested` only;
   `to.requester` is the run's initiating user (`requested_by`), valid with approval triggers only. An event trigger has
   no requester.
6. The acting user is not excluded from the recipients (a Manager who creates a product is also told it awaits
   approval when they are an approver). Simpler to explain; revisit with preferences.
7. Placeholders take the triggering record's `id`, stored scalar fields (stored computed fields included) and value
   parts (`{billing.city}`); references and non-stored computed fields are refused at load. Values are rendered at
   insert in the API text form (D6), not in the recipient's language: the stored text is a fact (platform tables),
   and the server knows no user language yet. Pilot Q22's "formats use the recipient's language" stays open for the
   localisation change. No escape syntax for braces; a stray `{` or `}` is an error.
8. `infra/notifications.yaml` is optional; without it the binding is `inApp → InAppChannel`, defaults `[inApp]`. The
   in-app channel must be a default (the MVP is in-app; My notifications lists every notification of the user).
9. `LogChannel` makes the runtime refuse to start outside Development (exit 2), like `devIdentity`, because it writes
   message texts with record values into the log.
10. `karu_notification_delivery` gains `next_attempt_at` (not in the platform-tables draft) for backoff and for the
    claim lease; `docs/design/platform-tables.md` is updated with it.
11. The My notifications page is reached from the bell only: no navigation item, placed after the feature pages and
    before `karu.MyApprovals`, so the start route, the nav groups and "the last page is `karu.MyApprovals`" stay true.
12. Mark-as-read is a platform write in its own short transaction (not audited in `karu_audit_entry`, which records
    model records only). `read-all` is included because it is one UPDATE.
13. Rules may name an approval or event of another feature by qualified name (ADR-0015), like subscribers do.
14. A rule may declare `renamedFrom` (registry rename, as approvals do).

### D2. Schemas

- `schemas/app.schema.json`: top-level `notifications`, an object whose `additionalProperties` is
  `#/definitions/notification` (names checked by the C# casing rule, KARU305, like approvals). `notification`:
  `{ trigger, to, message, renamedFrom }`, `required: [trigger, to, message]`, `additionalProperties: false`.
  - `trigger`: object, properties `event` (string), `approval` (qualified-name pattern), `step` (PascalCase),
    `required: [event]`, `additionalProperties: false`. The event/approval-event meaning and the enum are checked by
    the rule (KARU818), so `escalated` gets a specific message instead of a bare enum error.
  - `to`: object with `role` (PascalCase string), `approvers` (`const`-free: `"enum": [true]`), `requester`
    (`"enum": [true]`), `minProperties: 1`, `maxProperties: 1`, `additionalProperties: false`, description "exactly one
    of role, approvers, requester". (`const` is forbidden by `SchemaKeywordTests`.)
  - `message`: `{ key: string pattern ^[a-z][A-Za-z0-9]*(\.[A-Za-z0-9]+)+$, text: string minLength 1 }`, both required.
  - `renamedFrom`: PascalCase string.
- New `schemas/notifications.schema.json`: `channels` (object, `propertyNames` pattern `^[a-z][A-Za-z0-9]*$`, values
  `{ adapter: PascalCase string }`, `required: [adapter]`, `additionalProperties: false`), `defaults`
  (`{ channels: array of channel-name strings, minItems 1 }`), top-level `additionalProperties: false`,
  `required: [channels, defaults]`. Embedded like the others (`SchemaCheck.Notifications`).
- `SchemaKeywordTests`: the file set becomes six (`notifications` added), and the embedded-copy check includes it.

### D3. Metamodel

- `src/Karu.Metamodel/NotificationDef.cs`:
  `NotificationDef(Name, Feature, NotificationTriggerDef Trigger, NotificationRecipientDef To, Label Message,
  IReadOnlyList<string> Placeholders, string? RenamedFrom)`, `QualifiedName` = `Catalogue.ProductAwaitsApproval`.
  `NotificationTriggerDef(NotificationTriggerKind Kind /* Event, Approval */, string Source /* qualified event or
  approval */, ApprovalNotificationEvent? ApprovalEvent /* Requested, Decided, Completed */, string? Step)`.
  `NotificationRecipientDef(NotificationRecipientKind Kind /* Role, Approvers, Requester */, string? Role)`.
  `Placeholders` are the names in text order (duplicates kept once). Constructors refuse impossible shapes (an event
  trigger with an approval event, a role recipient without a role).
- `FeatureDef.Notifications` (declaration order) and `AppModel.Notifications`, `AppModel.NotificationsOnEvent(qualified)`
  and `AppModel.NotificationsOnApproval(qualified, ApprovalNotificationEvent)` in model order.
- `src/Karu.Metamodel/Infra/NotificationBindingDef.cs`: `NotificationBindingDef(IReadOnlyList<ChannelBindingDef>
  Channels, IReadOnlyList<string> Defaults)` with `ChannelBindingDef(Name, Adapter)`, `InApp` (the channel bound to
  `InAppChannel`), constants `InAppAdapter = "InAppChannel"`, `LogAdapter = "LogChannel"`, and
  `NotificationBindingDef.Default` (inApp only). Kept apart from `AppModel` like `IdentityDef` (layer boundary test).
- `MetamodelBuilder.Notifications.cs` builds both; `BuildResult.Notifications` is the binding (never null: the file's,
  or `Default`). The builder resolves trigger names to qualified names and leaves semantic checks to the rules.
- Group 1 adds every diagnostic constant (D4) and the `ModelLoader` read of `infra/notifications.yaml`
  (`LoadedModel.Notifications`).

### D4. Diagnostics

Free numbers checked in `Codes.cs`: 707, 818–820, 928.

| Code | Constant | Messages |
| --- | --- | --- |
| KARU818 | `NotificationTrigger` | `No event 'Catalogue.ProductRepricd' exists (did you mean 'ProductRepriced'?).` / `No approval 'Catalogue.ProductAproval' exists (did you mean 'ProductApproval'?).` / `Escalation notifications wait for escalation, which is not built yet; use requested, decided or completed.` / `'approved' is not an approval event; use requested, decided or completed.` / `ProductApproval has no step 'FinanceReview'; its steps are ManagerReview.` / `step applies to requested and decided only.` / `'step' needs an approval trigger.` |
| KARU819 | `NotificationRecipient` | `Approvers are told only when a step asks them; use approvers with event requested.` / `Only approval triggers have a requester.` / `Role 'Buyers' is not declared in app.yaml; declared roles: Sales, Warehouse, ...` / `System is not a role people hold; name an application role.` / `This model declares no roles, so a rule cannot notify a role.` |
| KARU820 | `NotificationPlaceholder` | `'brand' is a reference; placeholders take Product's own fields (e.g. sku, name).` / `Product has no field 'nmae' (did you mean 'name'?).` / `'premium' is computed and not stored; it has no value to show.` / `The text has an unclosed '{'; placeholders are written {field}.` / `The text has a '}' without '{'.` / `No command emits ProductRepriced, so its record fields are unknown; remove the placeholders.` / for an event emitted on two entities: `'sku' is not a field of Brand, whose commands also emit X.` |
| KARU707 | `NotificationBinding` | `Default channel 'email' is not declared; declared channels: inApp, log.` / `Default channel 'log' is listed twice.` / `The in-app channel 'inApp' must be a default channel.` / `No channel uses InAppChannel; declare inApp: { adapter: InAppChannel }.` / `Only one channel may use InAppChannel; 'bell' and 'inApp' both do.` |
| KARU928 | `ChannelAdapter` | `No class 'SmtpChannel' implementing INotificationChannel was found in the extension projects (did you mean 'SmtpMailChannel'?).` / `'SmtpChannel' is found in Mail.Extensions and Chat.Extensions; rename one.` / `SmtpChannel must be a non-abstract class with a public parameterless constructor.` / `'LogChannel' is a built-in adapter; rename the class.` |

Rule-name collisions with other element names of the feature use the existing KARU505.

### D5. Platform migration 3 and registries (group 2, sync in group 6)

`0003_notifications.sql` per provider (SQLite types shown; PostgreSQL uses `bigint generated ... identity`,
`timestamptz(3)`, `text COLLATE "C"` like `0002_audit.sql`):

```sql
CREATE TABLE karu_notification_channel (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL UNIQUE);
CREATE TABLE karu_notification_definition (id INTEGER PRIMARY KEY AUTOINCREMENT, qualified_name TEXT NOT NULL UNIQUE);
CREATE TABLE karu_notification (
 id INTEGER PRIMARY KEY AUTOINCREMENT, definition_id INTEGER NOT NULL REFERENCES karu_notification_definition(id),
 recipient_id INTEGER NOT NULL REFERENCES karu_user(id), entity_type_id INTEGER NULL REFERENCES karu_entity_type(id),
 record_id INTEGER NULL, message_key TEXT NOT NULL, message_text TEXT NOT NULL, created_at TEXT NOT NULL, read_at TEXT NULL,
 CHECK((entity_type_id IS NULL) = (record_id IS NULL)));
CREATE INDEX ix_karu_notification_recipient ON karu_notification(recipient_id, id);
CREATE INDEX ix_karu_notification_unread ON karu_notification(recipient_id, read_at);
CREATE TABLE karu_notification_delivery (
 id INTEGER PRIMARY KEY AUTOINCREMENT, notification_id INTEGER NOT NULL REFERENCES karu_notification(id),
 channel_id INTEGER NOT NULL REFERENCES karu_notification_channel(id),
 status TEXT NOT NULL CHECK(status IN ('Pending','Sent','Failed')), attempts INTEGER NOT NULL DEFAULT 0 CHECK(attempts >= 0),
 last_error TEXT NULL, next_attempt_at TEXT NULL, sent_at TEXT NULL,
 CHECK((status = 'Sent') = (sent_at IS NOT NULL)), CHECK(status <> 'Pending' OR next_attempt_at IS NOT NULL),
 UNIQUE(notification_id, channel_id));
CREATE INDEX ix_karu_notification_delivery_due ON karu_notification_delivery(status, next_attempt_at);
```

- `PlatformTable`/`PlatformColumn` gain the four tables and their columns; every switch on them gets an explicit arm.
- Stores in `src/Karu.Data/Notifications/` (group 2), all on a caller-given connection/transaction, never committing:
  `NotificationStore.Insert(notification, deliveries)` (returns the id), `List(recipientId, page, size)`, `Count`,
  `Unread(recipientId)`, `MarkRead(id, recipientId, at)` (UPDATE ... WHERE id AND recipient_id AND read_at IS NULL;
  returns the stored row or null when not the caller's), `MarkAllRead(recipientId, at)`; and
  `DeliveryStore.Due(now, limit)`, `Claim(id, seenAttempts, now, lease)`, `MarkSent(id, at)`, `Retry(id, error, nextAt)`,
  `Fail(id, error)`. Ids are 64-bit; times millisecond UTC (`yyyy-MM-dd HH:mm:ss.fff` on SQLite).
- Registry sync (group 6): `PlatformRegistrySynchronizer.Synchronize(model, connection, transaction,
  IReadOnlyList<string>? channels = null)` adds notification definitions (with `renamedFrom`, no entity) and channel
  names. Replace the two-way ternary with a switch over all four registry tables.

### D6. Notification service (group 6)

`src/Karu.Data/Notifications/NotificationService.cs` (internal, attached as `SavePipeline.Notifications` by
`ApprovalRuntimeContext.Scope`, like the audit writer; null for standalone services):

- `Fire(SaveScope scope, NotificationDef rule, EntityDef entity, long recordId, IReadOnlyDictionary<string, object?>
  record, IReadOnlyList<PlatformUser>? approvers, long? requesterId)`:
  1. Recipients: `Role` → `scope.Pipeline.ApprovalUsers.ForRole(role, directory, conn, tx)`; `Approvers` → the given
     users; `Requester` → `PlatformUserStore` by id. Distinct by user id, in id order. None → return.
  2. Text: `NotificationText.Render(rule, entity, record)` (pure, `src/Karu.Data/Notifications/NotificationText.cs`):
     each placeholder replaced by the value's API text: as `RecordJson` writes it, with JSON strings unquoted
     (decimal `"1299.50"` → `1299.50`, date `2026-11-11`, datetime `2026-11-11T10:00:00.000Z`, bool `true`, enum value
     name, int digits); null → empty. Value parts read from the nested value.
  3. Insert one `karu_notification` per recipient (definition id from the registry, entity type id, record id, key,
     text, `created_at` = one UTC time for the firing) and one delivery per default channel of the binding: the in-app
     channel `Sent` (attempts 1, `sent_at` = `created_at`), others `Pending` (attempts 0, `next_attempt_at` =
     `created_at`).
- Unknown registry rows (definition or channel) are an `InvalidOperationException`: startup synced them, so this is a
  platform fault and rolls the change back.
- `ApprovalRuntimeContext` gains optional constructor parameters `NotificationBindingDef? notifications = null` and
  `INotificationSignal? signal = null` (group 6), so existing callers compile. RuntimeHost passes the binding (group 6)
  and later the signal (group 9).

### D7. Trigger hooks (group 7)

- `EventDispatcher.Fire`: for each emitted event, run subscribers as today (when there are any), then for each rule of
  `AppModel.NotificationsOnEvent(event)` call `Fire` with the source entity, id and `written` (the record as written;
  for a delete, before). A subscriber refusal returns before the rules run; rollback covers the rest. The "no
  subscribers → continue" path must still run the rules, and the missing-invoker error stays tied to subscribers.
- `ApprovalEngine`: after the assignments of an activated step are added (both in `Activate` and in `Decide`'s
  progression) fire `requested` rules whose `step` is null or equals the step; after `DecideAssignment` and its audit
  fire `decided` rules for the active step; in `Complete`, after the callback and the `Completed` audit, fire
  `completed` rules. The record is read in the transaction at that moment (`scope.Pipeline.Reader.Read` plus stored
  values). Requester is `request.RequestedBy`.
- Wake-up: `RootSave` and `ApprovalDecisionService` call `runtime.Signal?.Wake()` after a successful `Commit()` (never
  before, never on rollback). Waking is cheap, so no per-scope "wrote a delivery" flag is kept.

### D8. SDK channel contract (group 5)

`src/Karu.Extensions.Sdk/Notifications.cs`:

```csharp
public interface INotificationChannel { Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken); }
public abstract class NotificationChannel : INotificationChannel { public abstract Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken); }
public sealed record ChannelRecipient(string Subject, string DisplayName, string? Email);
public sealed record ChannelMessage(string Channel, long NotificationId, string Definition, ChannelRecipient Recipient,
    string Subject, string Body, string MessageKey, string? Link);   // ToJson() / FromJson(JsonElement)
public sealed class ChannelResult { bool Sent; string? Error; static Sent(); static Failed(string error); ToJson/FromJson }
```

- JSON (camelCase): `{"channel":"log","notificationId":12,"definition":"Catalogue.ProductAwaitsApproval","recipient":
  {"subject":"dev:manager.dev","displayName":"manager.dev","email":null},"subject":"...","body":"...","messageKey":
  "...","link":"/catalogue/product/7"}`; result `{"sent":true}` or `{"sent":false,"error":"..."}`.
- `ChannelInvoker.SendAsync(INotificationChannel, ChannelMessage, timeout)` in `Karu.Extensions` serializes the message
  through JSON before calling (so adapters never share platform objects), maps an exception to
  `Failed("<ExceptionType>: <message>")` (no stack, truncated to 1000 chars) and a timeout to `Failed("Timed out after
  30 s.")`.
- `Subject` is the message text cut to 120 characters (with `…`); `Body` is the full text; `Link` is the app-relative
  detail route of the record (D10), null when none.
- SDK README: a "Notification channels" section with a minimal adapter and its binding line.

### D9. Adapter binding (group 5)

- `src/Karu.Extensions/ChannelMatcher.cs`: given the binding and the loaded assemblies, find for each non-built-in
  adapter name the classes whose simple name matches and that implement `INotificationChannel`; exactly one,
  non-abstract, public parameterless constructor. Built-in names are reserved. Returns problems (KARU928, positioned at
  the adapter value in `infra/notifications.yaml`) and the bound instances by channel name.
- `ExtensionLoader.Load(loaded, model, binding)` (new overload; the old one passes `NotificationBindingDef.Default`)
  runs the matcher after contract matching, adds its diagnostics, and exposes `ExtensionLoadResult.Channels`
  (`IReadOnlyDictionary<string, INotificationChannel>`, built-ins excluded). `karu validate` (group 5) and the runtime
  (group 9, the RuntimeHost owner of wave 4) use the overload with `BuildResult.Notifications`, so both report KARU928. A model without `extensions/` and with only
  built-ins needs no assembly.
- Channel adapter classes are not contracts: the unused-implementation warning (KARU920) must ignore them.

### D10. Delivery after commit (group 9)

- `src/Karu.Data/Notifications/DeliveryRunner.cs`: `RunOnceAsync(now, CancellationToken)` reads up to 50 due rows
  (`status = Pending AND next_attempt_at <= now`, oldest first), and for each: `Claim` (UPDATE `attempts = attempts + 1,
  next_attempt_at = now + 5 min` WHERE id, `status = Pending`, `attempts = seen`, `next_attempt_at <= now`; zero rows →
  skip, another worker has it) in its own short transaction; build the `ChannelMessage` (recipient from `karu_user`,
  definition name, link via `Func<string entity, long id, string?>`); send through `ChannelInvoker` with a 30 s timeout
  outside any transaction; then `MarkSent`, or `Retry` with the error and `next_attempt_at = now + backoff[attempts-1]`
  (30 s, 2 min, 10 min, 1 h), or `Fail` when attempts reached 5. A row whose channel is not bound is `Fail`ed with the
  spec's message without a claim. At-least-once: a crash between send and `MarkSent` resends after the 5 min lease;
  a `Sent` or `Failed` row is never sent again. The clock is injected for tests.
- `src/Karu.Runtime/NotificationDeliveryWorker.cs` (`BackgroundService`): loop `RunOnceAsync`, then wait for
  `Wake()` (a `SemaphoreSlim`) or 5 s. Implements `INotificationSignal`. Registered only when the model declares a
  rule or the binding has a non-in-app channel. Stops with the host.
- `src/Karu.Runtime/LogChannel.cs`: built-in adapter; logs `Notification {Id} {Definition} to {Recipient}: {Text}` at
  Information, category `Karu.Notifications`, returns sent. The in-app channel has no send (rows are `Sent` at insert).
- Link: `/` + the route of the entity's detail page in the unrestricted effective UI with `:id` replaced, e.g.
  `/catalogue/product/7`; null when the entity has no detail page.
- RuntimeHost: refuse start outside Development when a channel binds `LogChannel` (exit 2, message `LogChannel writes
  message texts to the log and runs only in Development; remove it from infra/notifications.yaml.`), checked next to the
  devIdentity check; pass the worker as the signal to `ApprovalRuntimeContext`.

### D11. Notifications API (group 8)

`src/Karu.Runtime/NotificationEndpoints.cs` over `src/Karu.Data/Notifications/NotificationInboxService.cs`
(authentication like `ApprovalPendingService.Authenticate`: a signed-in caller whose subject is configured and
persisted; otherwise 401 `unauthenticated`, `Sign in to use this application.`). Order: 401 → 400 → 404.

- `GET /api/notifications?page=&size=` → `{ "items": [ { "id": 12, "definition": "Catalogue.ProductAwaitsApproval",
  "message": { "key": "catalogue.notifications.productAwaitsApproval", "text": "Product NT-1 (Lamp) awaits your
  approval" }, "createdAt": "2026-11-11T10:00:00.000Z", "readAt": null, "record": { "entity": "Catalogue.Product",
  "id": 7, "detailPage": "ProductDetail" } } ], "total": 30, "unread": 3, "page": 1, "size": 25 }`, ordered by id
  descending. `record` is null without a link; `detailPage` is `<Entity>Detail` when the entity is in the model and
  `Access.Allows(read)` for the caller's current roles, else null. Errors: 400 `unknownParameter` (`Unknown
  notification query parameter 'x'.`), 400 `invalidPaging` (approvals' messages).
- `GET /api/notifications/unread` → `{ "count": 3 }`; any query parameter → 400 `unknownParameter`.
- `POST /api/notifications/{id}/read` → 200 `{ "id": 12, "readAt": "..." }`; unknown, malformed or another user's id →
  404 `notFound` `Notification was not found.` (identical bodies).
- `POST /api/notifications/read-all` → 200 `{ "marked": 3 }`.
- Writes use their own transaction on the active provider (outside the root write gate: they touch no model record).
- Runtime README: a "Notifications" section (endpoints, delivery worker, log channel; written by group 8, extended by
  group 9).

### D12. UI metadata (group 8)

- `src/Karu.Ui/NotificationsUi.cs`: when `model.Notifications` is nonempty, the page
  `{ name: "karu.MyNotifications", template: "notifications", route: "notifications", title: { key:
  "karu.pages.MyNotifications", text: "My notifications" }, isDefault: true, dataEndpoint: "/api/notifications" }`,
  inserted after the feature pages and before `karu.MyApprovals`; no nav group. `UiMetadata` gains
  `Notifications` (`UiNotifications(Page, UnreadEndpoint, ReadAllEndpoint)`), serialized after `pages`, null (absent)
  without rules, for every caller (the bell hides itself on 401).
- `karu ui` prints it like the runtime. Metadata of models without rules is byte-identical (goldens unchanged).

### D13. Renderer (group 3, against mocks)

- `web/src/app/core/metadata.ts`: `AppMeta.notifications?: { page: string; unreadEndpoint: string; readAllEndpoint:
  string }` (optional, so today's backend output keeps working).
- `web/src/app/core/notifications.ts`: types of D11 and a `NotificationsService` (root): `unread` signal, `refresh()`
  (GET unread; 401 → bell hidden until the next sign-in), `markRead(id)`, `markAll()`; refresh on start, on
  `NavigationEnd`, on window `focus`, every 30 s while `document.visibilityState === 'visible'`, and after each mark.
- `web/src/app/app.ts`: the bell (`data-testid="notification-bell"`, `aria-label` keyed `karu.notifications.bell`
  "Notifications", count `data-testid="notification-count"`, hidden at 0, `99+` above 99) left of the user menu, only
  with a signed-in user and `notifications` in metadata; routerLink to the page's route.
- `web/src/app/templates/my-notifications.ts`, registered as template `notifications`: list per D11 with paging
  (`page`, `size=25`), cards below `md` and a table from `md`, unread marker (`data-testid="notification-unread"`),
  time via `Intl.DateTimeFormat` (existing `format.ts`), text by interpolation only (never `innerHTML`), record link via
  `meta.pages` (`detailPage` → route, `:id` → record id; marks read on activation), `Mark as read` per unread row and
  `Mark all as read`; empty state `karu.notifications.empty` "No notifications yet."; errors shown in an alert.
  Renderer-owned labels are keyed `karu.notifications.*` (ADR-0018).
- Tests: `web/e2e/notifications.spec.ts` with its own mock helpers (do not edit `web/e2e/fixtures.ts`).

### D14. Sample (group 10)

```yaml
# catalogue.app.yaml
notifications:
  ProductAwaitsApproval:
    trigger: { approval: ProductApproval, event: requested }
    to: { approvers: true }
    message: { key: catalogue.notifications.productAwaitsApproval, text: 'Product {sku} ({name}) awaits your approval' }
```

```yaml
# infra/notifications.yaml
channels:
  inApp: { adapter: InAppChannel }   # bell and My notifications
  log:   { adapter: LogChannel }     # development: writes each notification to the runtime log
defaults: { channels: [inApp, log] }
```

No application migration. The sample's Managers (manager.dev, admin.dev) get one notification per new product once
they have signed in. Sample-based tests (grep `samples/backoffice`, `karu.MyApprovals`, `pages`, `Last()` in `tests/` and
`web/e2e` first; expected: `SampleUiTests.cs`, `CliTests.cs` (`karu ui` output), `PilotModelTests.cs`,
`web/e2e/smoke.spec.ts`) are fixed in group 10, with smoke assertions relative to the test's own SKU (the smoke database
is shared by both viewport projects).

### D15. Waves and file ownership

See tasks.md for the waves. Groups of one wave touch disjoint files: wave 2 splits `src/Karu.Model/Rules/*` (group 4),
`src/Karu.Extensions*` and `ExtensionLoader.cs` (group 5) and `src/Karu.Data/Notifications/NotificationService.cs`,
`NotificationText.cs`, `PlatformRegistrySynchronizer.cs`, `ApprovalRuntimeContext.cs`, `RuntimeHost.cs` (group 6).
Wave 3 splits `EventDispatcher.cs`, `ApprovalEngine.cs`, `RootSave.cs`, `ApprovalDecisionService.cs` (group 7) from
`NotificationInboxService.cs`, `NotificationEndpoints.cs`, `RuntimeHost.cs`, `src/Karu.Ui` and the runtime README
(group 8). `RuntimeHost.cs` has one owner per wave (6, 8, 9). Groups 3 and 10 run Playwright, each the only web group of
its wave.

## Risks / Trade-offs

- [A user reads another user's notification] → every store method filters by recipient id; mark-read of a foreign id
  is the same 404 as an unknown id; API tests for list, count, read and read-all with two users on both providers.
- [Message text injected into HTML] → the renderer interpolates text only; an e2e test with markup in the text; the
  stored text is never HTML.
- [Notification text reveals values the recipient cannot read (row filter, permissions)] → rules are BA configuration
  and the text is chosen by the BA; recipients are named explicitly. Stated in the runtime README; `detailPage` is null
  without read permission and the record itself stays protected.
- [Adapter failure blocks the business change] → adapters run only in the worker, after commit, outside transactions,
  with a timeout; test with an always-failing and a slow adapter.
- [Rendered message changes with the template] → text and key are stored at insert; test with a changed model.
- [Unread count goes stale] → refresh on navigation, focus, 30 s polling and after marking; no push. Two tabs can
  differ by up to 30 s.
- [Duplicate sends after a crash] → at-least-once with a 5 min lease, documented in the SDK README; adapters that need
  exactly-once can key on `notificationId` + `channel`.
- [Longer transactions on SQLite] → one insert per recipient plus one per channel; role rules on large roles multiply
  rows. Acceptable for the pilot (ADR-0019 targets measured later).
- [Recipients who never signed in get nothing] → follows the approvals rule (FK to `karu_user`); stated in the spec.
- [SQLite worker writes compete with requests] → claims and results are single-row transactions.

## Migration Plan

- Platform migration 3 runs at startup in the locked platform-migration transaction (forward only); rollback means
  restoring a backup; the tables are additive. No application migration, no dev database recreation.
- Models without rules get the tables and no worker; their metadata and behaviour are unchanged.
- The sample needs a restart; Managers see notifications only for products created after the restart.

## Open Questions

- The first external channel and its settings/secrets syntax (pilot Q11, Q21); a delivery admin view for `Failed` rows.
- Per-rule channel choice without naming infrastructure in the application model (D1.4), preferences and digests.
- Retention of read notifications; localised value formatting in texts (pilot Q22, recipient language).
- Approve links from a message (ADR-0027 open point).
