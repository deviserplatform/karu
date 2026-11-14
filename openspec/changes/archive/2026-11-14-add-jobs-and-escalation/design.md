# Design: add-jobs-and-escalation

## Context

See proposal.md for the why. What exists today:

- **No scheduler, no hot reload.** `src/Karu.Runtime/RuntimeHost.cs` builds the app once; the only hosted service is
  `NotificationDeliveryWorker` (a `BackgroundService` on `TimeProvider`). Extensions load into non-collectible
  `AssemblyLoadContext`s (`ExtensionAssemblyLoader`), and nothing watches files. ADR-0010's Development hot reload is
  decided but not built.
- **Infra files** follow one pattern: `ModelLoader` reads `infra/notifications.yaml` and `infra/connectors.yaml` into
  `LoadedModel`, validates them with `SchemaCheck`, `MetamodelBuilder.<File>.cs` builds a `Karu.Metamodel.Infra.*Def`
  kept off `AppModel` (layer boundary test), and `ExtensionLoader.Load(loaded, model, notifications, connectors)` matches
  classes by simple name (`ChannelMatcher`, `PortAdapterMatcher`; KARU928, KARU931).
- **Contracts in the application model** are matched by `[KaruContract]`; a class whose attribute names an undeclared
  contract is KARU916. Job contracts live in the infrastructure model, so they cannot use that attribute or grow
  `ContractKind` (two-way ternaries in `SchemaMap`, `ContractMatcher` would mis-map a new kind).
- **Approvals** (`src/Karu.Data/Approvals`): `ApprovalEngine.Activate/Decide` create Waiting step snapshots, activate one
  step (`TransitionStep` Waiting→Active, `AddAssignment` per user), count `Required(rule, assignments.Count)` and
  notify through the private `Notify`. Times come from `DateTime.UtcNow` (`ApprovalEngine.UtcNow`,
  `ApprovalStateHooks`), not from the pipeline's `TimeProvider`. Eligibility is checked in three places:
  `ApprovalEligibility.CanDecide` (record API), `ApprovalDecisionService.RequireAuthorization` and the pending-list SQL
  built from `ApprovalPendingQuery(ApproverId, CurrentRoles, ...)` in `src/Karu.Data.SqlKata/PlatformQueryCompiler.cs`.
  Role users are `PlatformUserStore.ForRole(role, IApproverDirectory)`: configured dev users who have signed in.
- **Writes** go through `RootSave.Execute` (write gate `dialect.BeginWriteTransaction(connection, 5 s)` when the runtime
  context is present). `SavePipeline.Run` lets a scope with `PlatformOrigin` run System-only commands;
  `ApprovalDecisionService.Complete` additionally requires `PlatformOrigin.AuditCorrelation == request.Id`.
  `WriteAudit.Append` writes `System` only for a trusted scope with an approval correlation.
- **Platform tables**: `karu_approval_audit.action` and `karu_approval_assignment.status` are SQL `CHECK` lists;
  `karu_approval_assignment` has `UNIQUE(step_id, approver_id)`. Platform migrations are embedded per provider
  (`migrations/<dialect>/000N_*.sql`, `Scripts` in `*PlatformSql.cs`), applied by `PlatformMigrationRunner` in one
  initialization transaction. `PlatformQueries.cs` allowlists tables and columns; `PlatformRange` exists.
- **Notifications**: `ApprovalNotificationEvent { Requested, Decided, Completed }`; `NotificationRules` reports
  `escalated` as "not built yet" (KARU818) and allows `approvers` only with `requested` (KARU819).
- **Sample**: `ProductApproval` has one step `ManagerReview` (role Manager, rule any). admin.dev holds Admin and Manager,
  so it already gets the ManagerReview assignment. Product read is `[Sales, Warehouse, Support, Manager]`.
- **Packages**: `Quartz` 4.7.3 is the current release (Apache-2.0, net10.0). From 4.0 the hosting API
  (`AddQuartzHostedService`, `QuartzHostedService`) lives in `Quartz`; `Quartz.Extensions.Hosting` 4.7.3 is an empty
  package. Quartz 4 takes a `TimeProvider` (`q.UseTimeProvider`), replacing 3.x's static `SystemTime`. Its dependencies
  are `Microsoft.Extensions.*` 10.0 packages, already in the ASP.NET Core shared framework the runtime uses.
- **SQLite probe** (python sqlite3 3.53, scratch dir): inside one transaction with `foreign_keys=ON`, `ALTER TABLE ADD
  COLUMN ... NOT NULL DEFAULT 'Approver' CHECK(...)` works on a table with rows, a column `CHECK` may name another
  column, and rebuilding `karu_approval_audit` (create new, copy with ids, drop, rename, recreate index) passes
  `PRAGMA foreign_key_check` because no table references it; `AUTOINCREMENT` continues above the copied ids.
- Free diagnostic codes: 710–799, 821–899, 933 onwards (910 is free but sits in the YAML-side range).

## Goals / Non-Goals

**Goals:** jobs declared and checked at load as completely as connector bindings; one execution path for job queries
and commands that is the normal engine with `System` as the actor; jobs that cannot overlap or run twice after a
reschedule; escalation that happens at most once per step, inside one transaction with its audit and notifications, on
both dialects; every time Karu computes comes from one `TimeProvider`, so tests drive it with a test clock.

**Non-Goals:** Quartz's persistent store and clustering; catch-up of missed runs; Development hot reload itself; job
parameters, ports or settings in jobs; triggering jobs or reading run history over the API or in the renderer;
run-history retention; reassignment, delegation, repeated or multi-level escalation; escalation to a resolver; any
renderer or UI-model change.

## Decisions

### D1. Choices made for this change (please review)

The clarify round timed out, so the recommended option was taken for each question:

1. **Hot reload.** Build one reschedule operation (`JobScheduleApplier.Apply`, D12) that replaces the job set on a
   running scheduler and is used at startup; Development hot reload stays a later change that will call it. Rejected:
   building a minimal hot reload here (file watcher, model rebuild, collectible extension contexts: a change of its own
   with ADR-0010's unload rules), and dropping rescheduling (the next change would have to retrofit job identity).
2. **Packages.** `Quartz` 4.7.3 only. Rejected: `Quartz` and `Quartz.Extensions.Hosting` 3.22.10 (static `SystemTime`,
   so no per-scheduler test clock) and adding the empty 4.7.3 shim (a reference with no content).
3. **Sample escalation.** Add dev user `owner.dev` with roles `[Admin]` and add Admin to Product read. admin.dev keeps
   `[Admin, Manager]`, so the sample also shows "original approvers keep theirs". Rejected: changing admin.dev (many
   tests and smoke steps use it as a Manager), escalating to Finance (finance.dev cannot read products either, and
   Finance is the pilot's second approval role).
4. **Nobody to add.** The step is not escalated and is tried on every run; a warning is logged once per step per host
   run. `escalated` therefore always means someone new was asked. Rejected: marking it escalated with no assignments
   (an Admin who signs in later would never be asked).
5. **Sample job.** `NightlyPremiumRefresh` → contract `RefreshPremiumFlags`: reads `Catalogue.ActiveProducts`, runs the
   new System command `Catalogue.RefreshPremium` on each row. The command's handler `RecalculatePremium` changes
   nothing, so the platform recalculates the stored `premium` flag with the current `IsPremium` code (useful after a
   calculation change). Each run writes one audit `Command` entry per product, with a `premium` change only when it
   differs.

Decided here without asking (low stakes, reversible before apply):

6. **Job classes are matched by simple name** (class `RefreshPremiumFlags` deriving from `ScheduledJob`), like channels
   and adapters, not by `[KaruContract]` (KARU916 would refuse a contract name the application model does not declare).
7. **Contract lists are the grant.** A job's query needs no read permission entry (System holds none and no role list
   may name System); row filters still apply with the caller `Caller(null, {"System"})`. A listed command needs exactly
   `[System]` (KARU710) and may not be an approval's `onApproved`/`onRejected` command, so a job can never publish a
   product without its approval.
8. **Approvals started by a job command** fail with `approvalUnavailable` (no persisted requester; `requested_by` is
   NOT NULL). Stated limit; a later change may give System a platform user.
9. **Built-in escalation job** `karu.ApprovalEscalation` (dotted platform name, never a PascalCase job name), cron
   `0 * * * * ?`, scheduled when any current step declares `escalate`. It records a `karu_job_run` row only when it
   escalated a step or failed, so the table is not filled with 1 440 empty rows a day. At most 100 due steps per run,
   oldest due first; the rest wait one minute.
10. **Escalation durations** accept `P<d>D`, `PT<h>H`, `PT<m>M` and combinations (`P1DT12H`), at least PT1M (the job
    runs once a minute). Years, months and weeks are refused (calendar-dependent or not read by
    `XmlConvert.ToTimeSpan`), seconds too (below the job's resolution). The canonical text is stored with the step.
11. **Escalation role checks** (KARU821): declared, not System, not the step's own role, and allowed to read the
    approval's entity when access checks are on (otherwise every escalation approver would get 403 on decide).
12. **Assignments the escalation adds** are users of the role who hold no assignment on the step
    (`UNIQUE(step_id, approver_id)` stays). A user who is both an original and an escalation candidate keeps the
    original assignment only.
13. **Counting.** `Required(rule, n)` uses the original (`source = 'Approver'`) assignments only. One approval with
    `source = 'Escalation'` approves the step. When the step is approved, every other pending assignment of either
    source is Cancelled, as today.
14. **Stale runs.** A request whose `model_commit` differs from the running commit is not escalated: its decisions
    would answer `modelChanged`, so new approvers could not act. An Admin cancels such runs as today.
15. **Run rows.** `error_summary` is `<ExceptionType>: <message>` (innermost `AggregateException` member), cut to 1000
    characters; a refused command is not an error. Rows left `Running` are failed at startup before the scheduler
    starts, with `The host stopped during the run.`
16. **No overlap** is enforced twice: Quartz `[DisallowConcurrentExecution]` on the one Quartz job class (per
    `JobKey`, and the key survives rescheduling), and a per-job-name `SemaphoreSlim` in `JobRunner` (a fire that finds
    the job busy is skipped and logged, no row). Misfire instruction "do nothing" on every cron trigger: no catch-up.
17. **Cron check at load uses Quartz's own parser** (`Quartz.CronExpression.ValidateExpression`), so `karu validate` and
    the scheduler cannot disagree. `Karu.Model` references `Quartz` with `PrivateAssets="compile"`; only
    `JobRules.cs` uses it. Rejected: a hand-written validator (parity risk on `?`, `L`, `W`, `#`).
18. **Jobs are asynchronous, the engines are not.** `ScheduledJob.Run(JobContext)` returns `Task`; context calls are
    synchronous (they call the synchronous services) and run on the Quartz worker thread, never inside a transaction
    of the job's own.

### D2. Schemas

- `schemas/app.schema.json`, approval step (`definitions.approval.properties.steps.items.properties`): add
  `escalate: { type: object, properties: { after: { type: string, minLength: 1 }, to: { type: object, properties:
  { role: { $ref: #/definitions/role } }, required: [role], additionalProperties: false } }, required: [after, to],
  additionalProperties: false, description: "Overdue step: after this ISO 8601 duration (days, hours, minutes) the
  role's users are added as approvers (ADR-0025)." }`. The duration form is checked by KARU821 (better message).
- New `schemas/jobs.schema.json`: top level `{ jobs: { type: object, additionalProperties: #/definitions/job },
  contracts: { type: object, additionalProperties: #/definitions/jobContract } }`, `additionalProperties: false`.
  - `job`: `{ schedule: { type: object, properties: { cron: { type: string, minLength: 1 } }, required: [cron],
    additionalProperties: false }, contract: { type: string, pattern: ^[A-Z][A-Za-z0-9]*$ } }`, `required: [schedule,
    contract]`, `additionalProperties: false`.
  - `jobContract`: `{ kind: { enum: [job], description: "job contracts take kind: job" }, queries: #/definitions/names,
    commands: #/definitions/names }`, `required: [kind]`, `anyOf: [{ required: [queries] }, { required: [commands] }]`,
    `additionalProperties: false`. `names`: array, `minItems: 1`, items `{ type: string, minLength: 1 }` (qualified
    form checked by KARU710 with a suggestion).
  - Names (job and contract keys) are checked for PascalCase by KARU305 (element names keyed in a map).
- `SchemaCheck.Jobs` embedded like the others; `SchemaKeywordTests` expects eight files.
- Tests that used `escalate` as the forbidden step key (`tests/Karu.Model.Tests/ApprovalRuleTests.cs` around line 359,
  `ApprovalSchemaTests.cs` around line 51) switch to `delegate: { to: { role: Admin } }`, which stays out of scope.

### D3. Metamodel and builder

- `src/Karu.Metamodel/ApprovalDef.cs`: `ApprovalStepDef` gains a last optional parameter `ApprovalEscalationDef?
  Escalate = null`; `ApprovalEscalationDef(TimeSpan After, string AfterText, string Role)` refuses `After <
  1 min`, an empty role and `System`. `ApprovalDef.Escalates` (any step has `Escalate`).
- `src/Karu.Metamodel/NotificationDef.cs`: `ApprovalNotificationEvent.Escalated`, appended last so existing integer
  values never shift. Exhaustive switches get an explicit arm.
- `src/Karu.Metamodel/Infra/JobBindingDef.cs` (new): `JobBindingDef(IReadOnlyList<JobDef> Jobs,
  IReadOnlyList<JobContractDef> Contracts)` with `Empty`, `FindJob`, `FindContract`; `JobDef(Name, string Cron,
  string Contract)`; `JobContractDef(Name, IReadOnlyList<string> Queries, IReadOnlyList<string> Commands)` (qualified
  names, declaration order). Kept off `AppModel`; the layer boundary test covers it. `JobBindingDef.EscalationJob =
  "karu.ApprovalEscalation"`, `EscalationCron = "0 * * * * ?"`.
- `ModelLoader`: `LoadedModel.Jobs` (`infra/jobs.yaml`, optional), validated with `SchemaCheck.Jobs`.
- `MetamodelBuilder` (step `escalate`: `after` parsed with `System.Xml.XmlConvert.ToTimeSpan` only when it matches
  the D1.10 pattern, otherwise the step is built without it and the rule reports) and `MetamodelBuilder.Jobs.cs`
  (`BuildResult.Jobs`, never null; `Empty` without the file; names resolved to qualified form as written).
- Group 1 adds every code of D4 to `Codes.cs`.

### D4. Diagnostics

| Code | Constant | Where | Messages |
| --- | --- | --- | --- |
| KARU710 | `JobReference` | `contract` value, list item, contract key (warning) | `No job contract 'RefreshPremiumFlag' is declared in infra/jobs.yaml (did you mean 'RefreshPremiumFlags'?).` / `Job contract 'Cleanup' is not used by any job.` (warning) / `No query 'Catalogue.ActiveProduct' exists (did you mean 'Catalogue.ActiveProducts'?).` / `No command 'Catalogue.RefreshPremiums' exists (did you mean 'Catalogue.RefreshPremium'?).` / `Names in infra/jobs.yaml are written Feature.Name (did you mean 'Catalogue.ActiveProducts'?).` / `A job runs commands as System, so Catalogue.DiscontinueProduct needs exactly [System] permission; it has [Manager].` / `Catalogue.PublishProduct completes Catalogue.ProductApproval; only the approval may run it.` / `Catalogue.CreateProduct is a kind: create command; a job runs custom commands only.` / `Catalogue.ActiveProducts is listed twice.` |
| KARU711 | `JobSchedule` | `cron` value | `'0 2 * * *' is not a Quartz cron expression: Quartz cron starts with a seconds field (seconds minutes hours day-of-month month day-of-week [year]); did you mean '0 0 2 * * ?'?` / `'0 0 25 * * ?' is not a Quartz cron expression: <Quartz's message>.` |
| KARU821 | `ApprovalEscalation` | `after` value, `role` value | `'P1M' is not an escalation delay: write an ISO 8601 duration in days, hours and minutes of at least PT1M, for example P30D or PT4H.` / `Role 'Admn' is not declared in app.yaml; declared roles: Sales, ...` / `System is not a role people hold; name an application role.` / `ManagerReview already asks Manager; escalation must name another role than the step's approvers.` / `Finance may not read Catalogue.Product, so its approvers could not decide; add Finance to Product's read permission or escalate to another role.` |
| KARU933 | `JobClass` | contract key in `infra/jobs.yaml` | `No class 'RefreshPremiumFlag' deriving from ScheduledJob was found in the extension projects (did you mean 'RefreshPremiumFlags'?).` / `'RefreshPremiumFlags' is found in Catalogue.Extensions and Customers.Extensions; rename one.` / `RefreshPremiumFlags must be a public, non-abstract class with a public parameterless constructor.` / `RefreshPremiumFlags could not be created: <message>` |

Suggestion for a five-field cron: prefix `0 `; then if day-of-week is `*` make it `?`, else if day-of-month is `*` make
that `?` (Quartz needs one of them to be `?`).

Changed messages: KARU818 `'x' is not an approval event; use requested, decided, escalated or completed.` / `step
applies to requested, decided and escalated only.` / `No step of ProductApproval escalates; add escalate to a step
(ManagerReview) to notify on escalated.` / with a step: `ManagerReview does not escalate; escalated applies to steps
with escalate (none in ProductApproval).` (list the escalating steps when there are some). KARU819 `Approvers are told
only when a step asks them; use approvers with event requested or escalated.` Reused: KARU305 for job and contract
names.

Run-time messages (job run summaries, `JobUsageException`): `RefreshPremiumFlags may not run Catalogue.PublishProduct;
its contract lists the commands Catalogue.RefreshPremium.` / `... may not read Catalogue.AllProducts; its contract
lists the queries Catalogue.ActiveProducts.` (`lists no queries` when empty) / `Page size must be from 1 to 100.`
Escalation log line (warning, once per step): `Step {StepId} ({Approval}.{Step}) is overdue, but no signed-in user with
role {Role} can be added; escalation is tried again on the next run.`

### D5. SDK (group 2)

`src/Karu.Extensions.Sdk/Jobs.cs`:

```csharp
public abstract class ScheduledJob { public abstract Task Run(JobContext context); }
public abstract class JobContext
{
    public abstract string Job { get; }            // job name in infra/jobs.yaml, e.g. NightlyPremiumRefresh
    public abstract string Contract { get; }       // e.g. RefreshPremiumFlags
    public abstract long RunId { get; }            // karu_job_run id; 0 in test helpers unless set
    public abstract DateTime UtcNow { get; }       // platform clock, Kind Utc
    public abstract CancellationToken CancellationToken { get; }
    public abstract JobQueryPage Query(string query, int page = 1, int size = 100);
    public abstract JobCommandResult Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null);
}
public sealed class JobRow                          // Id; Paths (select order); this[path]; T? Get<T>(path); FromJson/ToJson
public sealed record JobQueryPage(IReadOnlyList<JobRow> Rows, int Total, int Page, int Size);
public sealed record JobFieldError(string? Field, string Code, string Message);
public sealed record JobCommandResult(string Status, IReadOnlyList<JobFieldError> Errors)   // Ok => Status == "ok"; statuses ok, invalid, notAvailable, notFound, approvalUnavailable
public sealed class JobUsageException(string message) : Exception(message);
```

- `JobRow` values follow `WireFormat` (decimals exact, `DateOnly`, UTC `DateTime`, references as `long`); `Get<T>`
  throws `UnknownFieldException` (did-you-mean) and `FieldTypeException` like `EntityRecord`. Paths are as selected
  (`brand.name`).
- Command inputs are converted by the platform with the command's input fields (the same rules as the HTTP body).
- SDK README: section "Jobs" (base class, context, listed names, System, one transaction per command, no catch-up,
  UTC cron with seconds, testing).

### D6. Job matching and loading (group 6)

- `src/Karu.Extensions/JobMatcher.cs`: `Match(JobBindingDef jobs, IReadOnlyList<ExtensionAssembly> assemblies)` →
  `JobMatchResult(IReadOnlyList<JobProblem> Problems, IReadOnlyDictionary<string, BoundJob> Bound)`;
  `BoundJob(string Contract, Type Type, string Project)`. Candidates: public classes deriving from `ScheduledJob`,
  by simple name; one instance is created at load to prove the constructor (then discarded; a new instance per run).
  Problems are code-neutral (`JobProblemKind`: Missing, Ambiguous, Unusable, Throws) with a suggestion.
- `ExtensionLoader.Load(loaded, model, notifications, connectors, jobs)` (new overload; older ones pass
  `JobBindingDef.Empty`) runs the matcher after ports, maps problems to KARU933 at the contract key in `infra/jobs.yaml`,
  exposes `ExtensionLoadResult.Jobs`. A model without job contracts needs no assembly.
- `src/Karu.Cli/Program.cs`: `karu validate` uses the overload with `BuildResult.Jobs`.
- Fixture `tests/Karu.Extensions.Tests/fixtures/jobs/`: project `Jobs.Extensions` (a good job, a misspelt candidate,
  an abstract one, one without a parameterless constructor, one whose constructor throws, a duplicate name in a second
  project `Jobs2.Extensions`) and one model folder per case, wired like `fixtures/ports`.

### D7. Platform migration 4 and storage (group 3)

`migrations/sqlite/0004_jobs_and_escalation.sql`:

```sql
CREATE TABLE karu_job_run (
 id INTEGER PRIMARY KEY AUTOINCREMENT, job_name TEXT NOT NULL COLLATE BINARY, started_at TEXT NOT NULL,
 finished_at TEXT NULL, status TEXT NOT NULL CHECK(status IN ('Running','Succeeded','Failed')),
 error_summary TEXT NULL CHECK(error_summary IS NULL OR length(error_summary) <= 1000), model_commit TEXT NOT NULL,
 CHECK((status = 'Running') = (finished_at IS NULL)), CHECK(status <> 'Succeeded' OR error_summary IS NULL)
);
CREATE INDEX ix_karu_job_run_job ON karu_job_run(job_name, started_at);
ALTER TABLE karu_approval_step ADD COLUMN escalate_after TEXT NULL;
ALTER TABLE karu_approval_step ADD COLUMN escalate_role TEXT NULL CHECK((escalate_role IS NULL) = (escalate_after IS NULL));
ALTER TABLE karu_approval_step ADD COLUMN escalate_at TEXT NULL CHECK((escalate_at IS NULL) = (escalate_after IS NULL));
ALTER TABLE karu_approval_step ADD COLUMN escalated_at TEXT NULL CHECK(escalated_at IS NULL OR escalate_at IS NOT NULL);
ALTER TABLE karu_approval_assignment ADD COLUMN source TEXT NOT NULL DEFAULT 'Approver' CHECK(source IN ('Approver','Escalation'));
CREATE INDEX ix_karu_approval_step_due ON karu_approval_step(status, escalated_at, escalate_at);
-- karu_approval_audit rebuild: new table with 'Escalated' in the action CHECK, copy every column with ids, drop, rename,
-- recreate ix_karu_approval_audit_request. No table references karu_approval_audit.
```

PostgreSQL `0004_jobs_and_escalation.sql`: the same table (`BIGINT GENERATED BY DEFAULT AS IDENTITY`, `TIMESTAMPTZ(3)`,
`TEXT COLLATE "C"` for `job_name`), `ALTER TABLE ... ADD COLUMN` for the step and assignment columns with the same
checks (escalate times `TIMESTAMPTZ(3)`), and `ALTER TABLE karu_approval_audit DROP CONSTRAINT
karu_approval_audit_action_check, ADD CONSTRAINT karu_approval_audit_action_check CHECK (action IN (...,'Escalated'))`.
`Scripts` lists in `SqlitePlatformSql.cs` and `PostgreSqlPlatformSql.cs` gain version 4.

Code (group 3): `PlatformTable.JobRun`; columns `JobName, StartedAt, FinishedAt, ErrorSummary, EscalateAfter,
EscalateRole, EscalateAt, EscalatedAt, Source` in `PlatformQueries.cs` and `PlatformContracts.cs` allowlists;
`IS NULL` conditions in `PlatformQueryCompiler.cs` if the platform query model lacks them; `ApprovalRepository`:
`ApprovalStep` and `ApprovalAssignment` records gain optional trailing members (`EscalateAfter`, `EscalateRole`,
`EscalateAt`, `EscalatedAt`; `Source`, default `"Approver"`), `ActivateStep(connection, transaction, stepId, at,
ApprovalStepEscalation? escalation)` (Waiting→Active plus the snapshot), `AddAssignment(..., source = "Approver")`,
`MarkEscalated(connection, transaction, stepId, at)` guarded by `status = 'Active' AND escalated_at IS NULL` (false
when it changed nothing), `DueSteps(connection, transaction, now, limit)`; `ApprovalAuditWriter.Actions` gains
`Escalated`. `src/Karu.Data/Jobs/JobRunStore.cs` (new): `Start(job, at, commit) → id`, `Finish(id, status, at,
summary)`, `FailStale(at) → count`, `Runs(job)` (newest first), each in its own short transaction on the caller's
connection factory (no write gate needed: `karu_job_run` is touched by jobs only, and SQLite serialises writers).

### D8. Job runner, context and System commands (group 8)

- `src/Karu.Data/Records/SaveScope.cs`: `TrustedExecution` gains `string? Job`; `AsJob(string job)` returns a scope
  with that origin (no initiating actor, no approval correlation). `src/Karu.Data/Records/WriteAudit.cs`: actor
  `System` (user = `InitiatingActor?.Id`, null here) when `PlatformOrigin` has an approval correlation or a job.
  `ApprovalDecisionService.Complete`'s correlation check is untouched, so a job scope can never complete an approval.
- `src/Karu.Data/Commands/CommandService.cs`: internal `RunForJob(CommandDef command, long id, JsonElement input,
  string job)`: refuses anything but a custom `[System]` command (`InvalidOperationException`), then the same
  `RootSave.Execute` as `Run` with the caller `JobCaller` and `scope.AsJob(job)`: a record the row filter hides from
  System is `notFound`, and availability, input, rules, calculations, handlers, audit, events and notifications run as
  for any command. `ApprovalUnavailableException` becomes the result status `approvalUnavailable` after rollback.
- `src/Karu.Data/Jobs/PlatformJobContext.cs` (new): built from `JobDef`, `JobContractDef`, `RecordService`,
  `CommandService`, the run id, clock and token. `Query` checks the list, builds `ListRequest(page, size)`, calls
  `RecordService.Query(query, request, JobCaller)` and converts rows to `JobRow`. `Run` checks the list, converts input
  with `JsonSerializer.SerializeToElement`, calls `RunForJob` and maps `CommandResult` to `JobCommandResult`.
  `JobCaller = new Caller(null, {"System"})`. Unlisted names throw `JobUsageException` (D4).
- `src/Karu.Data/Jobs/JobRunner.cs` (new): `RunAsync(string jobName, Func<JobRunScope, Task> body, CancellationToken)`
  where the scope carries the run id; per-name `SemaphoreSlim(1)` with zero wait (busy → `JobRunOutcome.Skipped`, no
  row); `Start` row, run body, `Finish(Succeeded)` or `Finish(Failed, summary)`; never throws for a job failure.
  `RunAsync(..., recordAlways: false)` is used by the escalation job: the row is written only when the body calls
  `JobRunScope.Record()` or throws, with the start time taken when the run began. `JobRunner.FailStale()` at startup.

### D9. Approval engine, clock (group 7) and eligibility (group 11)

- Clock: `ApprovalEngine` and `ApprovalStateHooks` read `scope.Pipeline.Now()` instead of `DateTime.UtcNow`.
  `ApprovalDecisionService`, `ApprovalPendingService`, `ApprovalRecordService` and `RecordService` take an optional
  `TimeProvider? time = null` passed to their `SavePipeline`. Existing callers compile unchanged.
- Activation (both paths in `ApprovalEngine`): `ActivateStep` with the step's `Escalate` snapshot (`AfterText`, role,
  `at + After`) instead of `TransitionStep(Waiting, Active)`.
- `Decide`: after storing the decision, if the assignment's `Source == "Escalation"` and the decision is Approved, the
  step is approved; otherwise `approvals = Approved originals`, `required = Required(rule, originals.Count)`.
  `ValidateDecisionContext` also compares an Active step's escalation snapshot with the definition (fail closed).
- Eligibility, one rule in three places: a `Source == "Escalation"` assignment needs `step.EscalateRole` in the current
  roles (any approver kind); an `Approver` assignment keeps today's rule. `ApprovalEligibility.CanDecide`,
  `ApprovalDecisionService.RequireAuthorization` and the pending SQL (`PlatformQueryCompiler`: `(a.source = 'Approver'
  AND (s.approver_kind = 'Resolver' OR s.approver_role IN @roles)) OR (a.source = 'Escalation' AND s.escalate_role IN
  @roles)`) change together; golden SQL for the pending query is regenerated.
- The record approvals API JSON is unchanged (no `source` key), so the renderer needs nothing.

### D10. Escalation service (group 10)

`src/Karu.Data/Approvals/ApprovalEscalationService.cs` (new, public): `ApprovalEscalationService(IDialectProvider,
AppModel, ApprovalRuntimeContext, IExtensionInvoker?, TimeProvider?, Action<string>? warn)`; `EscalationRun
EscalateDue()` → `(int Escalated, int Waiting, IReadOnlyList<EscalationFailure> Failed)`.

1. Read `DueSteps(now, 100)` in a read transaction.
2. Per step, a root write (`dialect.BeginWriteTransaction(connection, GateTimeout)`, scope from
   `runtime.Scope(connection, transaction, PlatformJobContext.JobCaller, pipeline)`, so `InitiatingActor` is null):
   re-read step and request; skip unless the step is Active with `escalated_at` null and `escalate_at <= now`, the
   request is Pending and its `model_commit` equals `runtime.ModelCommit`, and its definition is in the current model.
3. Users: `ForRole(step.EscalateRole)` minus users with any assignment on the step. None → roll back, warn once per
   step id (a `ConcurrentDictionary` on the service), count as waiting.
4. `AddAssignment(..., "Escalation")` per user, `MarkEscalated` (false → roll back, skip), audit `Escalated`
   (assignment null, actor null, actor kind System, comment null), then `ApprovalEngine.Notify(...,
   ApprovalNotificationEvent.Escalated, step.StepName, addedUsers, request.RequestedBy)` (made `internal`).
5. Commit, `runtime.Signal?.Wake()`. Any exception: roll back, record the failure, continue with the next step.

The job body calls `EscalateDue()` and fails the run (summary lists failed step ids and the first error) when
`Failed` is not empty; it calls `JobRunScope.Record()` only when something escalated or failed.

### D11. Notifications (group 5)

`NotificationRules` (KARU818/KARU819 per D4); `MetamodelBuilder.Notifications.cs` maps `escalated` →
`ApprovalNotificationEvent.Escalated` (group 1). `NotificationService.Fire` needs no change: `approvers` are passed by
the escalation service (D10 step 4). Registry rows (`karu_notification_definition`) hold names only, so nothing to
migrate. Tests that pinned the old refusal (`NotificationRuleTests.Escalation_trigger_says_escalation_is_not_built`,
`NotificationLoadingTests` around line 284, `NotificationSchemaTests` around line 45 comment) are rewritten; the fixture
`notifications-invalid-rules` keeps its `escalated` line (ProductApproval there has no escalating step, so KARU818 at
the same position) and its `expected.txt`.

### D12. Runtime and Quartz host (group 12)

- `src/Karu.Runtime/Karu.Runtime.csproj`: `PackageReference Quartz 4.7.3`.
- `src/Karu.Runtime/Jobs/JobHost.cs`: one Quartz job class `KaruQuartzJob : IJob` with `[DisallowConcurrentExecution]`,
  reading the job name from its `JobDataMap` and calling the `JobDispatcher` (current plan holder: name → body). The job
  set (`JobPlan`: name, cron, body factory) is applied by `JobScheduleApplier.Apply(IScheduler, JobPlan)`: delete keys
  not in the plan, add new keys, `RescheduleJob` with the same `JobKey` and a new trigger when the cron changed, swap the
  dispatcher entry when the body changed. Triggers: `CronScheduleBuilder.CronSchedule(cron).InTimeZone(TimeZoneInfo.Utc)
  .WithMisfireHandlingInstructionDoNothing()`, built with `TriggerBuilder.Create(time)`.
- `src/Karu.Runtime/JobStartup.cs`: when `build.Jobs` has jobs or `model.Approvals.Any(a => a.Escalates)`:
  `builder.Services.AddQuartz(q => q.UseTimeProvider(time))` (in-memory store is the default),
  `AddQuartzHostedService(o => o.WaitForJobsToComplete = true)`, a hosted `JobBootstrap` that runs
  `JobRunner.FailStale()` then `Apply` with the plan (user jobs: a fresh instance of the bound type per run with a
  `PlatformJobContext`; `karu.ApprovalEscalation` when needed). Logs `Job {Job} {Outcome} in {Elapsed} ms; run {RunId}`.
- `RuntimeHost.Build` gains optional `TimeProvider? time = null` (default `TimeProvider.System`), registered as a
  singleton and passed to every service that takes one, to Quartz and to the delivery worker. An internal test seam
  `JobHost.TriggerNow(name)` (Quartz `TriggerJob`) lets runtime tests run a job on demand.
- `src/Karu.Runtime/README.md`: section "Jobs and escalation" (jobs.yaml keys, cron with seconds, UTC, no overlap, no
  catch-up, run table, stale rows, System and listed names, escalation timing and limits).

### D13. Test helpers (group 9)

- `src/Karu.Extensions.Testing/FakeJobContext.cs` (new): derives from `JobContext`; built by
  `ExtensionTestHost.JobContext(string contract)` from the loaded model's `infra/jobs.yaml`. `OnQuery(name, params
  IReadOnlyDictionary<string, object?>[] rows)` (paged by the fake), `OnRun(name, Func<long, IReadOnlyDictionary<string,
  object?>?, JobCommandResult> answer)` (default ok), `Calls` (`(Command, Id, Input)` in order), `Clock` settable,
  `CancellationToken` settable. Unlisted names throw `JobUsageException` with the runtime's message (shared text in the
  SDK as `JobUsageException.Unlisted(...)`).
- `ExtensionTestHost.RunJob(ScheduledJob job, FakeJobContext context)`: awaits `Run`; an exception becomes
  `ExtensionTestException` with the D8 summary text.
- `ExtensionTestHost.Load` reads `BuildResult.Jobs`; it does not need job classes for other tests.

### D14. Sample (group 14)

```yaml
# catalogue.app.yaml (additions)
contracts:
  RecalculatePremium: { kind: commandHandler, input: Product }
commands:
  # Platform-only: run nightly by the job RefreshPremiumFlags (infra/jobs.yaml) so the stored premium flag follows
  # the current IsPremium code.
  RefreshPremium:
    on: Product
    handler: RecalculatePremium
approvals:
  ProductApproval:
    steps:
      - name: ManagerReview
        approvers: { role: Manager }
        rule: any
        escalate: { after: P2D, to: { role: Admin } }
notifications:
  ProductApprovalOverdue:
    trigger: { approval: ProductApproval, event: escalated }
    to: { approvers: true }
    message: { key: catalogue.notifications.productApprovalOverdue, text: 'Product {sku} ({name}) is overdue for approval' }
permissions:
  Product: { read: [Sales, Warehouse, Support, Manager, Admin], ... }
  RefreshPremium: [System]
```

```yaml
# infra/jobs.yaml
# Scheduled jobs (ADR-0013). Quartz cron with a leading seconds field, always UTC. A job runs as System and may use only
# the queries and commands its contract lists.
jobs:
  NightlyPremiumRefresh:
    schedule: { cron: '0 0 2 * * ?' }   # 02:00 UTC daily
    contract: RefreshPremiumFlags
contracts:
  RefreshPremiumFlags:
    kind: job
    queries: [Catalogue.ActiveProducts]
    commands: [Catalogue.RefreshPremium]
```

- `infra/identity.yaml`: `- { name: owner.dev, roles: [Admin] }` after admin.dev.
- `samples/backoffice/extensions/Catalogue.Extensions/`: `RecalculatePremium.cs` (typed handler base, returns no
  change), `RefreshPremiumFlags.cs` (pages through `Catalogue.ActiveProducts` with size 100 until a short page, runs
  `Catalogue.RefreshPremium` per row id, counts refusals, honours the token). Tests in
  `Catalogue.Extensions.Tests/RefreshPremiumFlagsTests.cs` with `FakeJobContext`.
- No application migration: no entity or field changes, so `karu migrations add` reports no change.

### D15. Waves and file ownership

See tasks.md. Wave 1 splits schemas, metamodel, loader, builder and `Codes.cs` (group 1), the SDK (group 2) and
platform storage with migration 4 (group 3). Wave 2 splits `src/Karu.Model/Rules/JobRules.cs`, `EscalationRules.cs`
and the Quartz reference in `Karu.Model` (group 4), `NotificationRules.cs` (group 5), `src/Karu.Extensions/JobMatcher.cs`,
`ExtensionLoader.cs`, `Program.cs`, `Karu.slnx` (group 6), `ApprovalEngine.cs`, `ApprovalStateHooks.cs`, the approval
services' clock parameter and `RecordService.cs` (group 7), `src/Karu.Data/Jobs/*` except `JobRunStore.cs`,
`SaveScope.cs`, `WriteAudit.cs`, `CommandService.cs` (group 8) and `src/Karu.Extensions.Testing/*` (group 9). Wave 3
splits the new `ApprovalEscalationService.cs` (group 10) from `ApprovalEligibility.cs`, `RequireAuthorization` and the
pending SQL in `PlatformQueryCompiler.cs` (group 11). `RuntimeHost.cs` is edited by group 12 only.
`ProjectBoundaryTests.cs` is edited by group 4 (wave 2) and group 12 (wave 4). Groups 14 and 15 run the Playwright
gate, each the only web group of its wave.

## Risks / Trade-offs

- [A job runs twice after a reschedule] → one `JobKey` per job kept across reschedules with
  `[DisallowConcurrentExecution]`, plus the runner's per-name semaphore; a reschedule test with a run in progress.
- [A job runs a command or query its contract does not list] → load check (KARU710) and a runtime check in the context
  before any read or write; tests for both and for the test helper.
- [System bypasses row filters or permissions] → queries always pass through the row filter with roles `[System]`;
  commands need `[System]` and cannot be approval completions; the approval completion correlation check is untouched.
- [Cron seconds and time zones] → Quartz's own parser at load with a five-field hint; `InTimeZone(Utc)` on every
  trigger; a test on a host clock with another local zone.
- [Escalating twice or after a decision] → `MarkEscalated` guarded by status and `escalated_at`, inside the write gate
  that also serialises decisions; race tests on both providers.
- [Escalation role with no users] → nothing written, retried every minute, one warning per step; documented.
- [Rules once escalation approvers are added] → counting uses originals only; tests for any, all, atLeast with an
  escalation assignment present, and for escalation approval and rejection.
- [Escalation, audit and notification outside one transaction] → one root write per step; a failing notification
  insert rolls back assignments, mark and audit on both providers.
- [SQLite audit table rebuild] → no table references `karu_approval_audit`; the migration copies ids and recreates the
  index; an upgrade test with existing rows checks ids, checks and AUTOINCREMENT.
- [Missed runs] → no catch-up for user jobs (stated; nightly jobs must be safe to run late or skip a night);
  escalation reads due times from the tables, so its first run after downtime handles every overdue step.
- [Quartz threads in every sample-based runtime test] → the scheduler starts only for models with jobs or escalation;
  the sample has both, so sample-based runtime tests run a scheduler that does nothing within a test's lifetime.
- [Quartz in Karu.Model] → compile assets private, used by one rules file; the boundary test pins where Quartz may be
  referenced.

## Migration Plan

- Additive for application data: no application migration and no dev database recreation. Platform migration 4 runs
  once at the next start, in the platform initialization transaction, on SQLite and PostgreSQL. Existing approval
  rows keep their values (`source = 'Approver'`, no escalation), so running approvals are unaffected; the sample's
  ManagerReview snapshots escalation only for steps activated after the upgrade.
- Rollback: an older runtime refuses a database with platform migration 4 ("Unknown future platform migration
  version"), as for any platform migration; restore the database backup to go back.
- The sample needs `dotnet build Karu.slnx` (new classes in `Catalogue.Extensions`) and a restart; owner.dev signs in
  once before an escalation can reach it.

## Open Questions

- An admin view or API of `karu_job_run`, a manual "run now" action, and run-history retention.
- Quartz's persistent store and clustering when Karu runs in several containers (the escalation job is already safe
  under the write gate; user jobs would need cluster-wide non-overlap).
- A platform user for System, so job commands can start approvals.
- Showing in the renderer that an assignment came from escalation (the record approvals API has no `source` key yet).
- Repeated or multi-level escalation, and reminders before escalation.
