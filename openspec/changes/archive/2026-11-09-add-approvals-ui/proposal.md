# Proposal: add-approvals-ui

## Why

add-approvals-engine made approvals work, but only through the API: a Manager must call
`/api/approvals/pending` and `/api/approvals/{id}/decision` with curl or a test helper. ADR-0025 promises approvers a
platform page "My approvals" and an Approvals list on each record, where they decide with a comment. Phase 3 stage 3.6
asks for exactly that, with no new YAML keyword.

## What Changes

- **Metadata (computed defaults, ADR-0007).** `GET /api/metadata` and `karu ui` gain:
  - a platform page `karu.MyApprovals` (template `approvals`, route `approvals`, title "My approvals"). It appears,
    with a navigation group "Approvals" after every feature group, when the model declares an approval that the
    caller could be asked to decide (a role step whose role the caller holds, any resolver step, or a caller with
    every role).
  - an `approvals` block on every detail page whose entity has an approval definition: the definitions and their
    step labels, the decision buttons (Approve, Reject) with a comment input, the status labels and the column
    labels. The renderer computes nothing.
  - Labels have keys (ADR-0018): `karu.pages.MyApprovals`, `karu.navigation.approvals`, `karu.approvals.*`,
    `<feature>.approvals.<Approval>` and `<feature>.approvals.<Approval>.steps.<Step>`.
  - `entity` becomes optional on page metadata: the platform page has none. Every entity page keeps it.
- **API.**
  - New `GET /api/approvals/record/{feature}/{entity}/{id}`: every approval run on one record, newest first, with
    its steps, each assignment's approver name, status, comment and decision time, and `canDecide` for the
    caller's own decidable assignments. It needs the same read permission as the record.
  - `GET /api/approvals/pending` items gain `display`, the target record's display text, so My approvals can label
    its record links. **BREAKING** only for clients that check the exact key set; no key is removed.
- **Renderer** (compiled Angular templates, theme tokens only, ADR-0008):
  - a My approvals template with paging, a record link per row, cards on a phone and a table from `md`;
  - an Approvals list on the detail template;
  - an approve/reject dialog with an optional comment, reusing the existing input dialog and form rules. After a
    decision, the list and the record reload.
- **Sample.** `samples/backoffice` stays as it is (ProductApproval, one Manager step). Its docs and the real-runtime
  smoke tests switch from API-only approval to the browser.
- No new UI YAML keyword and no schema change. No new npm or NuGet package. Not included: bulk decisions,
  notifications, delegation, reassignment, Admin cancel, escalation.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `approvals`: the record approvals API, `display` on pending items, and sample docs that use the browser.
- `ui-metadata`: the My approvals platform page and its navigation group, the detail-page `approvals` block, and how
  `karu ui` shows both.
- `web-renderer`: the My approvals page, the record Approvals list, the decision dialog, and smoke tests that approve
  through the browser. Two existing smoke scenarios still say "Publish product"; they now describe approval.

## Impact

Relies on ADR-0007 (computed default UI: the server computes every approvals label and block, and `karu ui` prints
the same function's output), ADR-0008 (compiled templates, theme CSS variables, no CSS classes in metadata),
ADR-0024 (buttons follow state and role: decision buttons appear only for decidable assignments, as `canDecide`
says) and ADR-0025 (My approvals and the record Approvals list). It also follows ADR-0018 (label keys) and ADR-0012
(dev identity sign-in).

Models touched: the UI model only, through computed defaults (no UI file keyword). The application model and the
infrastructure model are not changed. The application model still never references the UI.

Affected code: `src/Karu.Ui` (metadata types, effective UI), `src/Karu.Data/Approvals` (record read service, pending
display), `src/Karu.Runtime` (approval endpoints), `web/src/app` (types, approvals client, three templates), and
`web/e2e` (fixtures, three new specs, smoke). Docs: `src/Karu.Runtime/README.md`, ADR-0025 "More Information",
`docs/design/pilot-model/README.md`. Tests that assert the sample's navigation as a single group now see the extra
Approvals group for Manager callers and the unrestricted CLI; they are updated in the group that adds it.
