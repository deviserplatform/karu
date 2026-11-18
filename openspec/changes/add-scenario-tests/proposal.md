# Proposal: add-scenario-tests

## Why

Phase 5.2 and pilot build step 9 need BAs to prove application behaviour without writing test code. ADR-0017's YAML scenarios are still only a pilot sketch; the extension unit-test helpers do not execute a model against a migrated database.

## What Changes

- Recognise optional `features/<f>/<f>.scenarios.yaml`, preserving source positions, and ship `schemas/scenarios.schema.json` using ADR-0011's shared draft-07 subset. No file means no scenarios; no application, UI or infrastructure keyword becomes legal.
- Validate all scenario entity, field/value-part/child-collection, command/input, approval-step/state, dev-user and role names during `karu validate`, with a new positioned scenario diagnostic code.
- Insert `given` entity rows directly, resolving unique-value references and nested children, without rules, events, audit, notifications or approvals. Refuse platform Approval/Notification fixtures; approvals must start through `when`.
- Execute ordered command, create, update, delete, approve and reject steps through the existing engines with explicit dev-user or synthetic-role callers. Preserve permissions, row filters, rules, handlers, events, approval transactions, notifications and audit.
- Provide `karu test <folder> [feature]`: an isolated, fresh migrated SQLite database per scenario, prebuilt extension output only, a fixed `TimeProvider`, Development connector bindings, no scheduled jobs, and deterministic pass/fail reporting with file:line and expected/actual. Any failure exits 1.
- Match each expected entity row against exactly one live record on only its listed fields; support approval step states, stored notification recipients/messages, final-step rule/field refusals and forbidden outcomes.
- Add executable catalogue/customer scenarios and correct the pilot orders examples (remove seeded approvals, incomplete setup, per-step `results` and unsupported live/deleted assertions). The full pilot remains a design target, not a runnable sample.
- As explicitly approved during proposal clarification, extend the existing sample ProductApproval from ManagerReview to ManagerReview then FinanceReview, both `any`, and keep publication after both. Include the necessary Finance read permission, sample tests, browser flows, metadata expectations and docs; keep existing Manager escalation behaviour local to that step.
- As explicitly approved, resolve scalar selectors across eligible unique fields, requiring exactly one distinct live target, and provision all devIdentity users plus deterministic synthetic users for the roles used by each scenario before execution.

## Capabilities

### New Capabilities

- `scenario-tests`: scenario documents, name validation, isolated execution, data setup, engine actions, assertions, reporting, CLI selection and executable examples.

### Modified Capabilities

- `model-loading`: recognise and schema-check the exact optional per-feature scenario filename without a stray-file warning; preserve existing layout and schema-version behaviour.
- `approvals`: update the sample's approval-gated publication and escalation examples for the explicitly approved two-step ProductApproval.
- `ui-metadata`: update sample-derived approval step/label expectations and Finance visibility without adding any UI keyword or metadata shape.

## Impact

Relies on ADR-0015 (name resolution), ADR-0017 (scenario tests), ADR-0022 (live rows and soft delete), ADR-0025 (approval decisions), ADR-0027 (notification storage), ADR-0011 (schema subset), and ADR-0028 (same-transaction subscribers, amending approval transaction wording).

Models touched: a new separate scenario-document kind only; no application, UI or infrastructure model keyword changes. Existing application declarations in the backoffice sample change only to demonstrate two existing approval steps. No migration/model-snapshot change is needed for that definition change; platform registry synchronisation uses the migrated test database.

Affected areas: Karu.Model loading/schema/diagnostics; a dedicated scenario runner using Karu.Data engines and the SQLite provider; Karu.Cli dispatch/output; existing extension-loading and identity/connector composition seams as needed; schema embedding/editor mapping; targeted unit/integration/CLI tests; sample-based backend/browser tests and authoring docs. Reuse Karu.Extensions.Testing only where its JSON/value conventions fit: do not replace normal engine execution with fakes. No new NuGet or npm package, network-dependent identity provider, frontend feature, PostgreSQL scenario runner, jobs, CI/governance stage, or new DSL. Backend regression gates still run PostgreSQL tests with KARU_TEST_POSTGRES set.
