# Proposal: add-jobs-and-escalation

## Why

The design plan puts scheduled jobs in the infrastructure model (D13, ADR-0013: Quartz.NET), and ADR-0025 leaves approval
escalation to "a platform job". Neither exists: the runtime has no scheduler, `escalate` on an approval step is a schema
error, and the notification trigger `escalated` is refused with KARU818. Phase 4 stage 4.2 builds both and settles
pilot-model question 19 (what escalation does).

## What Changes

- **`infra/jobs.yaml` (infrastructure model, new schema `schemas/jobs.schema.json`).** `jobs:` keyed by PascalCase job
  name, each with `schedule: { cron }` (Quartz format, leading seconds field, always UTC) and `contract`; `contracts:`
  keyed by contract name, each `{ kind: job, queries: [Feature.Query], commands: [Feature.Command] }`. Load checks
  (new codes KARU710, KARU711): the contract exists and is used, every listed query and command exists, every listed
  command is a custom command with exactly `[System]` permission and is not an approval's `onApproved`/`onRejected`
  command, and the cron expression parses as Quartz parses it (with a hint when the seconds field is missing).
- **Job classes (SDK and extension loading).** A job is a public class deriving from the SDK's `ScheduledJob`, named
  like its contract, in an extension project. `karu validate` and the runtime refuse a missing, ambiguous or unusable
  class (new code KARU933). The class gets a `JobContext` that runs only the queries and commands its contract lists:
  queries through the normal query engine with the row filter applied for the caller `System`, commands through the
  normal command engine as `System` (rules, calculations, handlers, audit, events, subscribers and notifications all
  apply), each command in its own transaction. Any other name fails the run.
- **Scheduler (runtime).** Quartz.NET with its in-memory store, started only when the model has a job or an escalating
  approval step. A job never overlaps itself; a run missed while the host was down, or while the previous run was still
  going, is not caught up (stated limit). The job set is applied through one reschedule operation, used at startup and
  ready for Development hot reload (ADR-0010), which is itself not built yet.
- **Run history (platform table `karu_job_run`, platform migration 4, SQLite and PostgreSQL).** One row per run: job,
  started, finished, status (`Running`, `Succeeded`, `Failed`), error summary (at most 1000 characters) and the running
  model commit. A row left `Running` by a stopped host is marked `Failed` at the next start.
- **`escalate` on approval steps (application model; settles pilot-model question 19).** `escalate: { after: <ISO 8601
  duration in days, hours and minutes, at least PT1M>, to: { role } }`. Checked at load (new code KARU821): a declared
  role other than `System`, different from the step's own role, and allowed to read the approval's entity. The step
  snapshots `after`, the role and its due time when it becomes active.
- **Escalation (platform job `karu.ApprovalEscalation`, every minute).** For each active step past its due time that has
  not escalated, in one transaction per step under the write gate: the escalation role's persisted users who are not
  already approvers of the step get extra assignments (the original approvers keep theirs), the step is marked
  escalated, the approval audit gets an `Escalated` entry (actor `System`), and the `escalated` notification rules fire.
  It happens at most once per step. An escalation approver's approval decides the step alone; rejections end the run
  as before; the `any`, `all` and `atLeast` rules count the original assignments only. A step whose role has nobody to
  add is not escalated and is tried again on the next run. Runs started under another model commit are not escalated.
  Escalation reads due times from the platform tables, so after downtime it catches up on the first run.
- **Notifications.** The approval event `escalated` becomes a trigger (lifting KARU818's refusal) with an optional
  `step`; `to: { approvers: true }` on `escalated` means the users the escalation added. A rule on `escalated` for an
  approval none of whose steps escalates is KARU818.
- **Clock.** Escalation due times, job run times and approval activation and decision times read `TimeProvider`; tests
  use a hand-written test clock.
- **Platform migration 4 changes existing platform tables:** new nullable escalation columns on `karu_approval_step`,
  a `source` column (`Approver` or `Escalation`, default `Approver`) on `karu_approval_assignment`, and `Escalated` in the
  `karu_approval_audit` action check (a table rebuild on SQLite). Existing rows keep their values; it runs once at
  startup like migrations 1 to 3. No application migration.
- **Test helpers.** `ExtensionTestHost` runs a job class against a fake job context limited to its contract's names,
  with canned query rows and command results.
- **Sample.** `infra/jobs.yaml` with `NightlyPremiumRefresh` (`0 0 2 * * ?`) bound to `RefreshPremiumFlags`, which reads
  `Catalogue.ActiveProducts` and runs a new System command `Catalogue.RefreshPremium` per product so the stored
  `premium` flag is recalculated with the current `IsPremium` code; `ManagerReview` of `ProductApproval` escalates
  after `P2D` to Admin; a notification rule `ProductApprovalOverdue` on `escalated` tells the added approvers; a new dev
  user `owner.dev` with role Admin only; Admin may read products.
- **Packages:** `Quartz` 4.7.3 (Apache-2.0), in `Karu.Model` (cron check, compile assets private) and `Karu.Runtime`.
  `Quartz.Extensions.Hosting` is not added: from 4.0 it is an empty package, its hosting types live in `Quartz`. No
  other NuGet or npm package.
- Not included: Quartz's persistent store and clustering, catching up missed runs, ports or settings in jobs, job
  parameters, manual job triggers over the API, a job-run admin page or API, run-history retention, reassignment and
  delegation, repeated or multi-level escalation, escalation to a resolver, and any renderer change.

## Capabilities

### New Capabilities

- `scheduled-jobs`: the job binding file, job contracts and their load checks, job classes, the job context, the
  scheduler (UTC, no overlap, no catch-up, reschedule), run history, and the built-in escalation job's schedule.

### Modified Capabilities

- `approvals`: `escalate` becomes legal and is checked at load; step snapshots, escalation, escalation approvers'
  decisions, eligibility and the sample's escalating step.
- `notifications`: the `escalated` trigger and its recipients; the notification-table scenarios no longer pin the last
  platform migration.
- `model-loading`: the folder layout includes `infra/jobs.yaml`, validated against its schema.
- `extension-sdk`: the job base class and context, and test helpers for jobs.
- `audit-trail`: writes of job commands have actor `System` without a user.
- `platform-records`: platform migration 4 and the escalation snapshots.

## Impact

Relies on ADR-0013 (Quartz.NET), ADR-0025 (approvals; escalation by a platform job, one transaction per escalation),
ADR-0027 (approval events as notification triggers), ADR-0010 (hot reload in development, restart in production),
ADR-0028 (subscribers in the write transaction) and ADR-0021 (both dialects). Settles pilot-model question 19 as
decided in the Phase 4 plan.

Models touched: the infrastructure model (`infra/jobs.yaml`), the application model (`escalate`, the `escalated`
trigger) and platform tables (`karu_job_run`, escalation columns). No UI-model keyword, no renderer change.

Affected code: `schemas/app.schema.json`, new `schemas/jobs.schema.json`; `src/Karu.Metamodel` (job binding, step
escalation, notification event); `src/Karu.Model` (loader, builder, rules, codes, extension loader, cron check);
`src/Karu.Extensions.Sdk` (job types); `src/Karu.Extensions` (job matcher); `src/Karu.Extensions.Testing` (fake job
context); `src/Karu.Data` (job runner and context, run store, System command path, escalation service, approval
engine, eligibility, audit actor); `src/Karu.Data.Sqlite`, `src/Karu.Data.PostgreSql` (platform migration 4);
`src/Karu.Runtime` (Quartz host, startup, clock); `src/Karu.Cli` (`karu validate`); `samples/backoffice`; docs (ADR-0013,
ADR-0025 and ADR-0027 amendments, pilot-model README, platform-tables.md, runtime and SDK READMEs).
