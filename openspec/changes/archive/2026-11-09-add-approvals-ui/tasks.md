# Tasks: add-approvals-ui

## Dependency overview

```text
wave 1:  1 Approval read APIs (backend)    2 Approvals metadata (backend)    3 Renderer contract and My approvals (web)
wave 2:  4 `karu ui` output (after 2)    5 Record Approvals list (after 3)
wave 3:  6 Decision dialog (after 5)
wave 4:  7 Sample docs and real-runtime Playwright (after 1, 2, 4, 6)
wave 5:  8 Integration only (after 7)
```

Dependencies: 1, 2 and 3 are independent. 4 after 2. 5 after 3. 6 after 5. 7 after 1, 2, 4 and 6. 8 after 7.

The groups in one wave own disjoint files and test files, so they can run in parallel worktrees. Groups 3, 5, 6 and 7
run the Playwright gate, and each is the only web group of its wave. Groups 1, 2 and 4 run the backend gate only. The
parent runs both gates after every merged wave. Group 3 tests against mocks, and design D2/D4 pin the contract,
so it does not wait for groups 1 and 2. Group 2 edits two smoke assertions it cannot run; the parent's frontend gate
after wave 1 verifies them.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change. Do not edit anything under
  `openspec/`.
- Add no NuGet or npm package. Add no UI YAML keyword, schema change, theme token or platform migration.
- Commit as `add-approvals-ui: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full suite
  green, not only its own project. PostgreSQL cases must run, not skip.
- Frontend gate, for groups 3, 5, 6 and 7: `cd web && npm ci && npm run build && npx playwright test` (both viewport
  projects; the WSL `.pw-libs` workaround in `playwright.config.ts` applies).
- `samples/backoffice` stays unchanged in every group. Earlier groups test new behaviour on code-built models, their
  own fixtures or mocks.
- Metadata JSON must hold no CSS class names; templates use only the theme tokens in `web/src/styles.css`.
- Give `dotnet test`, the Playwright run and git merges a timeout of 600 s. They are slow on /mnt/d.

## 1. Approval read APIs: record approvals and pending `display`

Files:
- `src/Karu.Data/Approvals/ApprovalRecordService.cs` (new), `src/Karu.Data/Approvals/ApprovalEligibility.cs` (new),
  `src/Karu.Data/Approvals/ApprovalRepository.cs` (`DefinitionsForEntityType` only),
  `src/Karu.Data/Approvals/ApprovalPendingService.cs` (`Display`), `src/Karu.Data/Approvals/README.md`.
- `src/Karu.Runtime/ApprovalEndpoints.cs` (new route), `src/Karu.Runtime/ApiEndpoints.cs` (make `NotFound`,
  `Refused`, `ParseId`, `RecordNotFound` internal; nothing else), `src/Karu.Runtime/RuntimeHost.cs` (register the
  service only), `src/Karu.Runtime/README.md` (API sections "My pending approvals" and a new "Approvals on a record").
- Tests: `tests/Karu.Runtime.Tests/ApprovalRecordApiCases.cs`, `ApprovalRecordApiTests.cs`,
  `PostgresApprovalRecordApiTests.cs` (new; reuse `ApprovalPendingApiFixture.cs` patterns without editing it unless a
  helper is missing), `tests/Karu.Runtime.Tests/ApprovalPendingApiCases.cs` (key set plus `display`). Grep
  `tests/Karu.Runtime.Tests` for other exact pending-item key assertions before finishing.
- Do not edit `src/Karu.Ui`, the CLI or `web/`.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~ApprovalRecord|FullyQualifiedName~ApprovalPending" && dotnet test tests/Karu.Data.Tests`,
then the backend gate.

- [x] 1.1 Add `display` to pending items per design D5 (display text read in the same read transaction after
      paging). Verify in `ApprovalPendingApiCases` on both providers: the exact key set now includes `display`, the
      value equals the target's display text (also for a reference display field), and totals/paging are unchanged
      (approvals "Private paged list").
- [x] 1.2 Add `ApprovalEligibility` and `ApprovalRecordService` per design D4: one read snapshot, live-record check,
      requests of every definition registered for the entity type (including removed definitions), newest first,
      ordered steps and assignments, display names, explicit nulls, and `canDecide`. Verify in
      `ApprovalRecordApiCases` on SQLite and PostgreSQL the scenarios "Two runs on one product", "Record without
      approvals", "Own pending assignment", "Role revoked", plus a removed-definition run still listed and a
      Skipped/Waiting step with `assignments: []`.
- [x] 1.3 Map `GET /api/approvals/record/{feature}/{entity}/{id}` with the error order of design D4. Verify "No read
      permission", "Deleted record", "Not signed in", an unknown entity 404, an invalid id 404, `?x=1` 400
      `unknownParameter`, and that no request writes a row (compare platform table counts before and after).
- [x] 1.4 Add the parity test of design D4: for one fixture state with several users and steps, the assignments with
      `canDecide: true` on each record equal that user's pending-list items for the record. Document both endpoints
      with curl examples in `src/Karu.Runtime/README.md` and the service in `src/Karu.Data/Approvals/README.md`.

## 2. Approvals metadata in the effective UI

Files:
- `src/Karu.Ui/UiMetadata.cs` (design D2 records; `UiPage.Entity` optional; `UiPage.Approvals`),
  `src/Karu.Ui/ApprovalsUi.cs` (new), `src/Karu.Ui/EffectiveUi.cs` (`Compute` appends the platform page and group,
  `DetailPage` adds the block, `Visible`/`EntityOf` skip pages without entity; nothing else).
- Tests: `tests/Karu.Ui.Tests/ApprovalUiTests.cs` (new, code-built models),
  `tests/Karu.Runtime.Tests/ApprovalMetadataApiTests.cs` (new, sample runtime).
- Sample-based assertions that the new group or page breaks, and only those: the Manager navigation assertion in
  `tests/Karu.Runtime.Tests/SampleUiTests.cs` (`Assert.Single(...navigation...)` near "Pilot navigation"), any
  whole-model sample navigation/page-list assertion in `tests/Karu.Cli.Tests/CliTests.cs`, `UiCommandTests.cs`,
  `SystemUiCommandTests.cs` (grep `navigation` and `pages` there; feature-scoped and warehouse runs stay as they
  are), and in `web/e2e/smoke.spec.ts` the manager.dev start test's `nav-group` and `navLinks` expectations (now
  `Catalogue`, `Approvals` and the six items plus `My approvals`). Grep `smoke.spec.ts` for other `navLinks(` and
  `nav-group` expectations of Manager or Admin sessions.
- Golden `tests/Karu.Ui.Tests/golden/product-metadata.json` comes from a code-built model without approvals and
  must stay byte-identical. Do not edit `src/Karu.Cli`, `src/Karu.Runtime` or `web/src`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~ApprovalMetadata|FullyQualifiedName~SampleUi" && dotnet test tests/Karu.Cli.Tests`,
then the backend gate.

- [x] 2.1 Add the design D2 types and make `UiPage.Entity` optional without changing the JSON of any entity page.
      Verify that `DefaultUiTests.Serialises_to_golden_json` still passes unchanged and that `ApprovalUiTests` checks
      the platform page has no `entity` key.
- [x] 2.2 Build the My approvals page and the `Approvals` group per design D3. Verify in `ApprovalUiTests`: "Manager
      metadata" on a code-built copy of the sample approval, "Warehouse sees no My approvals", "Resolver step",
      "Model without approvals", the unrestricted caller, the start route unchanged, and the page and group last.
- [x] 2.3 Build the `approvals` block contents per design D2: definition and step labels, decisions with the comment
      input, statuses in order, column labels, `detailPage` absent without read permission. Verify "Product approval
      labels", "Decisions with a comment", "My approvals columns", and two definitions on one entity in declaration
      order.
- [x] 2.4 Add the detail-page block to computed and declared detail pages. Verify "Product detail approvals", "Brand
      detail without approvals", "Warehouse still sees the record list", a declared detail page override, and that
      `ComputeFeature` keeps the block but has no platform page.
- [x] 2.5 Verify on the sample runtime in `ApprovalMetadataApiTests`: manager.dev's body has the page, group and
      ProductDetail block, warehouse.dev's has only the block, and two sessions with equal roles get equal bodies.
      Update the sample-based assertions listed above. Run the backend gate; state in the report that the smoke edits
      wait for the parent's frontend gate.

## 3. Renderer contract and the My approvals page

Files:
- `web/src/app/core/metadata.ts` (design D6 metadata types; `entity?: string`), `web/src/app/core/approvals.ts`
  (new: API body types for pending, record and decision, and `ApprovalsClient`), `web/src/app/templates/my-approvals.ts`
  (new), `web/src/app/templates/registry.ts` (`approvals` entry).
- Guards for the now-optional `entity` only, in `web/src/app/templates/list-template.ts`, `detail-template.ts` and
  `form-template.ts`.
- Tests: `web/e2e/fixtures.ts` (metadata option `approvals` that adds `karu.MyApprovals`, the `Approvals` group and
  the ProductDetail block exactly as design D2; a `pending` mock for `/api/approvals/pending` that pages and records
  requests), `web/e2e/my-approvals.spec.ts` (new).
- Do not edit `web/e2e/smoke.spec.ts` or `action-dialogs.ts`.

Test: `cd web && npm ci && npm run build && npx playwright test e2e/my-approvals.spec.ts`, then the full frontend
gate, then the backend gate.

- [x] 3.1 Add the metadata and API body types (all of them; later groups only consume) and `ApprovalsClient`. Verify
      that `npm run build` passes with strict templates and that every existing spec still passes with metadata that
      has no `approvals` (no request to any approvals endpoint, no `Approvals` group).
- [x] 3.2 Add `MyApprovalsTemplate` per design D6 with paging, total, cards below `md` and a table from `md`. Verify
      "Pending items", "Nothing waiting" and "Next page" in both viewport projects, and that the `My approvals` nav
      item is marked current on `/approvals`.
- [x] 3.3 Add record links and the fallback for unknown definitions. Verify "Open the record" and "Unknown
      definition", plus a 401/500 from the pending endpoint showing its message, and no horizontal scrolling at 390 px.

## 4. `karu ui` output for approvals

Files:
- `tests/Karu.Cli.Tests/ApprovalUiCommandTests.cs` (new), `tests/Karu.Runtime.Tests/SampleUiTests.cs` (the manager.dev
  "Same as the runtime" case next to the existing warehouse.dev one; grep for it first), `src/Karu.Cli/Program.cs`
  (help text line for `ui` only, if it lists what the output holds).
- Docs: `docs/adr/0007-computed-default-ui.md` "More Information" (one amendment line: the platform page and the
  detail block are computed defaults), the effective-UI section of `src/Karu.Runtime/README.md` (or the README that
  documents `karu ui`; grep `karu ui` first).
- Do not edit `src/Karu.Ui`. A needed fix there goes back to group 2's owner (the parent).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~ApprovalUiCommand" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~SampleUi"`,
then the backend gate.

- [x] 4.1 Verify on the sample "Manager in the CLI", "Warehouse in the CLI", "Feature output", and `karu ui
      samples/backoffice` without `--user` (unrestricted: page and group present).
- [x] 4.2 Verify "Same as the runtime for a Manager": the CLI JSON for manager.dev equals the runtime's metadata body
      for a manager.dev session apart from `modelCommit`, the same way as the existing warehouse.dev case.
- [x] 4.3 Document the approvals output of `karu ui` and amend ADR-0007's "More Information". Check that the
      documented command prints what the docs say.

## 5. Record Approvals list on the detail page

Files:
- `web/src/app/templates/record-approvals.ts` (new), `web/src/app/templates/detail-template.ts` (render
  `<karu-record-approvals>` below the sections when the page has `approvals`; expose a reload method for group 6).
- Tests: `web/e2e/fixtures.ts` (a `recordApprovals` mock for `/api/approvals/record/catalogue/Product/<id>` with
  builders for requests, steps and assignments), `web/e2e/record-approvals.spec.ts` (new).
- Do not edit `my-approvals.ts`, `core/*` or `smoke.spec.ts`.

Test: `cd web && npm ci && npm run build && npx playwright test e2e/record-approvals.spec.ts e2e/detail.spec.ts`, then the
full frontend gate, then the backend gate.

- [x] 5.1 Render requests, steps and assignments per design D6 with labels from the block and status badges from the
      fixed map. Verify "Rejected then pending" in both viewport projects, two steps with one Skipped (`assignments:
      []`), and an empty comment shown as empty, not as `null`.
- [x] 5.2 Verify "No approvals metadata" (no request sent), the empty state for `items: []`, a 403/404 from the record
      endpoint showing its message without breaking the record form, and that existing `detail.spec.ts` cases pass
      unchanged.
- [x] 5.3 Show raw definition and step names for requests not in the block's definitions (removed definitions,
      design D3). Verify with a mock request of `Catalogue.OldReview`.

## 6. Decision dialog

Files:
- `web/src/app/templates/approval-decision.ts` (new `DecisionButtons`), `web/src/app/templates/my-approvals.ts`
  (buttons per row; reload per design D7), `web/src/app/templates/record-approvals.ts` (buttons on `canDecide`
  assignments only; emits `decided`), `web/src/app/templates/detail-template.ts` (reload record and list on
  `decided`; only this wiring).
- Tests: `web/e2e/fixtures.ts` (a decision mock that records bodies and can answer 200, 403, 409 or 422 per
  assignment), `web/e2e/approval-dialog.spec.ts` (new).
- Reuse `InputDialog`, `buildForm`, `applyServerErrors` and `intentClass` unchanged; do not edit `action-dialogs.ts`
  or `form-fields.ts`.

Test: `cd web && npm ci && npm run build && npx playwright test e2e/approval-dialog.spec.ts e2e/my-approvals.spec.ts e2e/record-approvals.spec.ts`,
then the full frontend gate, then the backend gate.

- [x] 6.1 Add `DecisionButtons` and wire them into both templates. Verify "Only own assignment", "Approve with a
      comment", "Reject without a comment", "Comment too long" and "Cancel" (button and Escape) in both viewport
      projects, with keyboard-only operation (Tab to the button, Enter, type, Enter to submit).
- [x] 6.2 Implement design D7 reloads. Verify "Approved row leaves My approvals", "Record follows the approval" (mock
      returns the record Active after the decision), going back a page when the last row of page 2 is decided, and
      no optimistic removal while the request is in flight.
- [x] 6.3 Verify error handling: "Already decided" (409), a 403 `forbidden`, a 422 `invalidComment` placed under the
      comment, and a 409 `modelChanged` message. After closing, the list reloads.

## 7. Sample docs and real-runtime Playwright

Files:
- `web/e2e/smoke.spec.ts` (new browser approval tests; switch "product lifecycle" to approve in the record's
  Approvals list; keep `decide()` from `fixtures.ts` where a test only needs an Active product).
- Docs: `src/Karu.Runtime/README.md` (sample walkthrough: replace "There is no approval page in the renderer" and the
  API-only notes with browser steps; keep the curl path), `docs/adr/0025-multi-step-approvals.md` ("More
  Information": UI built by add-approvals-ui, with the record-list visibility choice of design D1),
  `docs/design/pilot-model/README.md` (approvals build-table row), `web/README.md` (template list, if it has one).
- Do not edit `samples/backoffice`, `web/src/app` or any C# file.

Test: `cd web && npm ci && npm run build && npx playwright test e2e/smoke.spec.ts`, then the full frontend gate, then
the backend gate.

- [x] 7.1 Add a smoke test: manager.dev creates a product with a unique SKU, opens `My approvals` from the
      navigation, finds its row by display text (paging per design D8), follows the record link, approves with
      comment `Ready` in the dialog, and sees status Active, the progress at Active and the assignment Approved with
      `Ready`. Verify it in both viewport projects.
- [x] 7.2 Add a reject smoke test from the record's Approvals list: comment `Not ready`, product stays Draft, the
      request shows Rejected with the comment, and the row is gone from My approvals. Switch "Product lifecycle end
      to end" to approve in the Approvals list. Check that "Views end to end" still holds as rewritten. Verify
      warehouse.dev sees the product's Approvals list but no `My approvals` item and no decision buttons.
- [x] 7.3 Update the docs listed above. Check that the README walkthrough's curl commands still match the API and
      that `rg "no approval page|API-only" src docs web` finds no stale claim.

## 8. Integration only

Files: none, except fixes the parent assigns back to the owning group.

Test: the backend gate, the frontend gate, `openspec validate add-approvals-ui --strict`, and
`export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice`.

- [x] 8.1 Run the backend gate with `KARU_TEST_POSTGRES` set. Verify there are no failures and no skipped PostgreSQL
      approval cases.
- [x] 8.2 Run the frontend gate twice in a row (the shared smoke database must not make the second run flaky).
      Verify both viewport projects pass both times.
- [x] 8.3 Run `karu ui samples/backoffice --user manager.dev` and `--user warehouse.dev`, and compare their output
      with the ui-metadata delta scenarios. Validate the sample and the change. Check that `git status` shows no
      change under `samples/backoffice`.
