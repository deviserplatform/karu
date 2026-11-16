# Karu — Phase 4 plan: infrastructure

Nov 13, 2026 · @Karthick · follows [karu-design-plan.md](karu-design-plan.md) and [karu-phase-3-plan.md](karu-phase-3-plan.md)

## Summary

Phase 3 is merged: extensions, events, approvals, aggregates, conditions, audit and in-app notifications run from YAML and C#. Phase 4
connects Karu to the outside world: outside services through ports, scheduled jobs with approval escalation, real sign-in through
OpenID Connect, and developer-written SQL reports. It is **four OpenSpec changes and one docs stage**, run in order.

**Gate (the design plan's "real sign-in and integrations work", made testable).** In the sample, with no change under `src/`: a command
handler calls an outside service through a port, a scheduled job runs a command, an overdue approval escalates and notifies, a user signs
in through an OIDC provider with roles from claims, and a `.sql` report with a parameter runs on SQLite and PostgreSQL.

| In scope | Out of scope |
| --- | --- |
| Connector ports, adapters, settings and secrets (ADR-0026, pilot Q11) | Data providers as query sources (pilot Q1, Q23): no pilot feature needs one yet; built when one does |
| Quartz jobs and approval escalation (ADR-0013, Q19) | Approval delegation and reassignment |
| OIDC sign-in and claim-to-role mapping (ADR-0012) | Email, Teams, Slack and Discord channels (D27: in-app only for the MVP; email comes first afterwards) |
| `.sql` queries and query `params` (ADR-0021, Q7) | Scenario tests, themes, CI (Phase 5); the outbox; purge of personal data |

## Decisions settled up front

Each propose prompt below already contains these, so Opus confirms them in `design.md` and does not reopen them. To change one, edit the
prompt before you paste it.

| Question | Decision | Stage |
| --- | --- | --- |
| Q11 Settings and secrets | `{ setting: Name }` reads .NET configuration; `{ secret: Name }` reads an environment variable (user secrets in Development). Values never appear in logs, errors, metadata or `karu ui`. `karu validate` checks syntax only; startup fails, naming the setting but not its value, when a needed value is missing | 4.1 |
| Port calls and transactions | A command handler calls its ports inside the command's transaction; a failure rolls back. An outside effect that succeeded before a rollback is not undone: a stated limit, with the request id passed to adapters as an idempotency key and the outbox as the exit. Event subscribers still make no outside calls (ADR-0028) | 4.1 |
| Quartz store | In-memory store. Due work (escalation deadlines, run history) lives in Karu's own tables, so a restart loses nothing; a run missed while the host was down is not caught up. Schedules run in UTC. Quartz's persistent store and clustering wait for containers | 4.2 |
| What a job may do | A job is a C# contract (`kind: job`) in `infra/jobs.yaml`. It runs as `System` and may run only the queries and commands its contract lists, through the normal engines (permissions, rules, audit, events, notifications). Each command is its own transaction | 4.2 |
| Q19 Escalation | `escalate: { after: <ISO 8601 duration>, to: { role } }` on a step. When an active step is overdue, a built-in platform job adds that role's users as extra approvers (the original approvers keep theirs), fires the approval event `escalated` once, and audits it, all in one transaction. An escalation approver's decision decides the step alone | 4.2 |
| Sign-in shape | Server-side OIDC (authorization code with PKCE) and a cookie session; tokens never reach the browser; antiforgery on unsafe calls through Angular's built-in XSRF support. Karu works with any standard OIDC provider in production (Entra ID, Keycloak, Auth0 and so on); each app picks its own, as configuration only. For development, Karu ships a small OpenIddict server (.NET, Apache 2.0) that signs in the model's `devIdentity` users | 4.3 |
| Roles from claims | Roles come from one configured claim and are kept only when declared in `app.yaml`; an `identityAdapter` C# contract maps anything else. Roles are stored per user at each sign-in, so approvals, escalation and notifications by role find users who are offline. A user who never signed in gets no assignment (stated limit) | 4.3 |
| Q7 Developer SQL | A `sql:` query runs in a read-only database session, uses files named `<Query>.<dialect>.sql`, declares `params`, `columns` and `reads`, needs an explicit permission entry, and must say `unfiltered: true` when it reads an entity with a row filter. It has no paging, sorting or user filters, and results are capped. Startup checks the active dialect's file and its columns | 4.4 |

## Stages

| Stage | OpenSpec change | Delivers | Needs |
| --- | --- | --- | --- |
| 4.1 | `add-connector-ports` | `ports`, `uses`, `infra/connectors.yaml`, settings and secrets, adapter discovery and load-time matching, SDK port client and test fakes | none |
| 4.2 | `add-jobs-and-escalation` | Quartz host, `infra/jobs.yaml`, `job` contracts, job run table, `escalate`, the `escalated` notification trigger | 4.1 |
| 4.3 | `add-oidc-sign-in` | `provider` in `infra/identity.yaml`, cookie session, sign-in and sign-out in the renderer, roles from claims, stored user roles, OpenIddict development server | 4.1, 4.2 |
| 4.4 | `add-sql-queries` | `params` on queries, `sql:` queries with per-dialect files, read-only report pages | none |
| 4.5 | none (docs) | Gate run, status tables, ADR statuses | all |

Strictly sequential: Hermes runs one child at a time on the Pro plan (`max_concurrent_children: 1`), and parallel branches collide in
`schemas/`, `Codes.cs` and `MetamodelBuilder.cs`. Stage 4.4 may move first if you need reports sooner.

## How to run one iteration

Each stage is four copy-paste blocks, the same loop as Phase 3. **Terminal** blocks go into a normal shell at the repository root;
**Hermes** blocks go into a `hermes` session started at the repository root. Every Hermes prompt below is complete: paste it as it is.

| Block | Where | What happens | Your gate |
| --- | --- | --- | --- |
| A Propose | Terminal, then Hermes, then Terminal | Branch; Opus writes proposal, specs, design and tasks; you commit | Read the proposal; fix it with `/openspec-update-change` before committing |
| B Apply | Terminal, then Hermes | Sonnet workers build the task groups in waves; Opus merges and tests | Watch with Ctrl+T; `/stop` if it loops |
| C Verify | Terminal, then Hermes | Both gates, then an independent `/review` | Read the review; send fixes back with the fix prompt below |
| D Archive | Hermes, then Terminal | Delta specs fold into `openspec/specs/`; commit, push, PR | Merge the PR |

**Fix prompt** (block C, when the review finds problems; replace the numbers and the change name):

```text
Fix review findings 1, 2 and 4 for <change> as one small wave of task groups, then rerun the backend gate with KARU_TEST_POSTGRES and,
if the renderer changed, the frontend gate. Report what you fixed and what you left, with reasons.
```

Rules for every stage:

- **One agent per branch.** Hermes and Claude Code share the Pro limits; do not run both on the same branch at once.
- **Names.** Branches are `feat/<change>`; worker commits are `<change>: group <n>`; only the planner edits `openspec/`.
- **Slow host.** The repository is on `/mnt/d`; give `dotnet test` and git merges 600 s timeouts.
- **PostgreSQL.** Run `podman start karu-postgres` before block B (first time: the `podman run` line in `src/Karu.Runtime/README.md`).
- **Hard groups.** If a task group fails twice, ask Opus to split it or do it itself; do not raise `max_iterations` first.
- **Packages.** No new NuGet or npm package except the ones a stage names (only 4.2 and 4.3 add any).
- **No verify skill** is installed (`ls .hermes/skills`), so block C uses `openspec validate`, the gates and `/review`.

---

## Stage 4.1 — `add-connector-ports`

**Status:** done and archived 2026-11-13; connector ports, bindings, settings and secrets built; data providers deferred until a feature needs one.

**Why first.** Every later integration needs the settings and secrets syntax, and the pilot's orders and returns features need ports.

**Scope.** `ports:` in a feature (`kind: connector`, `operations` with JSON-serialisable input and output), `uses: [Port]` on
`commandHandler` contracts, and `infra/connectors.yaml` binding each port to an adapter class with `settings` and a `timeout`. Load fails
with file:line when a used port is unbound, an adapter is missing or an operation's types differ. A handler gets a port client by name and
never sees the adapter. The test helpers accept fake ports. Sample: one port used by one command handler, with a fake adapter for
development and an HTTP adapter tested against a stub server.
**Relies on:** ADR-0005, ADR-0015, ADR-0026; pilot Q11. **Models touched:** application, infrastructure.
**Gate:** the handler calls the port through the fake adapter; switching to the HTTP adapter is one line in `infra/connectors.yaml`; a
missing secret stops startup and names the secret without its value.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-connector-ports
hermes
```

```text
/openspec-propose add-connector-ports: connector ports per ADR-0026. A feature declares ports: (kind connector, operations with
JSON-serialisable input and output: scalar types and value objects); commandHandler contracts declare uses: [Port], qualified as
Feature.Port across features (ADR-0015). infra/connectors.yaml binds each port to an adapter, a C# class in an extension project, with
settings and an optional timeout. Settle pilot-model question 11: { setting: Name } reads .NET configuration and { secret: Name } reads an
environment variable (user secrets in Development); values never appear in logs, errors, metadata or karu ui; karu validate checks syntax
only, and startup fails, naming the setting but never its value, when a needed value is missing. Load fails with file, line and a new KARU
code when a used port is unbound, an adapter is missing, or an operation's types differ. The SDK gives a handler a port client by name (it
never sees the adapter class); adapters get an HttpClient with the binding's timeout and the command's request id to pass on as an
idempotency key. Settled: port calls happen inside the command's transaction and a failure rolls back; an outside effect that succeeded
before a rollback is not undone (state the limit; the outbox is the exit); eventHandler contracts may not use ports (ADR-0028). Test
helpers accept fake port clients. Sample: one small port used by one command handler, with a fake adapter for development and an HTTP
adapter tested against a local stub server (candidate: a TaxRegistry port in customers that verifies Customer.taxNumber; propose another if
it fits better). Data providers are out of scope. Touches the application and infrastructure models. No new package. Plan groups: schema
and metamodel, settings and secrets, SDK and adapter discovery, command-handler integration and errors, sample and docs.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-phase-4-plan.md (this stage), the
pilot-model README and the ADRs named above, and the newest folder in openspec/changes/archive/ as the pattern for proposal, design and
tasks. Add only the keywords this change builds to the JSON Schemas. tasks.md follows that pattern: waves, shared rules, and per group
the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, the frontend gate where the renderer is touched, and disjoint
files per group; split any group too large for one Sonnet session (150 turns). Do not implement anything. When done, run
openspec validate add-connector-ports and list open questions.
```

```bash
git add openspec && git commit -m "openspec: propose add-connector-ports" && git push -u origin feat/add-connector-ports
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-connector-ports
```

**C. Verify**

```bash
export PATH=$HOME/.dotnet:$PATH
export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-connector-ports && dotnet test Karu.slnx
dotnet run --project src/Karu.Cli -- validate samples/backoffice
```

```text
/review the add-connector-ports branch against its proposal and specs. Focus: secrets leaking into logs, exceptions, metadata, karu ui or
the audit trail; adapter exceptions leaking to clients; slow or hanging adapters holding the SQLite write lock; retries of calls that are
not idempotent; type mismatches between port and adapter found only at runtime; handlers reaching adapter classes directly; and the
application model naming anything from the infrastructure model.
```

**D. Archive**

```text
/openspec-archive-change add-connector-ports
```

```bash
git add -A && git commit -m "openspec: archive add-connector-ports" && git push
```

Then open the pull request into `main` on GitHub and merge it.

---

## Stage 4.2 — `add-jobs-and-escalation`

**Status:** done and archived 2026-11-14; jobs and escalation built with Quartz's in-memory store; persistent store and clustering stay open.

**Scope.** Quartz.NET hosted in the runtime. `infra/jobs.yaml` declares `jobs:` (`schedule: { cron }` in Quartz's format with a leading
seconds field, `contract`) and `contracts:` of kind `job`, each listing the queries and commands it may run. A job runs as `System`, never
overlaps itself, and leaves a row in a new platform table `karu_job_run` (both dialects). Development hot reload reschedules jobs.
`escalate` on approval steps, snapshotted at activation like the rest of the step, carried out by a built-in platform job; the `escalated`
notification trigger that today fails with KARU818 now works. Tests use `TimeProvider` with a hand-written test clock.
**Relies on:** ADR-0010, ADR-0013, ADR-0025, ADR-0027; pilot Q19. **Models touched:** infrastructure, application (`escalate`), platform
tables. **Packages:** `Quartz` and `Quartz.Extensions.Hosting` (Apache 2.0), this stage only.
**Gate:** the sample job runs on its schedule and records a run; a failing job records `Failed` and the next run still happens; an overdue
`ProductApproval` step gets Admin assignments, an Admin decision completes it, and Admins get an in-app notification; a step decided
before its deadline never escalates.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-jobs-and-escalation
hermes
```

```text
/openspec-propose add-jobs-and-escalation: scheduled jobs on Quartz.NET (ADR-0013) and approval escalation (pilot-model question 19).
infra/jobs.yaml declares jobs: (schedule: { cron } in Quartz's format with a leading seconds field, contract) and contracts: of kind job,
each listing the application queries and commands it may run; the validator checks those names at load. A job is a C# class in an
extension project; the SDK gives it a context that runs only the listed queries and commands, through the normal engines, as System (each
command it runs must grant System; permissions, rules, audit, events and notifications all apply; each command is its own transaction).
Jobs never overlap themselves, run in UTC, and record each run in a new platform table karu_job_run (job, started, finished, status, error
summary, model_commit) on SQLite and PostgreSQL. Development hot reload (ADR-0010) reschedules jobs. Settled: Quartz's in-memory store;
due work lives in Karu's tables, so a restart loses nothing; a run missed while the host was down is not caught up (state the limit).
Escalation: escalate: { after: <ISO 8601 duration>, to: { role } } on an approval step, snapshotted at activation; a built-in platform job
finds overdue active steps, adds the role's users as extra approvers (original approvers keep theirs), fires the approval event escalated
once, and writes the approval audit entry, all in one transaction (ADR-0025); an escalation approver's decision decides the step alone.
Lift the schema refusal of escalate and the KARU818 refusal of the escalated notification trigger. Use TimeProvider; tests use a
hand-written test clock. Sample: the smallest job that fits samples/backoffice (it reads one named query and runs one System command), and
escalate on ProductApproval with a notification rule on escalated. Packages allowed for this change only: Quartz and
Quartz.Extensions.Hosting (Apache 2.0); no others. Relies on ADR-0010, 0013, 0025, 0027. Touches the infrastructure model, the
application model (escalate) and platform tables. Plan groups: schema and metamodel, Quartz host and job context, run table and migrations,
escalation engine, notifications and audit, sample and docs.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-phase-4-plan.md (this stage), the
pilot-model README and the ADRs named above, and the newest folder in openspec/changes/archive/ as the pattern for proposal, design and
tasks. Add only the keywords this change builds to the JSON Schemas. tasks.md follows that pattern: waves, shared rules, and per group
the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, the frontend gate where the renderer is touched, and disjoint
files per group; split any group too large for one Sonnet session (150 turns). Do not implement anything. When done, run
openspec validate add-jobs-and-escalation and list open questions.
```

```bash
git add openspec && git commit -m "openspec: propose add-jobs-and-escalation" && git push -u origin feat/add-jobs-and-escalation
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-jobs-and-escalation
```

**C. Verify**

```bash
export PATH=$HOME/.dotnet:$PATH
export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-jobs-and-escalation && dotnet test Karu.slnx
dotnet run --project src/Karu.Cli -- validate samples/backoffice
(cd web && npm ci && npm run build && npx playwright test)
```

```text
/review the add-jobs-and-escalation branch against its proposal and specs. Focus: jobs running twice or overlapping after hot reload; a
job running a command or query its contract does not list; row filters and permissions when the actor is System; cron seconds and time
zone mistakes; escalating twice, or after the step was decided (a race with a decision); an escalation role with no users; the any, all
and atLeast rules once escalation approvers are added; and escalation, audit and notification rows outside one transaction on either
dialect.
```

**D. Archive**

```text
/openspec-archive-change add-jobs-and-escalation
```

```bash
git add -A && git commit -m "openspec: archive add-jobs-and-escalation" && git push```

Then open the pull request into `main` on GitHub and merge it.

---

## Stage 4.3 — `add-oidc-sign-in`

**Status:** done and archived 2026-11-15; OIDC sign-in and stored roles built; each app chooses its provider, with OpenIddict for development.

**Scope.** `provider` in `infra/identity.yaml` (`kind: oidc`, `authority`, `clientId`, `clientSecret`, `scopes`, `rolesClaim`,
`nameClaim`, optional `claimMapping` naming an `identityAdapter` contract), with settings and secrets from 4.1. Server-side sign-in with a
cookie session, as settled. `karu_user` is created or updated at sign-in, and a new platform table `karu_user_role` keeps each user's
roles. Approvals, escalation and notifications by role switch to it, for the dev identity too. The renderer signs in, shows the user and
signs out. `karu run --identity oidc` selects the provider in Development; outside Development only the provider runs. The development
provider is a new project `src/Karu.DevIdentityServer` built on OpenIddict. It lists the model's `devIdentity` users on a sign-in page
(no passwords), issues their roles in the `roles` claim, and refuses to start outside Development. The runtime never references it, and
production apps point `authority` at their own provider instead.
**Relies on:** ADR-0012, ADR-0018, ADR-0025, ADR-0027. **Models touched:** infrastructure, platform tables, renderer.
**Packages:** `Microsoft.AspNetCore.Authentication.OpenIdConnect` (MIT) for the runtime and `OpenIddict.AspNetCore` (Apache 2.0) for the
development server, this stage only.
**Gate:** one Playwright test signs in as the manager through the development server, sees the Manager navigation and signs out. By hand:
approve a product after an OIDC sign-in; an undeclared role in the claim is dropped; the dev identity is refused outside Development; an
API call without a session answers 401.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-oidc-sign-in
hermes
```

```text
/openspec-propose add-oidc-sign-in: real sign-in through an OpenID Connect provider per ADR-0012. infra/identity.yaml gets provider: (kind
oidc, authority, clientId, clientSecret, scopes, rolesClaim defaulting to roles, nameClaim, and optional claimMapping naming an
identityAdapter contract written in C#), using the { setting } and { secret } syntax from add-connector-ports. Settled: server-side
authorization code flow with PKCE and a cookie session; tokens never reach the browser; antiforgery on unsafe API calls through Angular's
built-in XSRF support; API calls without a session answer 401 and the renderer then signs in again; the return URL after sign-in must be
local. Roles: taken from rolesClaim and kept only when declared in app.yaml, or produced by the identityAdapter. karu_user is created or
updated at sign-in with a stable subject from issuer and sub; a new platform table karu_user_role (both dialects) stores each user's roles
at every sign-in, for both the provider and the dev identity, and approval assignment, escalation and notifications by role resolve users
from it instead of from the dev identity configuration. A user who never signed in gets no assignment (state the limit). karu run
--identity oidc selects the provider in Development; outside Development only the provider runs and startup fails without one; the dev
identity stays refused outside Development. Renderer: sign-in redirect, user name and sign-out in the shell, the dev user picker only with
the dev identity. Settled: Karu works with any standard OIDC provider in production (each app picks its own; nothing provider-specific in
the runtime). Development provider: a new project src/Karu.DevIdentityServer built on OpenIddict, added to Karu.slnx and never referenced by
the runtime; it reads the devIdentity users of a model folder, shows them on a sign-in page without passwords, issues their roles in the
roles claim, supports authorization code with PKCE, and refuses to start outside Development; document how to run it in
src/Karu.Runtime/README.md; no real secret committed. Prefer OpenIddict's degraded mode or in-memory configuration so no Entity Framework
package is needed; if a store package is unavoidable, list it as an open question instead of adding it. Backend tests use a test
authentication scheme; one Playwright test signs in through the development server. Packages allowed for this change only:
Microsoft.AspNetCore.Authentication.OpenIdConnect (MIT) for the runtime and OpenIddict.AspNetCore (Apache 2.0) for the development server;
no others, and no npm package. Relies on ADR-0012, 0018, 0025, 0027; amend ADR-0012's More Information to say the provider is the app's
choice and OpenIddict is the development provider. Touches the infrastructure model, platform tables and the renderer. Plan groups: schema
and metamodel, authentication and session, users and roles table, role resolution for approvals and notifications, renderer, development
server and docs.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-phase-4-plan.md (this stage), the
pilot-model README and the ADRs named above, and the newest folder in openspec/changes/archive/ as the pattern for proposal, design and
tasks. Add only the keywords this change builds to the JSON Schemas. tasks.md follows that pattern: waves, shared rules, and per group
the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, the frontend gate where the renderer is touched, and disjoint
files per group; split any group too large for one Sonnet session (150 turns). Do not implement anything. When done, run
openspec validate add-oidc-sign-in and list open questions.
```

```bash
git add openspec && git commit -m "openspec: propose add-oidc-sign-in" && git push -u origin feat/add-oidc-sign-in
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-oidc-sign-in
```

**C. Verify** (then run the gate by hand against the development server, using the commands the change adds to `src/Karu.Runtime/README.md`)

```bash
export PATH=$HOME/.dotnet:$PATH
export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-oidc-sign-in && dotnet test Karu.slnx
dotnet run --project src/Karu.Cli -- validate samples/backoffice
(cd web && npm ci && npm run build && npx playwright test)
```

```text
/review the add-oidc-sign-in branch against its proposal and specs. Focus: any path that reaches the dev identity outside Development;
CSRF on cookie-authenticated POST, PUT and DELETE; open redirects after sign-in; tokens or secrets reaching the browser or the logs;
undeclared or unvalidated roles from claims; sign-out that leaves the session usable; duplicate karu_user rows for one person; approval,
escalation or notification role lookups that still read the dev identity configuration; the development server starting outside
Development or being referenced by the runtime; and anything specific to one provider leaking into the runtime.
```

**D. Archive**

```text
/openspec-archive-change add-oidc-sign-in
```

```bash
git add -A && git commit -m "openspec: archive add-oidc-sign-in" && git push```

Then open the pull request into `main` on GitHub and merge it.

---

## Stage 4.4 — `add-sql-queries`

**Status:** done and archived 2026-11-16; query parameters and per-dialect SQL reports built.

**Scope.** `params` on queries (typed or `ref`, `required`), used in `where` as `{ param: name }` and passed through `/api/list`; a list
page shows a small parameter form above the grid. `sql: <Query>` queries with files `<Query>.<dialect>.sql` next to the feature file
(ADR-0021), named parameters bound by Dapper, declared `columns` converted by type, and the Q7 rules as settled. A list page can show a
`sql:` query as a read-only grid, and `karu ui` prints it. Sample: one YAML query with a parameter and one `.sql` report with a parameter,
with SQLite and PostgreSQL files.
**Relies on:** ADR-0002, ADR-0003, ADR-0018, ADR-0021, ADR-0022; pilot Q7. **Models touched:** application, UI.
**Gate:** the report runs with its parameter on SQLite and PostgreSQL from the browser for a Manager and is refused for Sales; a column
renamed in the `.sql` file stops startup; a write statement in a `.sql` file fails.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-sql-queries
hermes
```

```text
/openspec-propose add-sql-queries: query parameters and developer-written SQL. (1) params: on queries (name to { type | ref, required }),
used in where as { param: name }, bound as SQL parameters, passed through /api/list, carried in the metadata, and shown as a small
parameter form above the grid on list pages; a missing required parameter answers 422. (2) sql: <Query> queries per ADR-0021: one file per
dialect named <Query>.<dialect>.sql next to the feature file, named parameters bound by Dapper (ADR-0003), declared columns converted by
their types. Settle pilot-model question 7: a sql query runs in a read-only database session on both dialects, declares reads: [Entity...],
needs an explicit permission entry (deny by default), and must say unfiltered: true when it reads an entity with a rowFilter; developers add
the soft-delete condition themselves (ADR-0022, document it). A sql query has no paging, sorting or user filters (order in the SQL) and its
results are capped by a maxRows default. At startup, check that the active dialect's file exists and that its result columns match
columns; a mismatch fails with file and line. A list page may show a sql query as a read-only grid without record links or actions, and
karu ui prints it. Sample: one YAML query with a parameter and one sql report with a parameter in samples/backoffice, with SQLite and
PostgreSQL files and a Manager-only permission. Relies on ADR-0002, 0003, 0018, 0021, 0022. Touches the application and UI models. No new
package. Plan groups: schema and metamodel, parameters in the query engine and API, sql query loading and checks, execution and read-only
session per dialect, renderer parameter form and report grid, sample and docs.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-phase-4-plan.md (this stage), the
pilot-model README and the ADRs named above, and the newest folder in openspec/changes/archive/ as the pattern for proposal, design and
tasks. Add only the keywords this change builds to the JSON Schemas. tasks.md follows that pattern: waves, shared rules, and per group
the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, the frontend gate where the renderer is touched, and disjoint
files per group; split any group too large for one Sonnet session (150 turns). Do not implement anything. When done, run
openspec validate add-sql-queries and list open questions.
```

```bash
git add openspec && git commit -m "openspec: propose add-sql-queries" && git push -u origin feat/add-sql-queries
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-sql-queries
```

**C. Verify**

```bash
export PATH=$HOME/.dotnet:$PATH
export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-sql-queries && dotnet test Karu.slnx
dotnet run --project src/Karu.Cli -- validate samples/backoffice
(cd web && npm ci && npm run build && npx playwright test)
```

```text
/review the add-sql-queries branch against its proposal and specs. Focus: any parameter value reaching SQL text instead of a bound
parameter; writes or multiple statements getting through the read-only session on either dialect; a sql query that skips the row filter
without unfiltered: true; sql queries readable without an explicit permission; date and decimal parameter conversion on both dialects;
the row cap; and the parameter form accepting what the server refuses.
```

**D. Archive**

```text
/openspec-archive-change add-sql-queries
```

```bash
git add -A && git commit -m "openspec: archive add-sql-queries" && git push
```

Then open the pull request into `main` on GitHub and merge it.

---

## Stage 4.5 — Phase 4 gate and documents

**Status:** docs closed 2026-11-16 against code and all four archives; the gate checklist below is not rerun or ticked by this docs-only closeout.

No OpenSpec change; a direct Hermes task.

**Gate checklist** (tick each by running it, on SQLite and PostgreSQL):

- [ ] With no change under `src/`, the sample has a port with a fake and an HTTP adapter, a job, an escalating approval and a `.sql` report, and `dotnet run --project src/Karu.Cli -- validate samples/backoffice` is clean.
- [ ] A command handler calls its port; a missing secret stops startup without showing its value.
- [ ] The sample job records its runs; an overdue approval escalates to Admin and notifies in-app.
- [ ] Sign-in through the OpenIddict development server gives the claim's declared roles; sign-out ends the session; the dev identity is refused outside Development.
- [ ] The `.sql` report runs with its parameter for a Manager and is refused for Sales.
- [ ] `dotnet test Karu.slnx` (with `KARU_TEST_POSTGRES`) and `(cd web && npm ci && npm run build && npx playwright test)` are green.

```bash
git switch main && git pull && git switch -c docs/phase-4-close
hermes
```

```text
Close Phase 4 in the docs only; do not edit src/, tests/, web/ or openspec/. (1) In docs/design/karu-design-plan.md add one build-status
row per Phase 4 change from docs/design/karu-phase-4-plan.md with its real archive date from openspec/changes/archive/, and a one-line
roadmap follow-up saying Phase 4 is done and data providers moved to when a feature needs one. (2) In docs/design/pilot-model/README.md
update "Suggested build order" (step 8 done except external channels) and the "What is new" table with the built keywords (ports, uses,
connector bindings, settings and secrets, jobs, escalate, the escalated trigger, the identity provider, params, sql, unfiltered). Resolve
questions 7, 11 and 19 with the decision made; note 1 and 23 (data providers) as still open. (3) In docs/design/platform-tables.md add
karu_job_run and karu_user_role as built. (4) In docs/adr/README.md set the status of ADRs 0012, 0013 and 0026 to match reality, noting what
stays open (the persistent Quartz store, data providers; ADR-0012's provider is the app's choice, with OpenIddict for development). (5) In docs/design/karu-phase-4-plan.md
add a one-line status to each stage. Keep each edit minimal and check every claim against the code and the archive. Commit as
"docs: close phase 4".
```

```bash
git push -u origin docs/phase-4-close
```

Then run the gate checklist, open the pull request into `main` on GitHub and merge it. Next is Phase 5 (MVP hardening): themes and templates, CLI, schemas, scenario tests, CI and
traceability rules.

---

## Risks

| Risk | Why it matters | Mitigation |
| --- | --- | --- |
| Outside calls inside the transaction | A slow service holds the SQLite write lock; a rollback cannot undo a call that already succeeded | Adapter timeouts, request id as idempotency key, the limit stated in design.md; the outbox is the exit |
| Secrets leak | Settings and secrets now flow through the runtime | Values never in logs, errors, metadata or `karu ui`; a focus item in the 4.1 and 4.3 reviews |
| Users who never signed in | Role lookups come from stored sign-ins, so a new Manager gets no approvals until their first sign-in | Stated limit in design.md; revisit with a directory sync after the pilot |
| Missed job runs | The in-memory Quartz store does not catch up after downtime | Escalation reads deadlines from the platform tables, so it catches up on the next run; nightly jobs must be safe to run late |
| Developer SQL bypasses rules | `.sql` skips soft delete and row filters | Read-only session, explicit permission, `unfiltered: true`, documented soft-delete condition |
| Large stages | A Sonnet child stops at 150 turns | Each propose prompt names small groups; split a failing group instead of raising the limit |
| Shared Pro limits | Hermes and Claude Code draw on one allowance | One agent at a time; check Settings → Usage between stages |
