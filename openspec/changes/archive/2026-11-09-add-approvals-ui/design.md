# Design: add-approvals-ui

## Context

See proposal.md for the motivation and the delta specs for behaviour. Current anchors:

- `EffectiveUi` (`src/Karu.Ui/EffectiveUi.cs`) computes every page and navigation group for a `Caller`. The runtime
  caches one `/api/metadata` body per role set (`MetadataCache` in `ApiEndpoints.cs`), and `karu ui` calls the same
  function (`src/Karu.Cli/Program.cs`, `Ui`). `UiPage.Entity` is `required` today, and every page belongs to a
  feature.
- add-approvals-engine shipped `GET /api/approvals/pending` (`ApprovalPendingService`, items without record text) and
  `POST /api/approvals/{assignmentId}/decision` (`ApprovalEndpoints.cs`, `ApprovalDecisionService`). No API returns
  the history of one record. `ApprovalRepository` already reads requests by definition and record, steps by request,
  assignments by step, and registry rows. `PlatformUserStore` reads users. `RecordReader.Display` gives a record's
  display text inside a transaction.
- The sample declares `Catalogue.ProductApproval` on Product (trigger Draft, one step `ManagerReview`, role Manager).
  The dev users are `manager.dev` (Manager, Sales) and `admin.dev` (Admin, Manager), who can approve, and
  `warehouse.dev`, `sales.dev`, `support.dev` and `finance.dev`, who cannot.
- Renderer: templates are picked by name (`web/src/app/templates/registry.ts`). `RecordActions` with
  `ConfirmDialog`/`InputDialog` (`action-dialogs.ts`) builds a dialog from `RecordActionMeta.input` with the form
  rules and places 422 errors on fields. Theme tokens live in `web/src/styles.css`: primary scale, surface, canvas,
  ink, muted, line, link, danger, danger-soft. e2e tests either mock the API (`web/e2e/fixtures.ts`, `mockApi`) or
  run against the real runtime (`smoke.spec.ts` via `serve.sh`, one shared database for both viewport projects).
  `fixtures.ts` `decide()` approves through the API today.

## Goals / Non-Goals

Goals: the server computes every label, block and visibility decision (ADR-0007). The renderer only draws metadata
and API data with compiled templates and theme tokens (ADR-0008). A decision button appears only where the server
would accept the decision, apart from races (ADR-0024). Existing pages, routes, start route and API keys keep their
meaning.

Non-goals: new UI YAML keywords or schema changes; per-feature overrides of the approvals UI; bulk decisions;
notifications; delegation, reassignment, Admin cancel or escalation; new theme tokens; new npm/NuGet packages; new
platform tables or migrations; changing the sample's approval definition.

## Decisions

### D1. Choices settled while planning

The planning clarify timed out, so the recommended option was taken for each. Please review them:

1. **Who sees the record Approvals list:** any signed-in persisted user who may read the record sees every run,
   step, approver name, status and comment (ServiceNow-like history). Rejected: participants plus Admin only, which
   needs a new "participant" rule and hides why a record is still Draft from its readers; and hiding other people's
   comments, which defeats the "steps, approvers, status, comments" list requested. The pending-list privacy rule
   (no other users' assignments or comments) is unchanged.
2. **Record link text:** pending items gain `display`, the record's display text. Rejected: "Product 7" built
   from the entity label and id, which needs no API change but is hard to scan.
3. **Placement:** a platform navigation group `Approvals` after every feature group. The start route is unchanged
   because the first item stays first. Rejected: a header link, which would need a second metadata channel for
   header items.
4. **Sample:** ProductApproval stays as it is. Multi-step and multi-run display is tested on code-built models
   and mocks. The sample group changes docs and real-runtime smoke tests only. Rejected: a Finance step for prices
   of 1000.00 or more, which would change engine behaviour for every smoke test that creates such a product.

### D2. Metadata contract (pinned)

New C# records in `src/Karu.Ui/UiMetadata.cs`, serialised with the existing `JsonOptions` (camelCase, nulls
omitted):

```csharp
public sealed record UiApprovalStep(string Name, UiLabel Label);
public sealed record UiApprovalDefinition(string Name, UiLabel Label, string Entity, IReadOnlyList<UiApprovalStep> Steps)
{ public string? DetailPage { get; init; } }
public sealed record UiApprovals(string DataEndpoint, UiLabel Title, IReadOnlyList<UiField> Columns,
    IReadOnlyList<UiApprovalDefinition> Definitions, IReadOnlyList<UiRecordAction> Decisions,
    IReadOnlyList<UiEnumValue> Statuses);
// UiPage: `Entity` loses `required` and becomes `string?`; new `UiApprovals? Approvals`.
```

The My approvals page, as a Manager receives it:

```json
{ "name": "karu.MyApprovals", "template": "approvals", "route": "approvals",
  "title": { "key": "karu.pages.MyApprovals", "text": "My approvals" }, "isDefault": true,
  "dataEndpoint": "/api/approvals/pending",
  "approvals": {
    "dataEndpoint": "/api/approvals/pending",
    "title": { "key": "karu.pages.MyApprovals", "text": "My approvals" },
    "columns": [
      { "field": "record", "label": { "key": "karu.approvals.columns.record", "text": "Record" }, "type": "string" },
      { "field": "definition", "label": { "key": "karu.approvals.columns.definition", "text": "Approval" }, "type": "string" },
      { "field": "stepName", "label": { "key": "karu.approvals.columns.stepName", "text": "Step" }, "type": "string" },
      { "field": "requestedAt", "label": { "key": "karu.approvals.columns.requestedAt", "text": "Requested" }, "type": "datetime" } ],
    "definitions": [ { "name": "Catalogue.ProductApproval",
      "label": { "key": "catalogue.approvals.ProductApproval", "text": "Product approval" },
      "entity": "Catalogue.Product", "detailPage": "ProductDetail",
      "steps": [ { "name": "ManagerReview",
        "label": { "key": "catalogue.approvals.ProductApproval.steps.ManagerReview", "text": "Manager review" } } ] } ],
    "decisions": [
      { "name": "Approved", "label": { "key": "karu.approvals.approve", "text": "Approve" }, "intent": "primary",
        "input": [ { "field": "comment", "label": { "key": "karu.approvals.comment", "text": "Comment" }, "type": "string", "maxLength": 2000 } ] },
      { "name": "Rejected", "label": { "key": "karu.approvals.reject", "text": "Reject" }, "intent": "danger",
        "input": [ { "field": "comment", "label": { "key": "karu.approvals.comment", "text": "Comment" }, "type": "string", "maxLength": 2000 } ] } ],
    "statuses": [ { "value": "Pending", "label": { "key": "karu.approvals.status.Pending", "text": "Pending" } } ] } }
```

`statuses` holds, in this order: Pending, Waiting, Active, Approved, Rejected, Skipped, Cancelled. These are the
request, step and assignment statuses together, each with key `karu.approvals.status.<Status>` and text equal to the
value. The navigation group is
`{ "label": { "key": "karu.navigation.approvals", "text": "Approvals" }, "items": [ { "label": <page title>, "page": "karu.MyApprovals" } ] }`.

A detail page's block has `dataEndpoint` `/api/approvals/record/<feature folder>/<Entity>` (folder from
`EntityDef.Feature`, never by lowercasing the qualifier), title `karu.approvals.title` / `Approvals`, columns
`approver` (string), `status` (enum, `values` = `statuses`), `comment` (string), `decidedAt` (datetime) with keys
`karu.approvals.columns.<field>` and texts `Approver`, `Status`, `Comment`, `Decided`, the same `decisions` and
`statuses`, and the definitions `on` that entity in declaration order.

Definition `entity` is the qualified model name (`Catalogue.Product`), the form the approval APIs return.
Definition and step labels use `Naming.LabelText`, keyed `<feature>.approvals.<Name>` and
`<feature>.approvals.<Name>.steps.<Step>` (ADR-0018). `detailPage` is `<Entity>Detail` when the caller may read the
entity, otherwise absent. Decisions reuse `UiRecordAction`, so the renderer's input dialog works unchanged. No
value in the block is a CSS class. Intents are semantic, and the renderer maps intents and status values to its
compiled classes.

Rejected: putting the approvals into a new top-level metadata key. Every renderer feature is a page or lives on a
page today, so routes, titles and the access rules keep working.

### D3. Visibility, order and the CLI

A new internal static class `src/Karu.Ui/ApprovalsUi.cs` builds both blocks, keeping `EffectiveUi.cs` edits small:

- **My approvals visible** when `model.Approvals` is not empty and any step is a resolver step, the caller is
  `Caller.Unrestricted`, or the caller holds the role of some role step. It depends only on roles, so the
  role-set `MetadataCache` key still holds. The `approvals` definitions list every current definition.
- `Compute` appends the page after every feature page and the group after every feature group. `ComputeFeature`
  adds neither (a platform page belongs to no feature) but keeps the detail-page blocks. `Envelope` is unchanged,
  so the start route stays the first feature item. Only a caller who sees no feature page starts on `approvals`.
- **Detail block** on every detail page (computed or declared, built in `DetailPage`) whose entity has at least one
  definition. Whoever sees the page sees the block. Historical requests of removed definitions are still returned
  by the record API. The renderer shows raw names for them (D7).
- The page name is `karu.MyApprovals` and the route is `approvals`. Feature page names must be PascalCase
  (KARU305), so a dotted name can never collide. Feature routes always have two or more segments
  (`<feature>/...`), so a one-segment route cannot collide either. Rejected: reserving `MyApprovals` with a new
  KARU404 rule, which adds a model rule for a name that a dotted name avoids.
- The platform page has no `entity`, and `EffectiveUi.Visible`/`EntityOf` are not called for it. JSON of every
  entity page is unchanged.

The CLI needs no code change: `karu ui` prints `EffectiveUi.Compute`/`ComputeFeature`. Only tests and docs change
(group 4).

### D4. Record approvals API

`GET /api/approvals/record/{feature}/{entity}/{id}` in `ApprovalEndpoints.cs`, served by a new
`src/Karu.Data/Approvals/ApprovalRecordService.cs` (`For(Caller, EntityDef, long id)` → `ApprovalRecordResult?`,
null when the record is not live). The checks run in this order. The first three reuse the data API's helpers
(`NotFound`, `Refused`, `ParseId`, `RecordNotFound` in `ApiEndpoints.cs` become `internal`):

1. Unknown feature/entity → 404, as the data API answers.
2. Not a signed-in persisted identity → 401 `unauthenticated` `Sign in to use this application.` (the same
   `ApprovalDecisionException(Unauthenticated)` as pending). With access checks on, the access gate has already
   answered 401.
3. No read permission → 403 `forbidden` with the data API's message.
4. Any query parameter → 400 `unknownParameter` `Unknown approval query parameter '<name>'.`
5. Invalid id, missing or soft-deleted record → 404, as GET /api/data answers.

This order puts the 401 before the 403, so callers learn nothing about permissions before they authenticate, and
the 404 for an unknown entity matches the data API. The service opens one `BeginReadTransaction` snapshot. It
checks the record with `RecordReader` (live only), resolves the entity's registry id with `FindEntityType`, reads
every definition row with that entity type id (new `ApprovalRepository.DefinitionsForEntityType`, a `PlatformQuery`
on `EntityTypeId`, already allowlisted), and reads `Requests(definitionId, recordId)` for each. Results are ordered
by requestedAt descending, then id descending. Steps come by step number and assignments by id. Requester and
approver names come from `karu_user.display_name`. One record has few runs, so the response is unpaged. Storage
failures map to the existing 500 `approvalFailed`.

```json
{ "items": [ { "requestId": 8, "definition": "Catalogue.ProductApproval", "status": "Pending",
  "requestedAt": "2026-11-08T10:00:00.000Z", "completedAt": null, "requestedBy": "manager.dev", "modelCommit": "3f9c…",
  "steps": [ { "stepNo": 1, "stepName": "ManagerReview", "status": "Active", "rule": "any",
    "activatedAt": "2026-11-08T10:00:00.000Z", "completedAt": null,
    "assignments": [ { "assignmentId": 12, "approver": "manager.dev", "status": "Pending", "comment": null,
      "decidedAt": null, "canDecide": true } ] } ] } ] }
```

Nulls are written explicitly. Waiting and Skipped steps have `assignments: []`. Times are UTC ISO-8601 with
milliseconds, as in the pending API. `definition` is the current registry qualified name, so renamed definitions
show their new name.

`canDecide` uses one C# predicate, new `src/Karu.Data/Approvals/ApprovalEligibility.cs`. The predicate is true when
the assignment's approver is the caller's persisted user, the assignment is Pending, its step Active and its request
Pending, and either the step snapshot is Role and the caller's current configured roles include `approver_role`, or
the snapshot is Resolver and the subject is still configured. Read permission was checked in step 3. A
model-commit mismatch does not clear `canDecide`: the pending list shows those items too, and the decision answers
409 `modelChanged` (the dialog shows it). A parity test checks that, for the same state, the assignments with
`canDecide: true` on a record are exactly the pending-list items for that record.

### D5. `display` on pending items

`ApprovalPendingItem` gains `Display` (string), serialised as `display`. After the page is read, the service resolves
each item's entity with `model.FindEntity(item.Entity)` and calls `RecordReader.Display` in the same read
transaction. The pending query already restricts to live, readable, current entities, so the entity always resolves.
That is at most 100 small reads per page. A batched read per entity type is a later optimisation and changes no
contract. `ApprovalPendingApiCases` pins the key set and gains `display`.

### D6. Renderer structure

- `web/src/app/core/metadata.ts`: `ApprovalStepMeta`, `ApprovalDefinitionMeta`, `ApprovalsMeta`, `PageMeta.approvals?`,
  and `PageMeta.entity` becomes optional (`entity?: string`). Entity templates read it with a guard. The types of
  the API bodies (`PendingItem`, `PendingPage`, `RecordApprovals`, `RecordApprovalRequest`, `RecordApprovalStep`,
  `RecordApprovalAssignment`, `DecisionResult`) live in new `web/src/app/core/approvals.ts`, together with
  `ApprovalsClient` (`pending(endpoint, page, size)`, `forRecord(endpoint, id)`, `decide(assignmentId, decision,
  comment)`). The decision URL `/api/approvals/<id>/decision` is an API convention in the client, as
  `commandEndpoint` is for commands. Group 3 owns all of these types; later groups only consume them.
- `templates/my-approvals.ts` (`MyApprovalsTemplate`, registered as `approvals`): page title, total, cards below
  `md` and a table from `md`, previous/next paging with `size=25`, an empty state `No approvals are waiting for
  you.`, and a load error from the API's `errors[].message`. The record link is
  `routerLink` to the detail page route with `:id` replaced by `recordId`.
- `templates/record-approvals.ts` (`RecordApprovals`, used by `detail-template.ts` below the sections): one block per
  request with its definition label and status badge, then per step its label and status, then an assignment table
  (cards on a phone) with the block's columns. Empty state: `No approvals on this record.`
- `templates/approval-decision.ts` (`DecisionButtons`): one button per decision for one assignment. It opens the
  existing `InputDialog` with a form from `buildForm(decision.input)` and posts through `ApprovalsClient`. It
  places 422 field errors with `applyServerErrors` and shows other messages through the dialog's `errors`. It emits
  `decided` on 200 and `closed` after an error once the dialog closes. It reuses `intentClass`.
- Status badge classes are a fixed map in the template code (Pending/Active → primary-50/primary-700, Approved →
  primary-600/on-primary, Rejected → danger-soft/danger, Waiting/Skipped/Cancelled → canvas/muted). The map is keyed
  by status value, not taken from metadata, and it adds no theme token.
- Unknown definition or step (D3, historical): show `item.definition` and `item.stepName` raw, with no link.
- Test ids, for the specs: `approvals-page`, `approvals-total`, `approval-row` (table) / `approval-card` (phone),
  `approval-record-link`, `approvals-empty`, `approvals-next`, `approvals-prev`, `record-approvals`,
  `approval-request`, `approval-step`, `approval-assignment`, `record-approvals-empty`, `decision-<Name>`, and
  the existing `input-dialog`, `input-submit`, `input-cancel`, `input-errors`, `field-comment`.

### D7. Reload after a decision

On 200, My approvals reloads its current page. If that page is now empty and is not page 1, it goes back one page.
The detail template reloads the record (fields, progress, `_actions` buttons) and the Approvals list, because a
completion may change the state. On an error the dialog stays open with the messages. When the user then closes it,
the owner reloads, because 403/404/409 mean the list is stale. The renderer never removes a row optimistically.

### D8. Tests

- Backend: `ApprovalUiTests` (Karu.Ui) on code-built models: role step, resolver step, two definitions on one
  entity, a model without approvals, unrestricted vs Sales vs Manager, feature-scoped output, label keys, entity
  absent on the platform page. Runtime `ApprovalMetadataApiTests` on the sample: Manager vs Warehouse bodies.
  Record API cases run on both providers through a shared cases class, as the pending tests do.
- Mocked Playwright (`my-approvals.spec.ts`, `record-approvals.spec.ts`, `approval-dialog.spec.ts`) uses
  `fixtures.ts` options. They cover today's metadata without `approvals` (no requests, no nav group) as well.
- Real-runtime smoke: the shared database already holds many undecided Draft products from earlier tests in both
  viewport projects, and the pending list is ordered oldest first. The My approvals smoke test therefore finds its
  own row by its unique SKU-based display text, pressing `approvals-next` until it appears (bounded by the total),
  and never asserts a global count or emptiness. Record-level tests open their own product directly.

### D9. Sample and docs

The sample YAML is unchanged. Group 7 replaces "There is no approval page in the renderer" and the API-only notes
in `src/Karu.Runtime/README.md` with browser steps, keeping the curl examples as the API path. It adds a line to
ADR-0025 "More Information" (UI built in add-approvals-ui) and updates the approvals row of the pilot-model README
build table. The `fixtures.ts` `decide()` helper stays for tests that only need an Active product.

## Risks / Trade-offs

- [Readers see approvers' comments] → the D1.1 choice, called out for review; a later role rule could narrow it
  without changing the block or route.
- [Extra navigation group breaks sample-based single-group assertions] → group 2 updates exactly those assertions;
  the start route is unchanged.
- [Button shown but decision refused by a race or a model change] → the dialog shows the server's message and the
  list reloads (D7); the server stays the authority.
- [N+1 display reads on pending pages] → at most 100 per page inside one read snapshot; batching is a later
  optimisation.
- [Unpaged record history] → runs per record are few (one per trigger entry); paging can be added with optional
  parameters later.
- [Smoke tests on a shared database] → find rows by the test's own unique text and page through (D8).
- [`entity` optional in metadata] → only the platform page omits it; entity templates guard and the contract tests
  pin entity pages unchanged.

## Migration Plan

No database or model migration. Deploy the runtime and the web build together. Clients that check the pending
item key set exactly must accept `display`. Rollback is a redeploy of the previous binaries and web build; no data
is written by this change.

## Implementation slices

Eight groups (tasks.md): 1 approval read APIs; 2 approvals metadata; 3 renderer contract and My approvals page;
4 `karu ui` output; 5 record Approvals list; 6 decision dialog; 7 sample docs and real-runtime Playwright; 8
integration only. Waves: (1, 2, 3), (4, 5), (6), (7), (8).
