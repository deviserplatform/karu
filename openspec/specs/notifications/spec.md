# notifications Specification

## Purpose
Tells people in the application when something needs them: notification rules declared in the application model fire
on domain and approval events, and the platform stores one rendered notification per recipient with the business change
and lets each user read and mark their own.

## Requirements

### Requirement: Notification rule declarations
A feature SHALL support `notifications:` keyed by unique PascalCase rule names, each with `trigger`, `to` and `message`
(`{ key, text }`, both required) and optional `renamedFrom`. `to` MUST hold exactly one of `role`, `approvers: true` or
`requester: true`. Unknown keys, including `channels` on a rule, MUST be positioned schema errors.

#### Scenario: Sample rule loads
- **GIVEN** `ProductAwaitsApproval` with `trigger: { approval: ProductApproval, event: requested }`, `to: { approvers: true }` and `message: { key: catalogue.notifications.productAwaitsApproval, text: 'Product {sku} ({name}) awaits your approval' }`
- **WHEN** the model loads
- **THEN** it loads without errors and the metamodel holds the rule `Catalogue.ProductAwaitsApproval` with its trigger, recipient and message

#### Scenario: Channels on a rule
- **GIVEN** a rule that also declares `channels: [log]`
- **WHEN** the model loads
- **THEN** a schema error at `channels` lists the allowed keys `trigger`, `to`, `message` and `renamedFrom`

#### Scenario: Two recipients
- **GIVEN** a rule with `to: { role: Manager, requester: true }`
- **WHEN** the model loads
- **THEN** a schema error at `to` says it takes exactly one of `role`, `approvers` and `requester`

### Requirement: Triggers checked at load
`trigger` SHALL be `{ event: E }` naming a declared event (own feature or qualified), or `{ approval: A, event: X }`
naming a declared approval with X one of `requested`, `decided`, `escalated`, `completed`. An optional `step` MUST name
a step of A and is allowed with `requested`, `decided` and `escalated` only. `escalated` MUST name an approval with a
step that escalates, and its `step` MUST be such a step.

#### Scenario: Misspelt event
- **GIVEN** `trigger: { event: ProductRepricd }`
- **WHEN** the model loads
- **THEN** KARU818 at the event name says no event `Catalogue.ProductRepricd` exists and suggests `ProductRepriced`

#### Scenario: Escalation trigger
- **GIVEN** `trigger: { approval: ProductApproval, event: escalated }` and a ProductApproval none of whose steps declares `escalate`
- **WHEN** the model loads
- **THEN** KARU818 at `escalated` says no step of ProductApproval escalates and names the steps that would need `escalate`

#### Scenario: Unknown step
- **GIVEN** `trigger: { approval: ProductApproval, event: requested, step: FinanceReview }`
- **WHEN** the model loads
- **THEN** KARU818 at the step says ProductApproval has no step `FinanceReview` and lists `ManagerReview`

#### Scenario: Escalated trigger loads
- **GIVEN** `trigger: { approval: ProductApproval, event: escalated, step: ManagerReview }` and ManagerReview with `escalate: { after: P2D, to: { role: Admin } }`
- **WHEN** the model loads
- **THEN** it loads without errors and the rule's trigger is the approval event `escalated` limited to ManagerReview

### Requirement: Recipients checked at load
`to: { role: R }` MUST name a declared application role other than `System`. `approvers: true` MUST be used only with
approval events `requested` and `escalated`. `requester: true` MUST be used only with an approval trigger. A model
without roles MUST NOT use `role`.

#### Scenario: Approvers of a completed run
- **GIVEN** `trigger: { approval: ProductApproval, event: completed }` and `to: { approvers: true }`
- **WHEN** the model loads
- **THEN** KARU819 at `approvers` says approvers are told only when a step asks them (`requested` or `escalated`)

#### Scenario: Requester of an event
- **GIVEN** `trigger: { event: ProductRepriced }` and `to: { requester: true }`
- **WHEN** the model loads
- **THEN** KARU819 at `requester` says only approval triggers have a requester

#### Scenario: Undeclared role
- **GIVEN** `to: { role: Buyers }` and `app.yaml` roles without `Buyers`
- **WHEN** the model loads
- **THEN** KARU819 at the role names the declared roles

### Requirement: Message placeholders checked at load
`message.text` SHALL allow `{name}` placeholders naming `id`, a stored scalar field or a value part (`{billing.city}`)
of the triggering record's entity. For an event that is every entity whose commands emit it. Reference fields, computed
fields that are not stored, unknown names and a `{` or `}` outside a placeholder MUST be KARU820 errors.

#### Scenario: Placeholder through a reference
- **GIVEN** `text: 'Product {brand} awaits your approval'` on a Product rule, where `brand` is a reference
- **WHEN** the model loads
- **THEN** KARU820 at the text says `brand` is a reference and placeholders take the record's own fields

#### Scenario: Stray brace
- **GIVEN** `text: 'Price {price changed'`
- **WHEN** the model loads
- **THEN** KARU820 says the text has an unclosed `{` and placeholders are written `{field}`

### Requirement: Event triggers
When a command fires an event from its `emits`, every rule triggered by that event SHALL fire once, after the event's
subscribers ran, whether or not the event has subscribers. The triggering record is the event's source record as the
command wrote it (for a delete, as it was before). Implicit create, update and delete fire no rule.

#### Scenario: Repricing notifies Sales
- **GIVEN** a rule on `ProductRepriced` with `to: { role: Sales }` and signed-in users sales.dev and manager.dev with role Sales
- **WHEN** manager.dev runs `RepriceProduct` on product 7
- **THEN** sales.dev and manager.dev each get one notification linked to Catalogue.Product 7, in the command's transaction

#### Scenario: Event without subscribers
- **GIVEN** an event with no subscribers and one rule
- **WHEN** a command emits it
- **THEN** the rule fires

### Requirement: Approval triggers
`requested` SHALL fire each time a step of the approval becomes active, `decided` each time an approver approves or
rejects, `escalated` once when a step escalates, and `completed` once the run is approved or rejected, after its
completion command ran. `step` limits `requested`, `decided` and `escalated` to that step. The triggering record is the
approval's record read in the transaction then.

#### Scenario: Step activation
- **GIVEN** the sample rule and signed-in Managers manager.dev and admin.dev
- **WHEN** manager.dev creates product `NT-1` in Draft and ProductApproval activates `ManagerReview`
- **THEN** manager.dev and admin.dev each get `Product NT-1 (<name>) awaits your approval`, committed with the product

#### Scenario: Completed after approval
- **GIVEN** a `completed` rule with `to: { requester: true }` and text `Product {sku} is {status}`
- **WHEN** admin.dev approves the run that manager.dev started on product `NT-2`
- **THEN** manager.dev gets `Product NT-2 is Active` (after `PublishProduct` ran) in the decision's transaction

#### Scenario: Every step skipped
- **GIVEN** an approval whose steps are all skipped, with a `requested` and a `completed` rule
- **WHEN** a record enters its trigger state
- **THEN** only the `completed` rule fires

#### Scenario: Escalated fires once
- **GIVEN** an `escalated` rule with `to: { role: Manager }` and an overdue ManagerReview step
- **WHEN** the escalation job runs twice
- **THEN** each signed-in Manager gets one notification, written in the escalation's transaction

### Requirement: Recipient resolution
`role` SHALL resolve to persisted users whose stored roles include the role, `approvers` to the assignees of the step
just activated, or for `escalated` to the assignees the escalation added, and `requester` to the run's initiating user.
Each recipient SHALL get one notification per firing, the acting user included. Having no recipient MUST NOT be an
error; users who never signed in get none.

#### Scenario: Role member who never signed in
- **GIVEN** two configured Sales users of whom only sales.dev has signed in
- **WHEN** a rule with `to: { role: Sales }` fires
- **THEN** only sales.dev gets a notification and the write succeeds

#### Scenario: Nobody to tell
- **GIVEN** a role rule whose role no persisted user holds
- **WHEN** it fires
- **THEN** no notification row is written and the triggering write succeeds

#### Scenario: Escalation approvers
- **GIVEN** the sample rule `ProductApprovalOverdue` with `to: { approvers: true }`, and an overdue step with original assignees manager.dev and admin.dev
- **WHEN** the step escalates and adds owner.dev
- **THEN** only owner.dev gets `Product <sku> (<name>) is overdue for approval`

#### Scenario: Role stored at sign-in, not configured
- **GIVEN** manager.dev's stored roles are Sales only from a sign-in under an earlier `infra/identity.yaml`, which now gives it Manager too
- **WHEN** a rule with `to: { role: Manager }` fires before manager.dev signs in again
- **THEN** manager.dev gets no notification

### Requirement: Rendered message snapshot
Each notification SHALL store the message key and the text with placeholders replaced by the triggering record's
values in API text form (decimals with their scale, `yyyy-MM-dd` dates, ISO UTC datetimes, `true`/`false`, enum value
names), an empty value as empty text. The stored text MUST NOT change when the rule or the record changes later.

#### Scenario: Decimal and empty value
- **GIVEN** text `'{sku} costs {price} ({note})'` on a fixture entity and a record with sku `NT-3`, price 1299.5 at scale 2 and no note
- **WHEN** the rule fires
- **THEN** the stored text is `NT-3 costs 1299.50 ()`

#### Scenario: Template changed later
- **GIVEN** a stored notification and a later model whose rule text differs
- **WHEN** the recipient lists notifications under the new model
- **THEN** the item shows the original text and key

### Requirement: Notifications in the business transaction
Notification and delivery rows SHALL be written in the transaction of the write or decision that fired the rule. A
refused, invalid or failed write or decision MUST leave none, and a failing notification insert MUST roll the whole
change back. Services without the runtime platform context write none.

#### Scenario: Rolled-back decision notifies nobody
- **GIVEN** a two-step approval with a `decided` and a `requested` rule, whose second step has no eligible user
- **WHEN** the step-one assignee approves and the second step cannot activate (422 `approvalUnavailable`)
- **THEN** no notification or delivery row of that decision exists and the assignment is still pending

#### Scenario: Subscriber failure after a notification
- **GIVEN** an event with a rule and a subscriber that refuses
- **WHEN** the command runs
- **THEN** it answers 422 `subscriber` and no notification of that command exists

#### Scenario: Insert failure
- **GIVEN** a notification insert that fails in the database
- **WHEN** the triggering command runs on SQLite or PostgreSQL
- **THEN** the command fails and neither its record change nor any notification commits

### Requirement: Notification tables
Platform migration 3 SHALL add `karu_notification_channel`, `karu_notification_definition`, `karu_notification` and
`karu_notification_delivery` on SQLite and PostgreSQL, with the checks of the platform table design: record link both
set or both empty, delivery status `Pending`, `Sent` or `Failed`, and one delivery per notification and channel.

#### Scenario: Fresh database
- **WHEN** the runtime starts on an empty database with the application migrations applied
- **THEN** `karu_platform_migrations` includes versions 1, 2 and 3 and the four tables exist with their checks and indexes

#### Scenario: Existing audit tables
- **GIVEN** a database where platform migrations 1 and 2 were applied by an earlier runtime
- **WHEN** the runtime starts
- **THEN** migration 3 runs before any later platform migration and earlier platform rows are unchanged

### Requirement: Notification registries
Startup SHALL insert missing `karu_notification_definition` rows for every rule and `karu_notification_channel` rows
for every bound channel, in the platform initialization transaction. Rows MUST never be deleted; a rule's `renamedFrom`
SHALL rename the existing row so its notifications keep their definition.

#### Scenario: Rule renamed
- **GIVEN** a definition row `Catalogue.ProductPending` with notifications
- **WHEN** startup loads `ProductAwaitsApproval` with `renamedFrom: ProductPending`
- **THEN** the row is renamed with the same id and its notifications list under the new name

#### Scenario: Rule removed
- **GIVEN** a definition row whose rule the model no longer declares
- **WHEN** the runtime starts
- **THEN** the row and its notifications remain and can still be listed and marked read

### Requirement: My notifications API
`GET /api/notifications` SHALL require a signed-in persisted user even when access checks are off and return only that
user's notifications, newest first, as `{items,total,unread,page,size}` with default page 1, size 25, maximum 100.
Unknown parameters are 400 `unknownParameter`, bad paging 400 `invalidPaging`; 401 precedes both.

#### Scenario: Private list
- **GIVEN** notifications for manager.dev and admin.dev
- **WHEN** manager.dev requests `/api/notifications?page=1&size=25`
- **THEN** every item is manager.dev's, with id, definition, message key and text, createdAt, readAt and record link

#### Scenario: Not signed in
- **WHEN** an anonymous caller requests `/api/notifications?size=0`
- **THEN** the answer is 401 `unauthenticated`

### Requirement: Record link
An item's `record` SHALL hold the linked entity's qualified name, the record's key as `id` in its entity's JSON id form
(a number for an integer key, a string otherwise) and `detailPage`, the entity's detail page when the caller may read
the entity now, otherwise null. An item without a link, or whose entity the model no longer has, SHALL carry
`record: null` or a null `detailPage`.

#### Scenario: Reader without permission
- **GIVEN** a notification linked to Catalogue.Product 7 for a user who lost read permission on Product
- **WHEN** the user lists notifications
- **THEN** the item keeps its text and has `detailPage: null`

#### Scenario: Link to a string-keyed record
- **GIVEN** a notification linked to territory `EU/WEST`
- **WHEN** its recipient lists notifications
- **THEN** the item's `record.id` is the JSON string `"EU/WEST"`

#### Scenario: Entity removed from the model
- **GIVEN** a notification linked to a record of an entity the current model no longer has
- **WHEN** its recipient lists notifications
- **THEN** the item keeps its text, its `record.id` is the stored key text, and `detailPage` is null

### Requirement: Unread count
`GET /api/notifications/unread` SHALL return `{ count }`, the number of the caller's notifications without `readAt`,
with the same authentication rule as the list.

#### Scenario: Count after a new notification
- **GIVEN** manager.dev with 2 unread notifications
- **WHEN** another product enters Draft and the count is requested
- **THEN** it answers `{ "count": 3 }`

### Requirement: Mark as read
`POST /api/notifications/{id}/read` SHALL set `readAt` once on the caller's own notification and answer `{id, readAt}`;
repeating it keeps the first time. Another user's or an unknown id MUST answer 404 `notFound` with nothing changed.
`POST /api/notifications/read-all` SHALL mark every unread one of the caller and answer `{ marked }`.

#### Scenario: Another user's notification
- **GIVEN** notification 41 belongs to admin.dev
- **WHEN** manager.dev posts `/api/notifications/41/read`
- **THEN** the answer is 404 `notFound`, equal to an unknown id's, and 41 stays unread

#### Scenario: Mark all
- **GIVEN** manager.dev with 3 unread and 1 read notification
- **WHEN** manager.dev posts `/api/notifications/read-all`
- **THEN** it answers `{ "marked": 3 }` and the unread count is 0

### Requirement: Same notifications on every provider
Rules, recipients, rendered texts, rollback, listing, counts and marking SHALL behave the same on SQLite and
PostgreSQL, including 64-bit ids and millisecond UTC times.

#### Scenario: PostgreSQL
- **GIVEN** `KARU_TEST_POSTGRES` set
- **WHEN** the step-activation, rollback and mark-as-read scenarios run on PostgreSQL
- **THEN** they give the same rows and answers as on SQLite
