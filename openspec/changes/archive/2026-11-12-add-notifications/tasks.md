# Tasks: add-notifications

## Dependency overview

```text
wave 1:  1 Schemas, metamodel, loading, codes     2 Platform migration 3 and stores     3 Renderer: bell and page (mocks)
wave 2:  4 Model rules (after 1)   5 SDK channel contract and adapter binding (after 1)
         6 Notification service, registries, runtime context (after 1, 2)
wave 3:  7 Triggers in the write pipeline (after 6)   8 Notifications API and UI metadata (after 1, 2, 6)
wave 4:  9 Delivery after commit and log channel (after 5, 7, 8)
wave 5:  10 Sample, sample tests, smoke tests and docs (after 3, 4, 9)
wave 6:  11 Integration only (after 10)
```

The groups of one wave own disjoint files and test files (design D15), so they can run in parallel worktrees.
`src/Karu.Runtime/RuntimeHost.cs` has one owner per wave: group 6 (wave 2), group 8 (wave 3), group 9 (wave 4). Groups 3
and 10 run the Playwright gate, each the only web group of its wave; the parent runs both gates after every merged
wave. Group 3 tests against mocks that follow design D11–D13 and today's backend output.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change, plus AGENTS.md. Do not edit
  anything under `openspec/`.
- Add no NuGet or npm package. Add no UI YAML keyword. Add to the schemas only the keywords of design D2 (group 1).
- Commit as `add-notifications: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full
  suite green, not only its own project. PostgreSQL cases must run, not skip.
- Frontend gate, for groups 3 and 10: `cd web && npm ci && npm run build && npx playwright test`.
- `samples/backoffice` stays unchanged until group 10. Earlier groups test on code-built models or their own fixture
  folders (for example `tests/<Project>/fixtures/notifications-*`).
- Metadata, snapshots, migration goldens, record JSON and API answers of models without notification rules must stay
  byte-identical.
- With warnings as errors, new enum members and constructor parameters must keep other projects compiling: add
  explicit arms (throwing where the behaviour belongs to a later group), and keep new parameters optional.
- Give `dotnet test`, the Playwright run and git merges a timeout of 600 s.

## 1. Schemas, metamodel, loading, builder and diagnostic codes

Files:
- `schemas/app.schema.json` (`notifications`, design D2), `schemas/notifications.schema.json` (new).
- `src/Karu.Model/Schema/SchemaCheck.cs` (embed and name the new schema), `src/Karu.Model/ModelLoader.cs`
  (`LoadedModel.Notifications`, read and validate `infra/notifications.yaml` when present).
- `src/Karu.Metamodel/NotificationDef.cs` (new), `FeatureDef.cs`, `AppModel.cs` (D3);
  `src/Karu.Metamodel/Infra/NotificationBindingDef.cs` (new).
- `src/Karu.Model/MetamodelBuilder.cs` (feature `notifications`), `MetamodelBuilder.Notifications.cs` (new, binding),
  `BuildResult.Notifications`; `src/Karu.Model/Diagnostics/Codes.cs` (KARU707, KARU818–KARU820, KARU928 with doc
  comments, design D4).
- Tests: `tests/Karu.Model.Tests/SchemaKeywordTests.cs` (six files), `NotificationSchemaTests.cs`,
  `NotificationLoadingTests.cs` (new) with fixtures `tests/Karu.Model.Tests/fixtures/notifications-valid/` (rules of every
  trigger and recipient kind, a binding file) and `notifications-nobinding/`; `tests/Karu.Metamodel.Tests/NotificationMetamodelTests.cs`
  (new; also extend the layer boundary test so `NotificationBindingDef` stays off `AppModel`).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests && dotnet build Karu.slnx`,
then the backend gate.

- [x] 1.1 Extend the schemas per design D2. Verify in `NotificationSchemaTests`: "Sample rule loads" (schema part),
      "Channels on a rule", "Two recipients", "Settings are not supported yet", "Misspelt key" (model-loading delta,
      positioned in `infra/notifications.yaml`), and that `SchemaKeywordTests` passes with six files and no `const`.
- [x] 1.2 Add the metamodel types of design D3. Verify in `NotificationMetamodelTests` the constructor refusals,
      `QualifiedName`, `NotificationsOnEvent`/`NotificationsOnApproval` in model order, `NotificationBindingDef.Default`
      and `InApp`, and the layer boundary test.
- [x] 1.3 Build both from YAML. Verify "Sample rule loads" (metamodel shape, on the fixture), "Sample binding" and "No
      binding file" in `NotificationLoadingTests`, qualified names for cross-feature triggers, placeholders in text
      order, and that a model without `notifications:` builds exactly as before.
- [x] 1.4 Add the codes. Verify `dotnet build Karu.slnx` passes and the full backend gate is green with no behaviour
      change.

## 2. Platform migration 3 and notification stores

Files:
- `src/Karu.Data.Sqlite/migrations/sqlite/0003_notifications.sql`, `src/Karu.Data.PostgreSql/migrations/postgresql/0003_notifications.sql`
  (new, design D5); `SqlitePlatformSql.cs`, `PostgreSqlPlatformSql.cs` (version 3 in `Scripts`, any SQL the stores need,
  explicit arms).
- `src/Karu.Data/Platform/PlatformQueries.cs` and wherever `PlatformTable`/`PlatformColumn` are defined (new members
  and arms; do not edit `PlatformRegistrySynchronizer.cs`, group 6); `src/Karu.Data/Notifications/NotificationStore.cs`,
  `DeliveryStore.cs` (new).
- `docs/design/platform-tables.md`: a "Notifications (change: add-notifications)" section replacing the draft table with
  the built columns (including `next_attempt_at`), checks, indexes, the in-app rule and the after-commit rule.
- Tests: `tests/Karu.Data.Sqlite.Tests/PlatformMigrationTests.cs`, `PlatformMigrationAcceptanceTests.cs` and their
  PostgreSQL twins (version 3, fresh and upgraded databases; the audit-trail delta wording); `tests/Karu.Data.Sqlite.Tests/NotificationStoreTests.cs`,
  `DeliveryStoreTests.cs` and their PostgreSQL twins (new); `tests/Karu.Data.Providers.Tests/AlterPlanTests.cs` only if
  it pins the platform script list (grep `0002_audit` first).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Platform|FullyQualifiedName~Notification|FullyQualifiedName~Delivery" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Platform|FullyQualifiedName~Notification|FullyQualifiedName~Delivery" && dotnet test tests/Karu.Data.Providers.Tests`,
then the backend gate.

- [x] 2.1 Add the migration scripts. Verify "Fresh database" and "Existing audit tables" (notifications delta) and the
      modified audit-trail scenarios on both providers, every check (link half set, unknown status, `Sent` without
      `sent_at`, `Pending` without `next_attempt_at`, negative attempts, duplicate notification/channel) and that a
      changed checksum of script 3 is refused.
- [x] 2.2 Add `NotificationStore`. Verify insert with deliveries, list newest first with paging and total, unread
      count, `MarkRead` on own row (first time kept on repeat), on another recipient's row (null, unchanged) and
      `MarkAllRead`, 64-bit ids and millisecond UTC times, and that it never commits or opens a connection.
- [x] 2.3 Add `DeliveryStore`. Verify `Due` ordering and limit, `Claim` succeeding once for two competing claims (two
      connections), `MarkSent`, `Retry` and `Fail` transitions, on both providers.
- [x] 2.4 Document the tables. Verify the platform-tables.md section names every column and check of design D5.

## 3. Renderer: notification bell and My notifications page (mocks)

Files:
- `web/src/app/core/metadata.ts` (`AppMeta.notifications`), `web/src/app/core/notifications.ts` (new),
  `web/src/app/app.ts` (bell), `web/src/app/templates/my-notifications.ts` (new), `web/src/app/templates/registry.ts`
  (template `notifications`).
- Tests: `web/e2e/notifications.spec.ts` (new, own mock helpers; do not edit `web/e2e/fixtures.ts`).

Test: `cd web && npm ci && npm run build && npx playwright test e2e/notifications.spec.ts`, then the frontend gate and
the backend gate.

- [x] 3.1 Bell (design D13). Verify "Unread count", "Count refreshed", "No notifications block" (no request made), a
      401 from the unread endpoint hiding the bell, `99+`, and that every existing spec stays green.
- [x] 3.2 Page. Verify "Items", "Nothing yet", "Next page", cards on the mobile project and a table on desktop, and
      "Markup in a record value" (no `img` element).
- [x] 3.3 Links and marking. Verify "Open the record", "Mark one", `Mark all as read` (bell count hidden, rows updated),
      "No detail page", and a failed mark (500 mock) showing the error with the row still unread.

## 4. Model rules for notification rules and the channel binding

Files:
- `src/Karu.Model/Rules/NotificationRules.cs`, `src/Karu.Model/Rules/NotificationBindingRules.cs` (new), registered in
  `src/Karu.Model/Rules/ModelRules.cs`; `src/Karu.Model/Rules/NameRules.cs` (rule names in the KARU505 element-name
  check).
- Do not edit `MetamodelBuilder*.cs` or `Codes.cs` (group 1).
- Tests: `tests/Karu.Model.Tests/NotificationRuleTests.cs`, `NotificationBindingRuleTests.cs` (new) with their fixture
  folders `tests/Karu.Model.Tests/fixtures/notifications-*`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [x] 4.1 Trigger rules (KARU818). Verify "Misspelt event", "Escalation trigger", "Unknown step", an unknown
      approval, `approved` as an approval event, `step` with `completed`, `step` without `approval`, and a qualified
      cross-feature trigger that loads, each with code, position and the design D4 message.
- [x] 4.2 Recipient rules (KARU819). Verify "Approvers of a completed run", "Requester of an event", "Undeclared role",
      `System` and a role in a model without roles.
- [x] 4.3 Placeholder rules (KARU820). Verify "Placeholder through a reference", "Stray brace", a `}` without `{`, a
      misspelt field with did-you-mean, a non-stored computed field, value parts and `id` allowed, an event emitted on
      two entities, and an unemitted event with placeholders.
- [x] 4.4 Binding rules (KARU707) and names. Verify "Default names an unbound channel", "In-app missing from the
      defaults", a repeated default, no `InAppChannel` channel, two `InAppChannel` channels, a rule named like a
      command (KARU505), and run the generic `expected.txt` fixture test.

## 5. SDK channel contract and adapter binding

Files:
- `src/Karu.Extensions.Sdk/Notifications.cs` (new, design D8), `src/Karu.Extensions.Sdk/README.md` ("Notification
  channels": contract, a minimal adapter, the binding line, at-least-once delivery).
- `src/Karu.Extensions/ChannelMatcher.cs`, `ChannelInvoker.cs` (new, design D8/D9); `src/Karu.Model/Extensions/ExtensionLoader.cs`
  (overload with the binding, `ExtensionLoadResult.Channels`); `src/Karu.Cli/Program.cs` (`karu validate` uses the
  overload with `BuildResult.Notifications`).
- Fixture: `tests/Karu.Extensions.Tests/fixtures/channels/` (a model with a binding and an extension project holding
  `CapturingChannel`, an abstract class and a class named `LogChannel`), wired like `fixtures/rowfilters` in the test
  csproj and `Karu.slnx`.
- Tests: `tests/Karu.Extensions.Tests/ChannelContractTests.cs`, `ChannelWireTests.cs`, `ChannelMatcherTests.cs` (new);
  `tests/Karu.Cli.Tests/ChannelValidateTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~Channel"`,
then the backend gate.

- [x] 5.1 SDK types and JSON. Verify "JSON round trip" (null email and link included), `ChannelResult.Failed` needing
      an error text, and that `SdkBoundaryTests` still passes.
- [x] 5.2 `ChannelInvoker`. Verify "Throwing adapter" (type and message, no stack, 1000-char cut), a timeout answer
      after the given timeout with a slow test adapter, and that the adapter receives a message equal after the JSON
      round trip.
- [x] 5.3 `ChannelMatcher` and loader. Verify "Fixture adapter" and "Missing adapter" through `karu validate`, the
      ambiguous, abstract and reserved-name errors positioned in `infra/notifications.yaml`, built-ins needing no
      assembly, and no KARU920 warning for adapter classes.
- [x] 5.4 Document the contract in the SDK README. Verify its example adapter compiles in `ChannelContractTests`.

## 6. Notification service, registries and runtime context

Files:
- `src/Karu.Data/Notifications/NotificationService.cs`, `NotificationText.cs`, `INotificationSignal.cs` (new, design D6);
  `src/Karu.Data/Records/SavePipeline.cs` (only the `Notifications` property); `src/Karu.Data/Approvals/ApprovalRuntimeContext.cs`
  (optional binding and signal, attach the service in `Scope`).
- `src/Karu.Data/Platform/PlatformRegistrySynchronizer.cs` (definitions, channels, switch over the registry tables).
- `src/Karu.Runtime/RuntimeHost.cs` (pass channel names to the synchronizer and the binding to `ApprovalRuntimeContext`;
  nothing else).
- Tests: `tests/Karu.Data.Tests/NotificationTextTests.cs` (new); `tests/Karu.Data.Sqlite.Tests/NotificationServiceTests.cs`,
  `tests/Karu.Data.PostgreSql.Tests/NotificationServiceTests.cs` (new, code-built models, service called in a scope);
  `tests/Karu.Runtime.Tests/RegistrySyncTests.cs` (notification definitions and channels).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~Notification" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~NotificationService" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~NotificationService" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~RegistrySync|FullyQualifiedName~PlatformStartup"`,
then the backend gate.

- [x] 6.1 `NotificationText`. Verify "Decimal and empty value", every field type's text form, value parts, `id`,
      repeated placeholders and text without placeholders.
- [x] 6.2 `NotificationService.Fire`. Verify recipients per kind ("Role member who never signed in", "Nobody to tell",
      approvers given, requester by id, distinct users), one row per recipient with key, text, link and one
      `created_at`, the in-app delivery `Sent` with one attempt and others `Pending` ("Sample deliveries" on a
      code-built model), and that an insert failure propagates (the caller rolls back) on both providers.
- [x] 6.3 Registries. Verify "Rule renamed", "Rule removed", channel rows for the binding (implicit `inApp` without a
      file), idempotent restarts, and the existing approval registry tests unchanged.
- [x] 6.4 Runtime context. Verify standalone services (no context) write no notification and the runtime context
      attaches the service; the full backend gate stays green with no behaviour change for models without rules.

## 7. Triggers in the write pipeline

Files:
- `src/Karu.Data/Events/EventDispatcher.cs`, `src/Karu.Data/Approvals/ApprovalEngine.cs`, `src/Karu.Data/Records/RootSave.cs`,
  `src/Karu.Data/Approvals/ApprovalDecisionService.cs` (wake after commit) (design D7); `src/Karu.Data/Approvals/README.md`
  (where the notification hooks fire).
- Fixture: `tests/Karu.Runtime.Tests/fixtures/notifications/` (catalogue-like model with a two-step approval, an event
  with and without subscribers, a refusing subscriber, rules of every trigger kind, its own extension project wired like
  `fixtures/approval-extensions`).
- Tests: `tests/Karu.Data.Sqlite.Tests/NotificationTriggerTests.cs`, `NotificationRollbackTests.cs` and their PostgreSQL
  twins (new); `tests/Karu.Runtime.Tests/NotificationTriggerApiTests.cs`, `PostgresNotificationTriggerApiTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Notification|FullyQualifiedName~Approval|FullyQualifiedName~Event" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Notification|FullyQualifiedName~Approval|FullyQualifiedName~Event" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Notification|FullyQualifiedName~Approval|FullyQualifiedName~Event"`,
then the backend gate.

- [x] 7.1 Event triggers. Verify "Repricing notifies Sales", "Event without subscribers", rules after subscribers in
      model order, a delete command's event using the record before, nested subscriber events firing their rules,
      and implicit CRUD firing none.
- [x] 7.2 Approval triggers. Verify "Step activation" (on the fixture), `requested` for the second step after a
      decision, the `step` filter, `decided` on approve and on reject, "Completed after approval" (text after the
      completion command), and "Every step skipped".
- [x] 7.3 Rollback. Verify "Rolled-back decision notifies nobody", "Subscriber failure after a notification", a refused
      create, "Insert failure" on both providers, and that the existing approval and subscriber tests are unchanged.
- [x] 7.4 Wake-up. Verify with a test signal that it is woken after each successful commit of `RootSave` and
      `ApprovalDecisionService` and never on a rollback.

## 8. Notifications API and UI metadata

Files:
- `src/Karu.Data/Notifications/NotificationInboxService.cs` (new), `src/Karu.Runtime/NotificationEndpoints.cs` (new),
  `src/Karu.Runtime/RuntimeHost.cs` (register the service, map the endpoints; nothing else), `src/Karu.Runtime/README.md`
  ("Notifications" section: endpoints, privacy, what texts may reveal) (design D11).
- `src/Karu.Ui/NotificationsUi.cs` (new), `src/Karu.Ui/UiMetadata.cs` (`UiNotifications`), `src/Karu.Ui/EffectiveUi.cs`
  (page placement) (design D12).
- Tests: `tests/Karu.Ui.Tests/NotificationUiTests.cs` (new, code-built models); `tests/Karu.Runtime.Tests/NotificationApiTests.cs`,
  `PostgresNotificationApiTests.cs` (new; own fixture folder `fixtures/notifications-inbox/`, rows seeded with
  `NotificationStore`).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet test tests/Karu.Ui.Tests && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~NotificationApi|FullyQualifiedName~Metadata"`,
then the backend gate.

- [x] 8.1 Metadata. Verify "Model without rules" (no key, goldens byte-identical), "Block keys", the page between the
      feature pages and `karu.MyApprovals`, no navigation item, and the start route unchanged, on code-built models
      shaped like the sample ("Sample metadata for a Manager", "Caller without approvals").
- [x] 8.2 List and count. Verify "Private list", "Not signed in" (401 before 400), `unknownParameter`, `invalidPaging`,
      `unread` in the list, `GET /unread`, "Reader without permission" and a definition or entity the model no longer
      has.
- [x] 8.3 Marking. Verify "Another user's notification" (body equal to an unknown id's), malformed ids, repeat
      `read` keeping the first time, "Mark all", and "Template changed later" (stored text listed), on SQLite and
      PostgreSQL.
- [x] 8.4 Document the endpoints in the runtime README. Verify every route and error code of design D11 is named.

## 9. Delivery after commit and log channel

Files:
- `src/Karu.Data/Notifications/DeliveryRunner.cs` (new, design D10); `src/Karu.Runtime/NotificationDeliveryWorker.cs`,
  `LogChannel.cs` (new); `src/Karu.Runtime/RuntimeHost.cs` (ExtensionLoader overload with the binding, LogChannel
  Development check, worker registration, the worker as the context's signal); `src/Karu.Runtime/README.md` (delivery,
  retries, log channel, at-least-once).
- Fixture: `tests/Karu.Runtime.Tests/fixtures/notification-channels/` (a model without `devIdentity` for the Production
  check, and one with roles, rules and an extension project holding `CapturingChannel`, `FlakyChannel`, `FailingChannel`
  and `SlowChannel`), wired in the test csproj and `Karu.slnx`.
- Tests: `tests/Karu.Data.Sqlite.Tests/DeliveryRunnerTests.cs`, `tests/Karu.Data.PostgreSql.Tests/DeliveryRunnerTests.cs`
  (new, injected clock and in-test adapters); `tests/Karu.Runtime.Tests/NotificationDeliveryTests.cs`, `LogChannelTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~DeliveryRunner" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~DeliveryRunner" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~NotificationDelivery|FullyQualifiedName~LogChannel|FullyQualifiedName~ExtensionStartup"`,
then the backend gate.

- [x] 9.1 `DeliveryRunner`. Verify "Recovers on the third attempt", "Gives up", "Two workers", "Channel removed", the
      backoff times, the 5 min lease after a crash between send and result, and "PostgreSQL retries".
- [x] 9.2 Worker and wiring. Verify "Failing adapter" (201, committed, only the delivery records the failure), "Rolled
      back before delivery", a slow adapter not delaying the response, delivery shortly after commit through the wake
      signal, Pending rows resumed after a restart, and "Fixture adapter" delivering through the runtime.
- [x] 9.3 Log channel. Verify "Development log" (captured logger) and "Production start" (exit 2 with the design D10
      message), and that a model without `LogChannel` starts in Production as before.
- [x] 9.4 Document delivery in the runtime README. Verify it states the backoff, the attempt limit, the lease and
      at-least-once delivery.

## 10. Sample, sample tests, smoke tests and docs

Files:
- `samples/backoffice/features/catalogue/catalogue.app.yaml` (`ProductAwaitsApproval`), `samples/backoffice/infra/notifications.yaml`
  (new) (design D14).
- Sample-based tests (grep `samples/backoffice`, `karu.MyApprovals`, `pages`, `Last()`, `infra/` in `tests/` and
  `web/e2e` first; expected: `tests/Karu.Runtime.Tests/SampleUiTests.cs`, `ApprovalMetadataApiTests.cs`,
  `tests/Karu.Cli.Tests/CliTests.cs`, `ApprovalUiCommandTests.cs`, `tests/Karu.Model.Tests/PilotModelTests.cs`,
  `web/e2e/smoke.spec.ts`).
- New: `tests/Karu.Runtime.Tests/SampleNotificationApiTests.cs`.
- Docs: ADR-0027 amendment ("Amended 2026-11-xx with change add-notifications: ..." built scope, `channels:` on rules
  left out for the layer rule, `next_attempt_at`, what stays open), `docs/design/pilot-model/README.md` (Q17 and Q22
  settled as built, Q21 open points, build order step 8 in-app part done),
  `docs/design/karu-phase-3-plan.md` (stage 3.9 status line).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=***;Database=karu" && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet test Karu.slnx`,
then `cd web && npm ci && npm run build && npx playwright test`.

- [x] 10.1 Sample keywords. Verify `karu validate samples/backoffice` exits 0 with no warnings ("Pilot model loads",
      model-loading delta) and "Sample rule loads" and "Sample binding" on the sample.
- [x] 10.2 Sample API tests. Verify on the sample: "Step activation" for manager.dev and admin.dev, "Sample deliveries",
      "Count after a new notification", "Mark all", and that sales.dev gets none.
- [x] 10.3 Fix every sample-based test the change breaks (page lists with `karu.MyNotifications`, the metadata
      `notifications` key, `karu ui` output) with assertions relative to the records the test creates. Verify the
      ui-metadata scenarios "Sample metadata for a Manager" and "Caller without approvals" on the sample.
- [x] 10.4 Smoke test on the real runtime. Verify "Notification on the real runtime": manager.dev creates a product with
      a test-unique SKU, the bell count rises, My notifications shows the row whose text holds that SKU, opening it
      shows the product and marks it read; every existing smoke test stays green.
- [x] 10.5 Docs. Verify the ADR-0027 amendment names what was built and what stays open, and the pilot README and
      phase-3 plan status match the built keywords.

## 11. Integration

- [x] 11.1 Run `openspec validate add-notifications --strict`, the backend gate with `KARU_TEST_POSTGRES` set (no
      PostgreSQL test skipped) and the frontend gate on the merged branch. Verify all pass.
- [x] 11.2 Start the runtime on a copy of a pre-change dev database and on an empty one, for SQLite and PostgreSQL.
      Verify platform migration 3 applies, a new product notifies the signed-in Managers in-app, and the log channel
      writes and marks its deliveries `Sent`.
- [x] 11.3 Walk the review focus of the phase-3 plan: notifications surviving a rollback, users reading or marking
      other users' notifications, message text injected into HTML, adapter failures blocking the business change, the
      rendered message changing with the template, and stale unread counts. Verify each by a named test or a recorded
      manual check.
