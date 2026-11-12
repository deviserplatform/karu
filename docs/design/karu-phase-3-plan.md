# Karu — Phase 3 plan: logic and workflows

Nov 1, 2026 · @Karthick · follows [karu-design-plan.md](karu-design-plan.md)

## Summary

Phase 2 is merged: references, queries, commands, state machines, roles and views run from YAML. Phase 3 adds the logic layer: C#
extensions, events, approvals, aggregates and notifications. It is built in nine stages, each one OpenSpec change with its own branch,
pull request and archive. Stage 3.10 closes the phase.

**Gate (from the design plan, made testable).** A developer adds a calculation, a rule, a command handler and an event subscriber in an
extension project, and a BA configures an approval and a notification in YAML, with **no change under `src/`**.

| In scope | Out of scope (later phase) |
| --- | --- |
| Pilot-model build steps 5, 6 and 7: extensions, approvals, children, value objects, `requiredWhen`, audit, row filter | Connector ports and adapters, jobs, OIDC, custom `.sql` queries (Phase 4) |
| The in-app half of step 8: notification rules and the in-app channel (ADR-0027) | Escalation (needs Quartz, Phase 4), email/Teams/Slack/Discord channels |
| Alter-column migrations (prerequisite, pilot Q9 and Q14) | Scenario tests runner (step 9), themes, CI changes (Phase 5) |

## Decisions settled up front

Each stage's propose prompt tells Opus to confirm these in `design.md` and not reopen them. Change one by telling Opus so in the prompt.

| Question | Decision | Stage |
| --- | --- | --- |
| Q8 Event subscribers | Run in the command's transaction; a failing subscriber rolls the command back. New ADR-0028 records it | 3.3 |
| Q4 Stored calculations | Recalculated when the owning record is saved, in the same transaction; a contract declares `reads:` (Q6) so the validator can check layers and cycles. Staleness when a *referenced* record changes is a stated limit | 3.2 |
| Q3 Value objects | Flattened columns (`billing_line1`) | 3.7 |
| Q18 Approver resolution | Roles in YAML; anything else is a C# contract of kind `approverResolver`. Delegation is out | 3.5 |
| Q19 Escalation | The `escalate` keyword waits for Phase 4 (Quartz) | 3.5 |
| Q17, Q22 Notifications | In-app only (plus `log` in development); message placeholders are plain substitution of the record's fields | 3.9 |

## Stages

Strictly sequential: Hermes runs one child at a time on the Pro plan (`max_concurrent_children: 1`), and parallel branches would collide in
`schemas/`, `Codes.cs` and `MetamodelBuilder.cs`. Stage 3.4 may move after 3.6 and 3.7 may move anywhere after 3.1.

| Stage | OpenSpec change | Delivers | Needs |
| --- | --- | --- | --- |
| 3.1 | `add-alter-migrations` | Add column, add index, drop, `renamedFrom` rename and type change from the model diff, SQLite (table rebuild) and PostgreSQL | none |
| 3.2 | `add-extension-sdk` | `contracts` (calculation, rule), SDK project with the untyped record API, in-process invoker, assembly discovery, load-time contract matching, `computed` and `stored` fields, `rules`, `reads` | 3.1 |
| 3.3 | `add-handlers-and-events` | `commandHandler` and `eventHandler` contracts, `handler`, `emits`, `events`, `subscribers`, same-transaction dispatch, ADR-0028 | 3.2 |
| 3.4 | `add-typed-records` | Roslyn source generator: typed record views and a base class per contract, never committed (ADR-0004) | 3.2, 3.3 |
| 3.5 | `add-approvals-engine` | Platform tables, `approvals:`, `[System]` permission, `$comment`, resolver contract, decision API, one-transaction rule, cancel on leaving the state | 3.1, 3.3 |
| 3.6 | `add-approvals-ui` | Metadata, "My approvals" page, Approvals list on a record, decision dialog, sample approval on `Product` | 3.5 |
| 3.7 | `add-children-and-value-objects` | `children`, child grids, `readonlyWhen` on collections, soft-delete cascade, `valueObjects` | 3.1 |
| 3.8 | `add-conditions-audit-row-filter` (built) | `requiredWhen`, field `readonlyWhen`, audit trail, `rowFilter` hook | 3.2, 3.7 |
| 3.9 | `add-notifications` | `notifications:`, platform tables, in-app and `log` channels, bell and "My notifications" page | 3.3, 3.5, 3.6 |
| 3.10 | none (docs) | Gate run, status tables, ADR statuses | all |

**Checkpoint after 3.5:** stop and re-confirm the scope of 3.7 to 3.9 before proposing them.

## How to run one iteration

Every stage follows the loop from [agent-dev-setup.md](../handoff/agent-dev-setup.md), in four copy-paste blocks. **Hermes** blocks go into
a `hermes` session started at the repository root; **Terminal** blocks go into a normal shell.

| Block | Where | What happens | Your gate |
| --- | --- | --- | --- |
| A Start and propose | Terminal, then Hermes | Branch, then Opus writes proposal, specs, design and tasks | Review, edit with `/openspec-update-change`, commit, open the PR |
| B Apply | Terminal, then Hermes | Sonnet workers build the task groups in waves; Opus merges and tests | Watch with Ctrl+T; `/stop` if it loops |
| C Verify and review | Terminal, then Hermes | Validate, run both gates, independent review | Read the review; fixes go back as a small wave |
| D Archive | Hermes, then Terminal | Delta specs fold into `openspec/specs/`; docs status lines updated | Merge the PR |

Rules that hold for every stage:

- **One agent per branch.** Hermes and Claude Code share the Pro limits; do not run both on the same branch at once.
- **No `openspec-verify-change` skill is installed** (`ls .hermes/skills`), so block C uses `openspec validate`, the two gates and `/review`. To get the skill, run `openspec config profile` (select verify) and `openspec update`.
- **Branches are `feat/<change>`**, commits are `<change>: group <n>`, and the planner is the only one who edits `openspec/`.
- **Slow host.** The repository is on `/mnt/d`; give `dotnet test` and git merges 600 s timeouts.
- **PostgreSQL gate.** Start the container first (`podman start karu-postgres`; first time, the `podman run` line in `src/Karu.Runtime/README.md`).
- **Hard groups.** If a task group fails twice, ask Opus to split it or do it itself; do not raise `max_iterations` first.
- **Packages.** No new NuGet or npm package unless the stage says so (only 3.4 does).

Shared prompt text, repeated in every block A so the session needs no memory of this file (shown as `<shared prompt text>` below; paste this
paragraph in its place):

> Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-phase-3-plan.md (this stage), the pilot-model
> README build order and the ADRs named above, and the newest folder in openspec/changes/archive/ as the pattern for proposal, design and
> tasks. Add only the keywords this change builds to the JSON Schemas. tasks.md must follow add-views: a dependency overview in waves,
> shared rules, and per group the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, the frontend gate where the
> renderer is touched, and disjoint files per group; split any group too large for one Sonnet session (150 turns). Do not implement
> anything. When done, run `openspec validate <change>` and list open questions.

---

## Stage 3.1 — `add-alter-migrations`

**Why first.** Stored calculations, children, value objects and platform fields all add columns to tables that already exist, and today
only new tables migrate. Without this, every later stage recreates the dev database.

**Scope.** `karu migrations add` diffs the model against the last snapshot and writes add column, add index (partial unique indexes
included), drop column or index, rename (`renamedFrom`) and type change. SQLite rebuilds the table (copy, drop, rename); PostgreSQL uses
`ALTER`. Both dialects write the same number and name. Startup refuses to serve if the schema and model disagree.
**Relies on:** ADR-0006, ADR-0021, ADR-0022. **Models touched:** none (tooling and persistence). **Out of scope:** SQL Server, data migrations.
**Gate:** in the sample, add a field and rename another with `renamedFrom`, generate and apply the scripts on SQLite and PostgreSQL without
recreating the database, and keep existing rows.

**A. Start and propose**

```bash
git switch main && git pull && git switch -c feat/add-alter-migrations
hermes
```

```text
/openspec-propose add-alter-migrations: extend migration generation from the model diff beyond new tables. Support add column, add index
(including the partial unique index for soft delete), drop column and index, rename via the renamedFrom hint, and column type change.
SQLite recreates the table (create new, copy rows, drop old, rename) inside one transaction; PostgreSQL uses ALTER. Scripts are pure SQL
under migrations/<dialect>/ with the same number and name per dialect. Existing rows must survive. Startup must still refuse to serve when
schema and model disagree. Relies on ADR-0006, ADR-0021, ADR-0022 and pilot-model questions 9 and 14. Touches no YAML model; it changes
the migration generator, the dialect providers' DDL generators and the runner. No new package. Do not add SQL Server. <shared prompt text>
```

**B. Apply** (after you merged the proposal PR or committed the artifacts)

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-alter-migrations
```

**C. Verify and review**

```bash
export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-alter-migrations && dotnet test Karu.slnx
```

```text
/review the add-alter-migrations branch against its proposal and specs. Focus: data loss on SQLite table rebuild (indexes, defaults,
foreign keys, soft-delete partial indexes), rename detection guessing wrongly, the two dialects diverging, scripts that are not idempotent
in the journal, and tests that only cover SQLite.
```

**D. Archive**

```text
/openspec-archive-change add-alter-migrations
```

```bash
git add -A && git commit -m "add-alter-migrations: archive" && git push -u origin feat/add-alter-migrations
```

Then open the PR and merge it.

---

## Stage 3.2 — `add-extension-sdk`

**Scope.** The `contracts` keyword (kinds `calculation` and `rule`), an SDK project `Karu.Extensions.Sdk` with the untyped record API
(`order.Get<decimal>("total")`), one in-process invoker with JSON-serialisable input and output (ADR-0005), discovery of `extensions/*`
class libraries, and load-time matching: a contract without an implementation, an implementation without a contract, or a signature
mismatch fails with file:line and a new KARU code. Fields get `computed: <Calculation>` and `stored: true` (the added column comes from
stage 3.1). `rules: [..]` run in the command engine and on create and update; a rule error maps back to a field. Contracts may declare
`reads:`. Test helpers let a developer unit-test an extension without the runtime. The sample gets an extension project with one stored
calculation and one rule on `Product`.
**Relies on:** ADR-0002, ADR-0004, ADR-0005, ADR-0018, ADR-0023; pilot-model Q4, Q6. **Models touched:** application model, new
`extensions/` convention. **Out of scope:** handlers and events (3.3), typed records (3.4), out-of-process hosting.
**Gate:** a developer adds a stored calculation and a rule to the sample by writing only code in the extension project plus YAML; a
misspelt contract name stops the load.

**A. Start and propose**

```bash
git switch main && git pull && git switch -c feat/add-extension-sdk
hermes
```

```text
/openspec-propose add-extension-sdk: contracts of kind calculation and rule, the Karu.Extensions.Sdk project with an untyped record API,
an in-process invoker behind one interface with JSON-serialisable input and output, discovery of class libraries under the model's
extensions/ folder, and load-time matching of contracts to implementations with new KARU diagnostic codes giving file and line. Add
computed and stored fields (stored columns come from add-alter-migrations; recalculate on save of the owning record in the same
transaction), rules on entities and commands with errors mapped to fields, reads: on contracts so the validator can check layer rules and
cycles, test helpers for extension unit tests, and a sample extension project with one stored calculation and one rule on Product. Relies
on ADR-0002, 0004, 0005, 0018, 0023 and pilot-model questions 4 and 6; settled already: stored calculations recalculate on save, and
staleness when a referenced record changes is a stated limit. Touches the application model and adds an extensions convention; the
application model must not reference UI or infrastructure. Anything with a branch or loop lives in the C# extension, never YAML. No new
package. Plan the groups as: schema and metamodel, SDK and invoker, discovery and validation, engine integration (calculation and rule),
sample and docs. <shared prompt text>
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-extension-sdk
```

**C. Verify and review**

```bash
export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-extension-sdk && dotnet test Karu.slnx
dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice
cd web && npm ci && npm run build && npx playwright test
```

```text
/review the add-extension-sdk branch against its proposal and specs. Focus: extension exceptions leaking to clients, rule errors that
cannot be mapped to a field, calculations run outside the transaction, assembly loading (duplicate or missing assemblies, versions),
contracts whose inputs are not JSON-serialisable, layer-rule violations through reads:, and hidden logic creeping into YAML.
```

**D. Archive**

```text
/openspec-archive-change add-extension-sdk
```

```bash
git add -A && git commit -m "add-extension-sdk: archive" && git push -u origin feat/add-extension-sdk
```

---

## Stage 3.3 — `add-handlers-and-events`

**Scope.** Contract kinds `commandHandler` and `eventHandler`. Commands (explicit ones, and create, update and delete in their explicit
form) accept `handler:` and `emits:`; features declare `events:` and `subscribers:`. Events fire only when listed in `emits` (ADR-0023).
Dispatch runs in the command's transaction, so a failing subscriber rolls the command back. Write **ADR-0028** (same-transaction
subscribers, with the outbox as the stated exit if a subscriber ever needs to be slow or external). The sample adds one handler and one
subscriber.
**Relies on:** ADR-0005, ADR-0023; pilot-model Q8. **Models touched:** application model. **Out of scope:** an outbox, external delivery.
**Gate:** a subscriber that throws leaves no change in the database; a command without `emits` fires nothing.

**A. Start and propose**

```bash
git switch main && git pull && git switch -c feat/add-handlers-and-events
hermes
```

```text
/openspec-propose add-handlers-and-events: contract kinds commandHandler and eventHandler on the SDK from add-extension-sdk; handler,
emits, events and subscribers keywords; handlers and emits also on the explicit create, update and delete command forms; events fire only
when listed in emits. Subscribers run synchronously inside the command's transaction and a failure rolls everything back (pilot-model
question 8 is decided this way). Also write docs/adr/0028-same-transaction-event-subscribers.md in the repo's MADR format, add it to
docs/adr/README.md, and name the outbox as the future exit. Sample: one command handler and one event subscriber. Relies on ADR-0005 and
ADR-0023. Touches the application model only. No new package. Plan groups: schema and metamodel, SDK contracts, command engine
integration, event dispatcher, sample and ADR. <shared prompt text>
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-handlers-and-events
```

**C. Verify and review**

```bash
export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-handlers-and-events && dotnet test Karu.slnx
dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice
```

```text
/review the add-handlers-and-events branch against its proposal and specs. Focus: subscriber exceptions that commit partial work,
subscribers re-entering the command engine and looping, event ordering, events emitted without being declared, handlers bypassing
permissions or the state machine, and the transaction boundary on both dialects.
```

**D. Archive**

```text
/openspec-archive-change add-handlers-and-events
```

```bash
git add -A && git commit -m "add-handlers-and-events: archive" && git push -u origin feat/add-handlers-and-events
```

---

## Stage 3.4 — `add-typed-records`

**Scope.** A Roslyn incremental source generator reading `*.app.yaml` as AdditionalFiles. It emits typed views over the record and one
abstract base class per contract, so a renamed YAML field or contract breaks the extension build, not production. Nothing generated is
committed. The generator shares the runtime's YAML reader as one source file. The sample extension moves to the typed API.
**Relies on:** ADR-0004 (and its consequences: ship YamlDotNet beside the generator; CI builds consumers with `UseSharedCompilation=false`).
**Dependencies:** this stage and no other may add `Microsoft.CodeAnalysis.CSharp` (MIT) and `Microsoft.CodeAnalysis.Analyzers`; the prompt
names them so `AGENTS.md` is satisfied. **Out of scope:** generating anything for other languages.
**Gate:** renaming a field in the sample's YAML makes the sample extension fail to compile.

**A. Start and propose**

```bash
git switch main && git pull && git switch -c feat/add-typed-records
hermes
```

```text
/openspec-propose add-typed-records: the Roslyn incremental source generator from ADR-0004. Input: *.app.yaml as AdditionalFiles. Output
(never committed): a typed view over the untyped record per entity, and an abstract base class per contract (calculation, rule,
commandHandler, eventHandler) so name, kind, input and output are compiler-checked. Share the runtime's YAML reader as a single source
file. Ship YamlDotNet beside the generator under analyzers/dotnet/cs; the SDK's tests and CI build consumers with
UseSharedCompilation=false. Migrate the sample extension project to the typed API and show that renaming a YAML field breaks its build.
Packages allowed for this change only: Microsoft.CodeAnalysis.CSharp and Microsoft.CodeAnalysis.Analyzers (MIT); no others. Check the
spikes/ folder for the earlier generator spike and reuse it. Touches no model schema. <shared prompt text>
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-typed-records
```

**C. Verify and review**

```bash
export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-typed-records && dotnet test Karu.slnx -p:UseSharedCompilation=false
```

```text
/review the add-typed-records branch against its proposal and specs. Focus: generator performance on every keystroke (incremental
caching), a missing analyzer dependency that surfaces only as warning CS8785, generated code leaking into Git, the shared YAML reader
drifting from the runtime copy, and licence of every package added.
```

**D. Archive**

```text
/openspec-archive-change add-typed-records
```

```bash
git add -A && git commit -m "add-typed-records: archive" && git push -u origin feat/add-typed-records
```

---

## Stage 3.5 — `add-approvals-engine`

**Scope.** Platform migrations for `karu_user`, `karu_entity_type`, `karu_approval_definition`, `_request`, `_step` and `_assignment` on both
dialects ([platform-tables.md](platform-tables.md)), and registry sync at startup. The `approvals:` keyword: `trigger: { enters }`,
ordered `steps` (approvers by role, `rule` any, all or `{ atLeast: n }`, optional `when`), `onApproved`, `onRejected` with `$comment`. A
`[System]` permission for commands the platform runs. A C# contract of kind `approverResolver`. API to list my approvals and decide with a
comment. Each decision, the on-approved or on-rejected command and its audit entries commit in one transaction (ADR-0025); any failure
rolls back and the approval stays pending. Leaving the trigger state cancels pending approvals. The request records `model_commit`.
**Relies on:** ADR-0012, ADR-0022, ADR-0025; pilot-model Q15, Q16, Q18. **Models touched:** application model, platform tables.
**Out of scope:** the renderer (3.6), `escalate`, delegation, notifications (3.9).
**Gate:** with the sample's approval on `Product`, a Manager decision publishes the product; a failing on-approved command rolls the decision
back; moving the product out of the trigger state cancels the request.

**A. Start and propose**

```bash
git switch main && git pull && git switch -c feat/add-approvals-engine
hermes
```

```text
/openspec-propose add-approvals-engine: multi-step approvals as platform records per ADR-0025 and docs/design/platform-tables.md. Add
migrations for karu_user (created at first sign-in from the dev identity), karu_entity_type and karu_approval_definition/request/step/
assignment on SQLite and PostgreSQL, with registry rows synced from the metamodel at startup. Add the approvals: keyword (trigger.enters,
ordered steps, approvers by role, rule any|all|{atLeast: n}, optional when, onApproved, onRejected with $comment), the [System]
permission that only the platform may use, an approverResolver contract kind, and API endpoints to list my pending approvals and decide
with a comment. Each decision plus the on-approved/on-rejected command and its audit/event work commit in one transaction; any failure rolls
all back and leaves the approval pending. Moving the record out of the trigger state cancels pending approvals. Store model_commit on the
request. Settled: roles in YAML, anything else a C# resolver; delegation is out; the escalate keyword is NOT built here (Phase 4 with
Quartz). Sample: a Manager approval that must pass before PublishProduct completes (Product Draft to Active). Relies on ADR-0012, 0022,
0025; pilot-model questions 15, 16 and 18. No renderer work in this change. No new package. Plan groups: platform migrations and registry,
schema and metamodel, approval engine, decision API, system permission and cancel, sample. This is a large change; make groups small.
<shared prompt text>
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-approvals-engine
```

**C. Verify and review**

```bash
export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-approvals-engine && dotnet test Karu.slnx
dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice
```

```text
/review the add-approvals-engine branch against its proposal, specs and ADR-0025. Focus: the one-transaction rule on both dialects,
two approvers deciding at once (double completion), a user running a [System] command directly, an approver who loses their role
mid-flight, the open-request unique index, cancel on leaving the state, registry rows after a rename, and permission checks on the decision
API.
```

**D. Archive**

```text
/openspec-archive-change add-approvals-engine
```

```bash
git add -A && git commit -m "add-approvals-engine: archive" && git push -u origin feat/add-approvals-engine
```

**Checkpoint:** before stage 3.6, re-read stages 3.7 to 3.9 and confirm they still fit.

---

## Stage 3.6 — `add-approvals-ui`

**Scope.** The metadata API carries the approvals a user may decide and those on a record. The renderer gets a platform page "My approvals", an
Approvals list on each record's detail page, and a decide-with-comment dialog (approve, reject). `karu ui --user` prints them. The sample's
`Product` approval is usable from the browser. Playwright tests cover both pages and the dialog.
**Relies on:** ADR-0007, ADR-0008, ADR-0024, ADR-0025. **Models touched:** UI model (defaults only, no new YAML keywords expected).
**Out of scope:** notifications, bulk decisions.
**Gate:** in the browser, a Manager publishes a product, the approver sees it under My approvals, approves with a comment, and the record shows
the decision.

**A. Start and propose**

```bash
git switch main && git pull && git switch -c feat/add-approvals-ui
hermes
```

```text
/openspec-propose add-approvals-ui: the renderer and metadata for the approvals built in add-approvals-engine. A platform page "My
approvals" (pending assignments of the current user, with record link and step), an Approvals list on each record's detail page (steps,
approvers, status, comments), and a dialog to approve or reject with a comment. Effective UI per user and `karu ui --user` include them.
Defaults only, computed at runtime per ADR-0007; add a UI schema keyword only if unavoidable. Use the existing templates and theme tokens,
no CSS class names in the model. Playwright tests for My approvals, the record list, and the dialog; follow the existing tests in web/.
No new npm package. Relies on ADR-0007, 0008, 0024, 0025. Plan groups: metadata endpoints, renderer pages, dialog, karu ui output, sample and
Playwright. <shared prompt text>
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-approvals-ui
```

**C. Verify and review**

```bash
export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-approvals-ui && dotnet test Karu.slnx
cd web && npm ci && npm run build && npx playwright test
```

```text
/review the add-approvals-ui branch against its proposal and specs. Focus: the UI offering a decision the server would refuse,
approvers seeing other people's assignments, stale lists after a decision, empty and error states, and keyboard and mobile layout of the dialog.
```

**D. Archive**

```text
/openspec-archive-change add-approvals-ui
```

```bash
git add -A && git commit -m "add-approvals-ui: archive" && git push -u origin feat/add-approvals-ui
```

---

## Stage 3.7 — `add-children-and-value-objects`

**Scope.** Aggregates: `aggregate: true` and `children:` (for example `lines: OrderLine`), child collections edited inside the parent's
detail page as nested grids, `readonlyWhen` on a child collection, and soft-delete cascading from root to children (ADR-0022). Value objects:
`valueObjects:` and `value: Address`, stored as flattened columns (pilot Q3), with the add-column migrations from stage 3.1. The sample gets
a small aggregate and one value object (candidates: a `Customer` with an `Address`, or a `Product` with `Dimensions`; Opus proposes).
**Relies on:** ADR-0022, ADR-0023; pilot-model Q3. **Models touched:** application model, UI defaults. **Out of scope:** `requiredWhen`
(3.8), orders/returns features.
**Gate:** a parent with children saves and soft-deletes with its children; a value object round-trips on SQLite and PostgreSQL.
**Status:** built (change add-children-and-value-objects, 2026-11-10): the sample's `customers` feature (`Customer` with `Address` and `addresses`), migration 0004, Block/Unblock with `readonlyWhen`, and smoke tests on the real runtime.

**A. Start and propose**

```bash
git switch main && git pull && git switch -c feat/add-children-and-value-objects
hermes
```

```text
/openspec-propose add-children-and-value-objects: aggregates with children (aggregate: true, children: { lines: OrderLine }), saved and
validated with the root in one transaction, nested child grids on the default detail page, readonlyWhen on a child collection, and
soft-delete cascade from root to children per ADR-0022 (a record that live records still reference cannot be deleted). Value objects:
valueObjects: and value: <Name> fields stored as flattened columns (decided, pilot-model question 3), migrations through
add-alter-migrations. Pick a small sample aggregate and one value object that fit samples/backoffice and say why. Relies on ADR-0022,
0023 and pilot-model question 3. Touches the application model and UI defaults (no new UI keywords unless needed). No new package. Plan
groups: schema and metamodel, persistence and migrations, command engine for aggregates, query/lookup effects, renderer child grids, sample.
<shared prompt text>
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-children-and-value-objects
```

**C. Verify and review**

```bash
export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-children-and-value-objects && dotnet test Karu.slnx
cd web && npm ci && npm run build && npx playwright test
```

```text
/review the add-children-and-value-objects branch against its proposal and specs. Focus: partial saves of an aggregate, cascade
delete missing a level, unique fields on children, value-object columns clashing with entity field names, queries reaching into value
objects, and migrations on existing rows.
```

**D. Archive**

```text
/openspec-archive-change add-children-and-value-objects
```

```bash
git add -A && git commit -m "add-children-and-value-objects: archive" && git push -u origin feat/add-children-and-value-objects
```

---

## Stage 3.8 — `add-conditions-audit-row-filter`

**Scope.** `requiredWhen` and field-level `readonlyWhen` (structured conditions, enforced on the server, reflected by the UI). The audit
trail ([ADR-0018](../adr/0018-cross-cutting-scope.md)): a platform table written by the command engine in the command's transaction with who,
when, command and changed fields; erased personal values must not stay in it. The `rowFilter` hook: a contract of kind `rowFilter` that the
query engine applies after the soft-delete condition to lists, lookups and counts. The sample gets one of each.
**Relies on:** ADR-0002, ADR-0018, ADR-0022, ADR-0023; pilot-model Q7 (record only: developer SQL needing `unfiltered` is Phase 4).
**Models touched:** application model, platform tables. **Out of scope:** custom SQL queries, purge of personal data (still to be decided).
**Gate:** every command leaves an audit entry; a row filter hides rows in list, lookup and count for a role.
**Status:** built (change add-conditions-audit-row-filter, 2026-11-11): `Customer.taxNumber` with `requiredWhen` (migration 0005), `Product.price` with `readonlyWhen`, the `ProductsForRole` row filter, the audit trail tables, and smoke tests on the real runtime. Purge of personal data and `.sql` filtering stay open.

**A. Start and propose**

```bash
git switch main && git pull && git switch -c feat/add-conditions-audit-row-filter
hermes
```

```text
/openspec-propose add-conditions-audit-row-filter: requiredWhen and field-level readonlyWhen using the structured condition grammar
(ADR-0002), enforced on the server and reflected in the UI; the audit trail from ADR-0018 as a karu_ platform table written by the command
engine in the command's transaction (user, time, command, entity type, record id, changed fields; design it so a later purge can erase
personal values without leaving them in the trail); and the rowFilter hook, a contract of kind rowFilter applied by the query engine after
the soft-delete condition to lists, lookups, counts and related lists. Write the new table as a migration for both dialects.
Sample: one requiredWhen, one readonlyWhen, one rowFilter written in the sample extension project. Pilot-model question 7 is only noted
(developer SQL queries come in Phase 4). Relies on ADR-0002, 0018, 0022, 0023. Touches the application model and platform tables. No new
package. <shared prompt text>
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-conditions-audit-row-filter
```

**C. Verify and review**

```bash
export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-conditions-audit-row-filter && dotnet test Karu.slnx
cd web && npm ci && npm run build && npx playwright test
```

```text
/review the add-conditions-audit-row-filter branch against its proposal and specs. Focus: a row filter missing from one query path
(count, lookup, related list), requiredWhen enforced only in the browser, audit entries written outside the transaction or missed by
system-run commands, personal values copied into the audit trail, and a rowFilter that throws.
```

**D. Archive**

```text
/openspec-archive-change add-conditions-audit-row-filter
```

```bash
git add -A && git commit -m "add-conditions-audit-row-filter: archive" && git push -u origin feat/add-conditions-audit-row-filter
```

---

## Stage 3.9 — `add-notifications`

**Scope.** `notifications:` rules in the application model (`trigger` on an event or an approval step, `to: { role | approvers |
requester }`, localisation-ready `message` with `{field}` placeholders). Platform tables `karu_notification_channel`,
`_definition`, `karu_notification` and `_delivery` ([platform-tables.md](platform-tables.md)). A channel is a C# contract bound in
`infra/notifications.yaml`; the MVP ships `inApp` (delivered at insert) and a development `log` channel. Rows are written in the business
transaction, so a rolled-back change notifies nobody. The renderer gets a bell with an unread count and a "My notifications" page.
**Relies on:** ADR-0018, ADR-0026 (contract style), ADR-0027; pilot-model Q17, Q21, Q22. **Models touched:** application model,
infrastructure model, UI defaults. **Out of scope:** email and chat channels, preferences, digests, approve links.
**Gate:** an approval request notifies its approvers in-app in the same transaction; a rolled-back request sends nothing.
**Status:** built (change add-notifications, 2026-11-12): `notifications:` rules, platform migration 3, the SDK channel contract, `inApp` and `log` channels bound in `infra/notifications.yaml`, deliveries sent by a worker after commit with retries, the bell and My notifications page, the sample rule `ProductAwaitsApproval` (no application migration), and a smoke test on the real runtime. `channels:` on a rule, an external channel, preferences, digests and approve links stay open.

**A. Start and propose**

```bash
git switch main && git pull && git switch -c feat/add-notifications
hermes
```

```text
/openspec-propose add-notifications: the generic notification mechanism of ADR-0027, in-app only. notifications: rules in the application
model (trigger on a declared event or an approval step, to: role | approvers | requester, localisation-ready message with plain {field}
substitution), platform tables from docs/design/platform-tables.md (channel, definition, notification, delivery) with registry sync, a
channel contract in the SDK, infra/notifications.yaml binding channels (inApp delivered at insert; log for development), rows written in
the business transaction, and delivery to non-inApp channels after commit (built for the contract, exercised by the log channel only). The
renderer gets a bell with unread count and a My notifications page with mark-as-read. Settled: in-app only for the MVP, plain
substitution of the triggering record's fields, no preferences, digests or approve links. Sample: notify Managers when a product awaits
approval. Relies on ADR-0018, 0026, 0027 and pilot-model questions 17, 21, 22. Touches the application model, the infrastructure model and
UI defaults. No new package. Plan groups: schema and metamodel, platform tables, notification service, channels and infra binding,
endpoints, renderer, sample. <shared prompt text>
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-notifications
```

**C. Verify and review**

```bash
export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-notifications && dotnet test Karu.slnx
dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice
cd web && npm ci && npm run build && npx playwright test
```

```text
/review the add-notifications branch against its proposal and specs. Focus: notifications surviving a rollback, users reading other
users' notifications, message text injected into HTML, channel adapter failures blocking the business change, rendered message changing when
the template changes, and unread counts going stale.
```

**D. Archive**

```text
/openspec-archive-change add-notifications
```

```bash
git add -A && git commit -m "add-notifications: archive" && git push -u origin feat/add-notifications
```

---

## Stage 3.10 — Phase 3 gate and documents

No OpenSpec change; this is a direct Hermes task.

**Gate checklist** (tick each by running it, on SQLite and PostgreSQL):

- [ ] `git diff` of the gate scenario touches nothing under `src/`: add a new calculation, rule, handler and subscriber to the sample extension project and an approval and a notification in YAML, and run the app.
- [ ] `dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice` is clean; a deliberate typo in a contract name fails with file:line.
- [ ] A subscriber failure rolls back the command; an approval decision rolls back with a failing on-approved command; a rolled-back change leaves no notification.
- [ ] `dotnet test Karu.slnx` (with `KARU_TEST_POSTGRES`) and `cd web && npm ci && npm run build && npx playwright test` are green.

```bash
git switch main && git pull && git switch -c docs/phase-3-close
hermes
```

```text
Close Phase 3 in the docs only; do not edit src/, tests/, web/ or openspec/. (1) In docs/design/karu-design-plan.md update the build-status
table: mark add-views archived, add one row per Phase 3 change from docs/design/karu-phase-3-plan.md with its real archive date from
openspec/changes/archive/, and add a one-line follow-up to the roadmap saying Phase 3 is done. (2) In docs/design/pilot-model/README.md update
"Suggested build order" (steps 5 to 7 and the in-app part of 8 done) and the "What is new" table with the built keywords (contracts, computed,
stored, rules, handler, emits, events, subscribers, approvals, children, valueObjects, requiredWhen, notifications). Resolve questions 4, 6,
8, 17, 18, 22 with the decision made. (3) In docs/design/platform-tables.md replace "design draft" wording with what is built. (4) In
docs/adr/README.md add ADR-0028 if the table lacks it, and set the status of ADRs 0004, 0025 and 0027 to match reality, noting what stays
open (escalation, delegation, external channels). Keep each edit minimal and check every claim against the code and the archive. Commit as
"docs: close phase 3".
```

Then run the gate checklist, push, open the PR and merge it. Next is Phase 4 (infrastructure): connector ports and adapters, OIDC, jobs and
escalation, data providers, custom SQL queries.

---

## Risks and checkpoints

| Risk | Why it matters | Mitigation |
| --- | --- | --- |
| Stages 3.2 and 3.5 are large | A Sonnet child stops at 150 turns and returns `truncated: true` | The propose prompt asks for small groups; split a failing group instead of raising the limit |
| Same-transaction subscribers | One bad subscriber blocks a command, and long subscribers hold the SQLite write lock | ADR-0028 states it and names the outbox as the exit |
| Stored calculations go stale | A referenced record changes, the stored total does not | `reads:` plus recompute on save; the limit is stated in design.md |
| YAML drifts toward a DSL | Conditions, `when` and message placeholders invite logic | Review every new keyword against principle 1; logic goes to a contract |
| Silent weak review | No verify skill is installed | Block C runs both gates and `/review` with a focus list; install the skill if you want it |
| Shared Pro limits | Hermes and Claude Code draw on one allowance | One agent at a time; check Settings → Usage between stages |
| Hosting on `/mnt/d` | Builds and merges are slow | 600 s timeouts; moving the repo to `~/src/karu` would help |
