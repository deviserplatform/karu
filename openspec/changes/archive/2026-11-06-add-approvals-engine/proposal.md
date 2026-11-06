# Proposal

## Why

Commands currently permit a single authorized caller to publish a record immediately. ADR-0025 requires sequential, traceable approval decisions that cannot leave the record published when completion, auditing, or event subscribers fail.

## What Changes

- Introduce generic platform approvals on SQLite and PostgreSQL: `karu_user`, `karu_entity_type`, `karu_approval_definition`, `karu_approval_request`, `karu_approval_step`, and `karu_approval_assignment`, following `docs/design/platform-tables.md`. Add minimal append-only `karu_approval_audit` storage for approval actions and their completion-command work; general CRUD auditing remains deferred.
- Apply versioned platform SQL migrations and synchronize model registries at runtime startup, separately from application migrations. Retain historical registry rows; add registry-only entity and approval-definition `renamedFrom` hints that preserve IDs without renaming application tables.
- Persist dev identities on first successful sign-in only. Resolve role steps from already-signed-in users who currently hold that role; snapshot assignments at activation and recheck role eligibility on decision. Empty or insufficient eligible sets fail and roll back activation.
- Add `approvals:` with `on`, `trigger: { enters }`, ordered named steps, role or C# resolver approvers, `rule: any | all | { atLeast: n }`, optional structured `when`, and completion commands with `$comment` input binding. Add the `approverResolver` contract through the SDK, JSON invoker, loader, generator, and test helpers.
- Add `[System]` as a reserved, platform-only custom-command permission, never a user role, including when ordinary access checks are disabled. Cancel pending approvals when their record leaves the trigger state or is soft-deleted.
- List the signed-in user's pending assignments and accept approve/reject decisions with comments. Serialize competing decisions and record mutations; decision, progression, completion command, audit, and command event/subscriber writes commit once or all roll back.
- Store the starting `model_commit`; after a different model commit is deployed, reject decisions with `409 modelChanged`, retain the pending request, and still permit cancellation by leaving the trigger state.
- **BREAKING (sample behavior):** a new Product entering its default Draft state starts a Manager approval; `PublishProduct` remains Draft → Active but becomes system-only. A Manager must sign in before products can be created. Update sample-dependent assertions and API-driven test setup without adding renderer features.
- No escalation keyword or Quartz (Phase 4), delegation, reassignment, notifications/delivery, approval renderer, OIDC adapter, general workflow DSL, new NuGet/npm packages, or business-table rename support.

## Capabilities

### New Capabilities

- `platform-records`: versioned platform storage, persisted identities, durable registries and registry-only rename preservation.
- `approvals`: application declarations, step execution, resolver eligibility, atomic decisions and audit, cancellation, pending/decision API, and the publication sample.

### Modified Capabilities

- `access-control`: platform-only System permission and persisted sign-in identities, preserving existing session JSON.
- `model-loading`: registry-only rename hints; keep business-table renames unsupported.
- `metamodel`: immutable resolved approval definitions, resolver kind and registry rename hints.
- `extension-loading`: resolver declaration, usage tracking and implementation diagnostics.
- `extension-sdk`: resolver bases, JSON results and generated typed contract support through the existing invoker.
- `commands`: distinguish ordinary command fixtures from the now approval-gated sample and exclude System commands from user actions.
- `ui-metadata`: correct the sample's Manager action expectations when publication becomes System-only; no new UI behavior or renderer work.

## Impact

Relies on ADR-0012, ADR-0022, ADR-0025 and pilot-model questions 15, 16 and 18, with ADR-0028's same-transaction subscribers. Also follows ADR-0002 (conditions), ADR-0003/0021 (SQL abstraction/dialects), ADR-0005 (JSON extension boundary), ADR-0006 (migrations), ADR-0018 (traceability), ADR-0023 (commands) and the platform-tables design. The clarified identity, audit, rename and model-upgrade decisions are recorded in design.md.

Models touched: application model/schema and immutable metamodel; infrastructure dev identity is consumed through a runtime adapter with no new identity YAML keys. No new UI model grammar or renderer implementation; only obsolete sample UI command configuration and sample-dependent tests may be adjusted for the permission change. Platform SQL scripts are runtime-owned and do not alter application snapshots or existing catalogue DDL.

Affected areas: `schemas/app.schema.json`; `src/Karu.Metamodel`, `src/Karu.Model`, `src/Karu.Extensions.Sdk`, `src/Karu.Extensions.Generator`, `src/Karu.Extensions.Testing`, data/provider projects and runtime startup/session/API wiring; sample and focused backend tests. Existing packages suffice. Implementation is split into small dependency-ordered groups, with sample changes last and full backend gates between waves.
