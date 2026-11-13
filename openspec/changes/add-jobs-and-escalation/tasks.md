# Tasks: add-jobs-and-escalation

## Dependency overview

```text
wave 1:  1 Schemas, metamodel, loading, codes    2 SDK job types    3 Platform migration 4 and storage
wave 2:  4 Model rules: jobs and escalation (after 1)    5 Notification rules for escalated (after 1)
         6 Job matching and loading (after 1, 2)          7 Approval engine: clock, snapshots, counting (after 1, 3)
         8 Job runner, context and System commands (after 1, 2, 3)    9 Test helpers for jobs (after 1, 2)
wave 3:  10 Escalation service (after 3, 7)    11 Escalation eligibility (after 3, 7)
wave 4:  12 Runtime: Quartz host, job startup, clock (after 4, 6, 8, 10)
wave 5:  13 Runtime escalation tests on fixtures (after 5, 11, 12)    14 Sample model, job and test fixes (after 4, 5, 9, 12)
wave 6:  15 Sample escalation and job tests, docs (after 13, 14)
wave 7:  16 Integration only (after 15)
```

The groups of one wave own disjoint files and test files (design D15), so they can run in parallel worktrees.
`src/Karu.Runtime/RuntimeHost.cs` is edited by group 12 only. `Karu.slnx` is edited by group 6 only.
`src/Karu.Model/Diagnostics/Codes.cs` is edited by group 1 only. `tests/Karu.Data.Sqlite.Tests/ProjectBoundaryTests.cs`
is edited by group 4 (wave 2) and group 12 (wave 4). Groups 14 and 15 run the Playwright gate, each the only web
group of its wave; no group changes the renderer.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change, plus AGENTS.md. Do not edit
  anything under `openspec/`.
- The only package this change adds is `Quartz` 4.7.3 (Apache-2.0): in `src/Karu.Model` with `PrivateAssets="compile"`
  (group 4) and in `src/Karu.Runtime` (group 12). Do not add `Quartz.Extensions.Hosting` (empty in 4.x) or any other
  NuGet or npm package. `Microsoft.Extensions.TimeProvider.Testing` is a package: write the test clock by hand.
- Add to the schemas only the keywords of design D2 (group 1).
- Commit as `add-jobs-and-escalation: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full
  suite green, not only its own project. PostgreSQL cases must run, not skip.
- Frontend gate, for groups 14 and 15: `cd web && npm ci && npm run build && npx playwright test`.
- `samples/backoffice` stays unchanged until group 14. Earlier groups test on code-built models or their own fixture
  folders (for example `tests/<Project>/fixtures/jobs-*`, `escalation-*`).
- Models without `infra/jobs.yaml` and without `escalate` must load, generate, validate, start and answer
  byte-identically: metadata, snapshots, migration goldens, generator goldens, approval and notification JSON.
- The test clock is `tests/shared/TestClock.cs` (group 3: a `TimeProvider` with `Set`, `Advance` and a real-time
  `CreateTimer`), linked into a test project with `<Compile Include="..\shared\TestClock.cs" Link="TestClock.cs" />`.
- With warnings as errors, new enum members and constructor parameters must keep other projects compiling: add
  explicit arms (throwing where the behaviour belongs to a later group) and keep new parameters optional and last.
- Give `dotnet test`, the Playwright run and git merges a timeout of 600 s; tests that wait for Quartz fire times wait
  at most 10 s and poll, never sleep a fixed time.

## 1. Schemas, metamodel, loading, builder and diagnostic codes

Files:
- `schemas/app.schema.json` (step `escalate`, design D2), `schemas/jobs.schema.json` (new).
- `src/Karu.Model/Schema/SchemaCheck.cs` (embed and name `jobs`), `src/Karu.Model/ModelLoader.cs` (`LoadedModel.Jobs`,
  read and validate `infra/jobs.yaml` when present).
- `src/Karu.Metamodel/ApprovalDef.cs` (`ApprovalEscalationDef`, `ApprovalStepDef.Escalate`, `ApprovalDef.Escalates`),
  `src/Karu.Metamodel/NotificationDef.cs` (`ApprovalNotificationEvent.Escalated`, doc comment),
  `src/Karu.Metamodel/Infra/JobBindingDef.cs` (new) (design D3).
- `src/Karu.Model/MetamodelBuilder.cs` (step `escalate`), `MetamodelBuilder.Jobs.cs` (new), `BuildResult.Jobs`,
  `MetamodelBuilder.Notifications.cs` (`escalated` maps to the new member);
  `src/Karu.Model/Diagnostics/Codes.cs` (KARU710, KARU711, KARU821, KARU933 with doc comments, design D4).
- Add a throwing or pass-through arm for `ApprovalNotificationEvent.Escalated` wherever a switch over it stops
  compiling (`src/Karu.Data/...`), without other behaviour changes.
- Tests: `tests/Karu.Model.Tests/SchemaKeywordTests.cs` (eight files); `tests/Karu.Model.Tests/ApprovalRuleTests.cs`
  and `ApprovalSchemaTests.cs` (the `escalate` forbidden-key cases switch to `delegate: { to: { role: Admin } }`);
  `tests/Karu.Model.Tests/JobSchemaTests.cs`, `EscalationSchemaTests.cs`, `JobLoadingTests.cs` (new) with fixtures
  `tests/Karu.Model.Tests/fixtures/jobs-valid/` (a job, a contract with a query and a System command, a step with
  `escalate`) and `jobs-none/`; `tests/Karu.Metamodel.Tests/JobMetamodelTests.cs` (new; also extend
  `LayerBoundaryTests` so `JobBindingDef` stays off `AppModel`).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests`,
then the backend gate.

- [ ] 1.1 Extend the schemas per design D2. Verify in `JobSchemaTests` and `EscalationSchemaTests`: "Misspelt schedule
      key", "Contract of another kind", "Top-level key misspelt" (model-loading delta), a contract with neither list,
      a job without `contract`, "Unsupported escalation" (`to: { resolver }` lists `role`), `escalate` without `after`,
      and that `SchemaKeywordTests` passes with eight files and no forbidden keyword.
- [ ] 1.2 Add the metamodel types of design D3. Verify in `JobMetamodelTests` the constructor refusals (an escalation
      under one minute, role `System`, an empty role), `JobBindingDef.Empty`, `FindJob`, `FindContract`,
      `ApprovalDef.Escalates`, the appended enum member's value, and the layer boundary test.
- [ ] 1.3 Build both from YAML. Verify "Sample jobs file loads" (on `jobs-valid`), "Escalation loads" (two days, Admin,
      canonical text `P2D`), no file giving `Empty`, an invalid `after` leaving the step without escalation (no
      exception), `escalated` building `ApprovalNotificationEvent.Escalated`, and that a model without jobs or
      `escalate` builds exactly as before.
- [ ] 1.4 Add the codes. Verify `dotnet build Karu.slnx`, the generic `expected.txt` fixture test and the switched
      approval tests pass, and the backend gate is green.

## 2. SDK job types

Files:
- `src/Karu.Extensions.Sdk/Jobs.cs` (new, design D5), `src/Karu.Extensions.Sdk/README.md` ("Jobs" section without the
  testing part).
- Tests: `tests/Karu.Extensions.Tests/JobSdkTests.cs` (new). Do not edit `src/Karu.Extensions/*` (group 6).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests --filter "FullyQualifiedName~JobSdk|FullyQualifiedName~SdkBoundary|FullyQualifiedName~Wire"`,
then the backend gate.

- [ ] 2.1 `ScheduledJob`, `JobContext`, `JobQueryPage`, `JobCommandResult`, `JobFieldError`, `JobUsageException` (with
      the shared `Unlisted` message builder of design D4). Verify "Refused command result" with a hand-written context,
      `Ok` per status, and the unlisted-name messages for commands, queries and an empty list.
- [ ] 2.2 `JobRow`. Verify "Query row values" (exact decimal, `DateOnly`, UTC `DateTime`, reference as id, `brand.name`),
      `UnknownFieldException` with did-you-mean, `FieldTypeException`, and the JSON round trip.
- [ ] 2.3 Boundary and docs. Verify `SdkBoundaryTests` still passes (no new references) and the README's job example
      compiles in `JobSdkTests` and states listed names, System, one transaction per command, UTC cron with seconds
      and no catch-up.

## 3. Platform migration 4 and storage

Files:
- `src/Karu.Data.Sqlite/migrations/sqlite/0004_jobs_and_escalation.sql`,
  `src/Karu.Data.PostgreSql/migrations/postgresql/0004_jobs_and_escalation.sql` (new, design D7);
  `src/Karu.Data.Sqlite/SqlitePlatformSql.cs`, `src/Karu.Data.PostgreSql/PostgreSqlPlatformSql.cs` (version 4).
- `src/Karu.Data/Platform/PlatformQueries.cs`, `PlatformContracts.cs` (table and column allowlists),
  `src/Karu.Data.SqlKata/PlatformQueryCompiler.cs` (only `IS NULL` support if missing),
  `src/Karu.Data/Approvals/ApprovalRepository.cs`, `ApprovalStorage.cs` if needed, `ApprovalAuditWriter.cs`
  (`Escalated`), `src/Karu.Data/Jobs/JobRunStore.cs` (new).
- `tests/shared/TestClock.cs` (new), linked into `tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj` and
  `tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj`.
- Tests: `tests/Karu.Data.Sqlite.Tests/PlatformMigrationAcceptanceTests.cs` and
  `tests/Karu.Data.PostgreSql.Tests/PlatformMigrationAcceptanceTests.cs` (journal assertions now list version 4 or say
  "includes"), `PlatformSqlTests.cs` if it pins the script list; new `PlatformMigration4Tests.cs`,
  `JobRunStoreTests.cs` and `ApprovalEscalationStorageTests.cs` in both provider test projects.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~PlatformMigration|FullyQualifiedName~PlatformSql|FullyQualifiedName~JobRunStore|FullyQualifiedName~ApprovalEscalationStorage|FullyQualifiedName~ApprovalRepository" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~PlatformMigration|FullyQualifiedName~JobRunStore|FullyQualifiedName~ApprovalEscalationStorage|FullyQualifiedName~ApprovalRepository"`,
then the backend gate.

- [ ] 3.1 Migration 4 on both dialects. Verify "Upgrade with history" (migrations 1–3 with rows, then 4: sources
      `Approver`, no escalation, audit ids unchanged, a new audit id above them, the index recreated,
      `foreign_key_check` empty on SQLite) and "Checks on new columns" on SQLite and PostgreSQL.
- [ ] 3.2 Repository. Verify `ActivateStep` stores the snapshot and due time, `AddAssignment` with both sources,
      `MarkEscalated` true once then false (and false on a non-Active step), `DueSteps` ordering, limit and the
      `escalate_at <= now` boundary, and that existing callers and records compile unchanged.
- [ ] 3.3 `JobRunStore`. Verify start/finish for both outcomes, a summary over 1000 characters refused by the caller's
      cut (store asserts length), `FailStale` with "Host stopped during a run" text, and "Same history on every
      provider".
- [ ] 3.4 `TestClock`. Verify `Set`, `Advance`, UTC kind and that timers still fire in real time.

## 4. Model rules for jobs and escalation

Files:
- `src/Karu.Model/Rules/JobRules.cs`, `EscalationRules.cs` (new), registered in `src/Karu.Model/Rules/ModelRules.cs`;
  `src/Karu.Model/Rules/NameRules.cs` (KARU305 for job and contract names);
  `src/Karu.Model/Karu.Model.csproj` (`Quartz` 4.7.3, `PrivateAssets="compile"`);
  `tests/Karu.Data.Sqlite.Tests/ProjectBoundaryTests.cs` (Quartz allowed in Karu.Model and Karu.Runtime only).
- Do not edit `MetamodelBuilder*.cs`, `Codes.cs` (group 1) or `NotificationRules.cs` (group 5).
- Tests: `tests/Karu.Model.Tests/JobRuleTests.cs`, `CronRuleTests.cs`, `EscalationRuleTests.cs` (new) with fixture
  folders `tests/Karu.Model.Tests/fixtures/jobs-*` and `escalation-*`, each with its `expected.txt`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~ProjectBoundary"`,
then the backend gate.

- [ ] 4.1 Job references (KARU710). Verify "Unknown query with suggestion", "Command a user may run", "Approval
      completion command", "Unqualified name", "Unused contract" (warning), an unknown contract with did-you-mean, a
      `kind: create` command, a name listed twice, and a camelCase job name (KARU305), each with position and the D4
      message.
- [ ] 4.2 Cron (KARU711). Verify "Five-field cron" (suggestion `0 0 2 * * ?`), "Invalid field", a five-field cron with a
      day-of-week (`0 2 * * 1` → `0 0 2 ? * 1`), a seven-field cron with a year, and that `0 0 2 * * ?` and
      `0 */15 * * * ?` pass.
- [ ] 4.3 Escalation (KARU821). Verify "Escalation loads", "Month duration", "Role that cannot read the record", "Same
      role as the step", `P1W`, `PT30S`, `PT0M`, an undeclared role, role `System`, `P1DT12H` accepted, and no read
      check when the model declares no roles.
- [ ] 4.4 Boundary. Verify `ProjectBoundaryTests` with Quartz in Karu.Model (compile assets private) and the whole
      Karu.Model.Tests project, including the generic `expected.txt` test.

## 5. Notification rules for escalated

Files:
- `src/Karu.Model/Rules/NotificationRules.cs` (KARU818 and KARU819 per design D4 and D11).
- Tests: `tests/Karu.Model.Tests/NotificationRuleTests.cs` (rewrite
  `Escalation_trigger_says_escalation_is_not_built`), `NotificationLoadingTests.cs` (the case around line 284),
  `NotificationSchemaTests.cs` (comment only); new `tests/Karu.Model.Tests/EscalatedTriggerTests.cs` with fixture
  `tests/Karu.Model.Tests/fixtures/notifications-escalated/`. Keep `fixtures/notifications-invalid-rules` and its
  `expected.txt` (check the position still matches).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests --filter "FullyQualifiedName~Notification|FullyQualifiedName~EscalatedTrigger|FullyQualifiedName~Fixture"`,
then the backend gate.

- [ ] 5.1 Triggers. Verify "Escalation trigger" (no escalating step), "Escalated trigger loads" (with `step`), a `step`
      naming a non-escalating step, the new invalid-event and `completed`-with-step texts, and "Misspelt event" and
      "Unknown step" unchanged.
- [ ] 5.2 Recipients. Verify `approvers` accepted with `escalated`, "Approvers of a completed run" with the new text,
      and `requester` and `role` with `escalated` accepted.
- [ ] 5.3 Fixtures. Verify the generic `expected.txt` test passes with `notifications-invalid-rules` unchanged.

## 6. Job matching and extension loading

Files:
- `src/Karu.Extensions/JobMatcher.cs` (new, design D6), `src/Karu.Model/Extensions/ExtensionLoader.cs` (overload with
  the job binding, KARU933 positions, `ExtensionLoadResult.Jobs`), `src/Karu.Cli/Program.cs` (`karu validate` passes
  `BuildResult.Jobs`).
- Fixture: `tests/Karu.Extensions.Tests/fixtures/jobs/` (projects `Jobs.Extensions` and `Jobs2.Extensions`, one model
  folder per case), wired in `tests/Karu.Extensions.Tests/Karu.Extensions.Tests.csproj` and `Karu.slnx` like
  `fixtures/ports`.
- Tests: `tests/Karu.Extensions.Tests/JobMatcherTests.cs` (new); `tests/Karu.Cli.Tests/JobValidateTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests --filter "FullyQualifiedName~JobMatcher|FullyQualifiedName~ExtensionLoader|FullyQualifiedName~ContractMatcher" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~JobValidate|FullyQualifiedName~Validate"`,
then the backend gate.

- [ ] 6.1 Matching (KARU933). Verify "Missing job class" (with suggestion), "Two classes with the contract's name"
      (both projects named), abstract, not public, no parameterless constructor, a throwing constructor, and a class
      named like a contract that does not derive from `ScheduledJob`, through `karu validate` with positions in
      `infra/jobs.yaml`.
- [ ] 6.2 Loader. Verify `ExtensionLoadResult.Jobs` for the good case, a model without job contracts needing no
      assembly, no KARU908/KARU916 warning or error for job classes, and older overloads unchanged.

## 7. Approval engine: clock, snapshots and counting

Files:
- `src/Karu.Data/Approvals/ApprovalEngine.cs` (pipeline clock, `ActivateStep` with the snapshot, counting and
  escalation-alone in `Decide`, snapshot check in `ValidateDecisionContext`), `ApprovalStateHooks.cs` (pipeline clock),
  `ApprovalDecisionService.cs`, `ApprovalPendingService.cs`, `ApprovalRecordService.cs` (optional `TimeProvider`
  only), `src/Karu.Data/Records/RecordService.cs` (optional `TimeProvider` only) (design D9).
- Do not edit `ApprovalEligibility.cs`, `RequireAuthorization` or `PlatformQueryCompiler.cs` (group 11).
- Tests (both provider projects): `ApprovalEscalationSnapshotTests.cs`, `ApprovalEscalationCountingTests.cs`,
  `ApprovalClockTests.cs` (new; code-built models, escalation assignments inserted through the repository).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Approval" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Approval"`,
then the backend gate.

- [ ] 7.1 Clock. Verify request, step, assignment and audit times come from the test clock (`ApprovalClockTests`) and
      existing approval tests still pass with the system clock.
- [ ] 7.2 Snapshot. Verify "Due time", a step without `escalate` storing nothing, the snapshot on the second step's
      activation during progression, and the decision refused as stale when an Active step's snapshot differs.
- [ ] 7.3 Counting. Verify "All rule after escalation", "Escalation approval completes the run", "Original approver
      after escalation", an escalation rejection ending the run (onRejected once), and atLeast 2 with one original
      approval plus a pending escalation assignment staying Active, on SQLite and PostgreSQL.

## 8. Job runner, context and System commands

Files:
- `src/Karu.Data/Records/SaveScope.cs` (`TrustedExecution.Job`, `AsJob`), `src/Karu.Data/Records/WriteAudit.cs`
  (System actor for jobs), `src/Karu.Data/Commands/CommandService.cs` (`RunForJob`),
  `src/Karu.Data/Jobs/PlatformJobContext.cs`, `src/Karu.Data/Jobs/JobRunner.cs` (new) (design D8).
- Do not edit `JobRunStore.cs` (group 3) or anything under `src/Karu.Data/Approvals/` (groups 7, 10, 11).
- Tests (both provider projects): `JobContextTests.cs`, `JobRunnerTests.cs`, `JobCommandAuditTests.cs` (new;
  code-built models with a row filter, a System command, a rule that refuses one record, an approval triggered by a
  System command, and in-test job bodies).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Job|FullyQualifiedName~Audit|FullyQualifiedName~Command" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Job|FullyQualifiedName~Audit|FullyQualifiedName~Command"`,
then the backend gate.

- [ ] 8.1 Context. Verify "Listed query and command", "Unlisted command" (nothing read or written), an unlisted query,
      "Row filter applies to System", a hidden record answering `notFound` to a job command, page and size limits, and
      input conversion errors returned as `invalid`.
- [ ] 8.2 System commands. Verify "Each command in its own transaction", "Command that would start an approval"
      (`approvalUnavailable`, nothing written), a subscriber write inside a job command, a notification fired by a job
      command's event, and that a job scope cannot run an approval completion (`ApprovalDecisionService.Complete`
      check), on SQLite and PostgreSQL.
- [ ] 8.3 Audit. Verify "Job command" (actor `System`, no user) and that subscriber writes inside it are `System`.
- [ ] 8.4 Runner. Verify "Failing job records Failed" (with the test clock), the summary cut to 1000 characters and an
      `AggregateException` unwrapped, a busy job skipped without a row, `recordAlways: false` writing no row for a
      quiet run and a row for a run that calls `Record()` or throws, and `FailStale`.

## 9. Test helpers for jobs

Files:
- `src/Karu.Extensions.Testing/FakeJobContext.cs` (new), `src/Karu.Extensions.Testing/ExtensionTestHost.cs`
  (`JobContext`, `RunJob`, reading `BuildResult.Jobs`) (design D13); `src/Karu.Extensions.Sdk/README.md` (the testing
  part of the "Jobs" section only).
- Fixture: `tests/Karu.Extensions.Testing.Tests/fixtures/jobs/` (a model folder only: a feature with a query and a
  System command, `infra/jobs.yaml`); job classes are defined in the test file and passed to `RunJob`, so no new
  project and no `Karu.slnx` edit.
- Tests: `tests/Karu.Extensions.Testing.Tests/JobHelperTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Testing.Tests`,
then the backend gate.

- [ ] 9.1 Fake context. Verify canned rows paged by the fake, recorded calls in order, a configured refusal, the clock
      and token, and "Unlisted name in a test" with the runtime's message.
- [ ] 9.2 `RunJob`. Verify a job exception becoming `ExtensionTestException` with the D8 summary, and an unknown
      contract name throwing with the declared contracts.
- [ ] 9.3 Document the helpers in the SDK README. Verify the example compiles in `JobHelperTests`.

## 10. Escalation service

Files:
- `src/Karu.Data/Approvals/ApprovalEscalationService.cs` (new, design D10), `src/Karu.Data/Approvals/ApprovalEngine.cs`
  (make `Notify` internal; nothing else).
- Tests (both provider projects): `ApprovalEscalationTests.cs`, `ApprovalEscalationRaceTests.cs`,
  `ApprovalEscalationNotificationTests.cs` (new; code-built models with roles, a dev directory, signed-in users and the
  test clock).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~ApprovalEscalation" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~ApprovalEscalation"`,
then the backend gate.

- [ ] 10.1 Escalation. Verify "Overdue step escalates", "Second run does nothing", "Step decided in time", "Run of an
      older model", a cancelled request not escalated, the 100-step limit with oldest due first, and the `Escalated`
      audit row (System, no user, no assignment).
- [ ] 10.2 Nobody to add. Verify "No Admin has signed in" (one warning for two runs, then escalation) and "Admin already
      an approver".
- [ ] 10.3 Transactions. Verify "Notification insert fails" and "Other steps continue" on SQLite and PostgreSQL, and
      "Decision races escalation" with two connections on both (the step is escalated and decided at most once, no
      assignment on a non-Active step).
- [ ] 10.4 Notifications. Verify "Escalated fires once" and "Escalation approvers" on a code-built copy of the sample's
      approval, with the rows written in the escalation's transaction and the delivery signal woken after commit.

## 11. Escalation eligibility

Files:
- `src/Karu.Data/Approvals/ApprovalEligibility.cs`, `ApprovalDecisionService.cs` (`RequireAuthorization` only),
  `src/Karu.Data.SqlKata/PlatformQueryCompiler.cs` (pending query, design D9),
  `src/Karu.Data/Platform/ApprovalPendingQuery.cs` if its shape needs it.
- Tests: `ApprovalSqlShapeTests.cs` and other pending-SQL goldens (grep `karu_approval_assignment` in
  `tests/Karu.Data.*Tests` first); new `ApprovalEscalationEligibilityTests.cs` in both provider projects (escalation
  assignments inserted through the repository).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Approval" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Approval" && dotnet test tests/Karu.Data.Providers.Tests`,
then the backend gate.

- [ ] 11.1 Pending list. Verify "Escalation approver lists and decides" at the service level (pending list, total and
      paging), an escalation assignment on a resolver step, and "Escalation role revoked" (omitted).
- [ ] 11.2 Record API and decisions. Verify `canDecide` true for the escalation owner and false for others, the decision
      allowed by the escalation role and 403 after it is revoked, and "Escalation role changed later"
      (platform-records delta).
- [ ] 11.3 Goldens. Verify the pending SQL goldens on both dialects and that results for original assignments are
      unchanged.

## 12. Runtime: Quartz host, job startup and clock

Files:
- `src/Karu.Runtime/Karu.Runtime.csproj` (`Quartz` 4.7.3), `src/Karu.Runtime/Jobs/JobHost.cs`,
  `src/Karu.Runtime/Jobs/JobScheduleApplier.cs`, `src/Karu.Runtime/Jobs/JobDispatcher.cs`,
  `src/Karu.Runtime/JobStartup.cs` (new), `src/Karu.Runtime/RuntimeHost.cs` (optional `TimeProvider`, services with
  the clock, `ExtensionLoader` overload with jobs, `JobStartup.Configure`; nothing else),
  `src/Karu.Runtime/NotificationDeliveryWorker.cs` only if it needs the shared clock passed,
  `src/Karu.Runtime/README.md` ("Jobs and escalation") (design D12);
  `tests/Karu.Data.Sqlite.Tests/ProjectBoundaryTests.cs` (Quartz in Karu.Runtime).
- Fixture: `tests/Karu.Runtime.Tests/fixtures/jobs/` (a model with a query, a System command, `infra/jobs.yaml` with
  an every-second job, a failing-once job, a slow job, and an extension project `JobFixture.Extensions` with the
  classes), wired in `tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj` (also linking `TestClock.cs`) without
  editing `Karu.slnx` (a `ReferenceOutputAssembly="false"` ProjectReference builds it).
- Tests: `tests/Karu.Runtime.Tests/JobRuntimeTests.cs`, `JobRescheduleTests.cs`, `JobStartupTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Job|FullyQualifiedName~Startup|FullyQualifiedName~Notification" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~ProjectBoundary"`,
then the backend gate.

- [ ] 12.1 Schedules. Verify "Runs on its schedule", "No overlap", "Schedule in UTC" (next fire time from the trigger
      with a clock whose local zone is UTC+01:00), and that a fire missed while a run was going is not run late.
- [ ] 12.2 History and startup. Verify "Failing job records Failed" through the runtime, "Host stopped during a run"
      (stale row failed before the first fire), a job refused at startup by KARU933 (exit 2), and "Model without jobs
      or escalation" (no scheduler service registered, no row).
- [ ] 12.3 Reschedule. Verify "Changed schedule" and "Removed job" against a running scheduler, with no overlap while a
      run is in progress.
- [ ] 12.4 Document jobs and escalation in the runtime README. Verify it names the file keys, cron with seconds and
      UTC, no overlap, no catch-up, the run table and stale rows, System and the listed names, the escalation job's
      schedule and its limits (nobody to add, older model commits, job commands cannot start approvals).

## 13. Runtime escalation tests on fixtures

Files:
- Fixture: `tests/Karu.Runtime.Tests/fixtures/escalation/` (a model with an escalating step, an `escalated` rule, dev
  users with and without the escalation role, a step role that is not the escalation role); new tests only:
  `tests/Karu.Runtime.Tests/EscalationApiTests.cs`, `PostgresEscalationApiTests.cs`. Use the group 12 test seam
  (`TriggerNow`) and the test clock; no `src/` edits unless a test exposes a bug in groups 7–12 (fix it in the owning
  file and say so in the report).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Escalation|FullyQualifiedName~Approval"`,
then the backend gate.

- [ ] 13.1 Through the API. Verify on SQLite and PostgreSQL: a product overdue by the test clock escalates when the job
      is triggered, the escalation approver sees it in GET /api/approvals/pending with `canDecide` true in the record
      approvals API, decides it with POST /api/approvals/{id}/decision, the run completes, and the escalation approver
      has the in-app notification in GET /api/notifications.
- [ ] 13.2 Quiet and failing runs. Verify "Quiet escalation runs" (no row) and a failing escalation recording
      `Failed` with the step id, then succeeding on the next trigger.

## 14. Sample model, job and sample-based test fixes

Files:
- `samples/backoffice/features/catalogue/catalogue.app.yaml` (`RecalculatePremium`, `RefreshPremium`, `escalate`,
  `ProductApprovalOverdue`, permissions), `samples/backoffice/infra/jobs.yaml` (new),
  `samples/backoffice/infra/identity.yaml` (`owner.dev`) (design D14).
- `samples/backoffice/extensions/Catalogue.Extensions/RecalculatePremium.cs`, `RefreshPremiumFlags.cs` (new);
  `samples/backoffice/extensions/Catalogue.Extensions.Tests/RefreshPremiumFlagsTests.cs` (new).
- Existing sample-based assertions the sample change breaks (grep `samples/backoffice`, `admin.dev`, `devUsers`,
  `dev users`, `_actions`, `karu ui`, `ProductApproval`, `Warehouse, Support, Manager` in `tests/` and `web/e2e` first;
  expected: `tests/Karu.Model.Tests/PilotModelTests.cs`, `IdentityLoadingTests.cs`, `tests/Karu.Cli.Tests/UiCommandTests.cs`,
  `SystemUiCommandTests.cs`, `tests/Karu.Runtime.Tests/SessionApiTests.cs`, `tests/Karu.Ui.Tests/DefaultUiTests.cs`,
  `web/e2e/smoke.spec.ts` (seven dev users)). Only the assertions; new sample tests are group 15's.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet test samples/backoffice/extensions/Catalogue.Extensions.Tests && dotnet run --project src/Karu.Cli -- migrations add samples/backoffice check-no-change`
(must report no change and write nothing), then the backend gate and the frontend gate.

- [ ] 14.1 Sample keywords. Verify `karu validate samples/backoffice` exits 0 with no warnings, "Pilot model loads"
      (model-loading delta), and `karu migrations add` writes no migration.
- [ ] 14.2 Job class tests. Verify "Unit test of the sample job" (two rows, two calls in order), paging over two pages
      of 100 and 3 rows, a refused command counted and not thrown, and a cancelled token stopping between pages.
- [ ] 14.3 Handler. Verify `RecalculatePremium` returns no change and the stored `premium` follows `IsPremium` after
      `Catalogue.RefreshPremium` runs (through `ExtensionTestHost` with the handler).
- [ ] 14.4 Fix the sample-based assertions. Verify the backend gate and the frontend gate are green, with the smoke test
      counting seven dev users and every other smoke test unchanged.

## 15. Sample escalation and job tests, docs

Files:
- New: `tests/Karu.Runtime.Tests/SampleEscalationApiTests.cs`, `SampleJobApiTests.cs` (the sample on SQLite and
  PostgreSQL with the test clock); a smoke test in `web/e2e/smoke.spec.ts` only if it runs without a test clock (for
  example owner.dev signs in and sees My approvals empty); otherwise none.
- Docs: ADR-0013 amendment (built: Quartz 4.7.3 in-memory store, `infra/jobs.yaml`, UTC, no overlap, no catch-up, run
  table; open: persistent store and clustering), ADR-0025 amendment (Q19 settled: escalation adds approvers, decides
  alone, once, one transaction, retried when nobody to add), ADR-0027 amendment (`escalated` built), `docs/adr/README.md`
  status lines if they list them, `docs/design/pilot-model/README.md` (Q19 settled and built; What-is-new rows for
  `escalate`, `escalated` and jobs), `docs/design/pilot-model/infra/jobs.yaml` (contracts with `queries`/`commands`),
  `docs/design/platform-tables.md` (`karu_job_run`, the escalation columns, the assignment source, the `Escalated`
  action).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet test Karu.slnx`,
then `cd web && npm ci && npm run build && npx playwright test`.

- [ ] 15.1 Sample escalation. Verify "Overdue product approval on the sample" and "Escalation approvers" on SQLite and
      PostgreSQL.
- [ ] 15.2 Sample job. Verify `NightlyPremiumRefresh` triggered on the sample runtime records a `Succeeded` run and
      "Job command" audit entries, and that a product whose `premium` was set wrong in the database is corrected.
- [ ] 15.3 Docs. Verify the amendments and the pilot README match the built keywords and say what stays open
      (persistent store, clustering, catch-up, run admin view, System requester, renderer marker for escalation).

## 16. Integration

- [ ] 16.1 Run `openspec validate add-jobs-and-escalation --strict`, the backend gate with `KARU_TEST_POSTGRES` set (no
      PostgreSQL test skipped) and the frontend gate on the merged branch. Verify all pass.
- [ ] 16.2 Start the sample runtime in Development on SQLite and on PostgreSQL; verify the log shows the scheduler with
      `NightlyPremiumRefresh` and `karu.ApprovalEscalation`, an upgraded database applies platform migration 4 once,
      and a restart marks a deliberately interrupted run `Failed`.
- [ ] 16.3 Walk the review focus of the phase-4 plan: jobs running twice or overlapping after a reschedule; a job
      running an unlisted command or query; row filters and permissions for System; cron seconds and time zones;
      escalating twice or after a decision; an escalation role with no users; any, all and atLeast with escalation
      approvers; escalation, audit and notification rows in one transaction on both dialects. Verify each by a named
      test or a recorded manual check.
