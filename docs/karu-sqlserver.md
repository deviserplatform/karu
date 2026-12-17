# Karu SQL Server — Hermes prompts

Dec 13, 2026 · @Karthick · design in [design/karu-sqlserver-plan.md](design/karu-sqlserver-plan.md)

Copy-and-paste prompts that add SQL Server as Karu's third database, one OpenSpec change at a time. The design plan is the spec: its
decisions (Q1–Q9), design sections and spike findings are fixed. The S2–S5 prompts point to the plan and add only what it leaves open. To
change a decision, edit the design plan.

## Status

Tick each line when its change is archived and merged (S0: when its findings are merged).

- [x] S0 Spike — SQL Server's behaviour confirmed on a real server; findings in the design plan, code not merged
- [x] S1 `share-provider-tests` — provider tests exist once, in `tests/shared/`
- [ ] S2 `add-sqlserver-provider` — a new application runs on SQL Server
- [ ] S3 `add-sqlserver-migrations` — changed models, developer-written `.sql` queries
- [ ] S4 `add-sqlserver-existing-databases` — `karu db verify`, `karu db import`, mapped tables
- [ ] S5 `add-sqlserver-sample-and-ci` — samples, CI, guide

```text
S0 ── S1 ── S2 ── S3 ── S4 ── S5
```

Each step needs the one before it. If S4 is postponed, run S5 without its `legacy-orders` group.

### Token budget

| Step | Groups | Opus 5.5 | Sonnet 5.5 | Actual |
| --- | --- | --- | --- | --- |
| S0 | – | 15–25M | – | |
| S1 | 8 | 55–75M | 15–60M | |
| S2 | 8 | 55–150M | 55–115M | |
| S3 | 5 | 55–75M | 15–60M | |
| S4 | 5 | 55–75M | 15–70M | |
| S5 | 3 | 45–65M | 5–25M | |
| **Total** | **29** | **280–465M** | **105–330M** | |

The estimate is about 570M tokens in all (range 400–800M), or 315–650M without S4. It comes from Hermes's usage records for
`add-storage-mapping`, `add-platform-schema`, `add-db-import` and `add-record-keys`: 46 groups, 292M tokens on Opus and 207M on Sonnet.
About 92% of those were cache reads. The S0 and `/review` shares are judgement, not measurement. Fill in "Actual" after each step, and
correct the remaining rows after S1.

To keep it down:

- Start a new Hermes session for propose, for apply and for review. Long planner sessions use most of the Opus tokens.
- Split large groups before dispatch. `add-record-keys` needed 25 Sonnet sessions for 17 groups and cost the most by far.

## Before you start

- Hermes is set up as in [handoff/agent-dev-setup.md](handoff/agent-dev-setup.md). Check that `model.default` in `~/.hermes/config.yaml` is
  `claude-opus-5-5`: on 13 December 2026 it was `claude-sonnet-5`, which would make Sonnet the planner and reviewer. The children already use
  `claude-sonnet-5-5`.
- No other change is open under `openspec/changes/` (archive `add-dispatch-release` and `add-nuget-distribution` first), and ADR
  numbers 0047 and 0048 are free. If another ADR lands first, shift the numbers in the prompts.
- `docs/design/karu-sqlserver-plan.md` is on `main`. Opus reads it in every propose prompt.
- The PostgreSQL container exists ([src/Karu.Runtime/README.md](../src/Karu.Runtime/README.md)): `podman start karu-postgres`.
- The SQL Server container exists. `ACCEPT_EULA=Y` accepts Microsoft's licence for the image, so read it first. The image is for x64 and needs
  at least 2 GB of memory. The password is for development only.

```bash
podman run -d --name karu-sqlserver -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e 'MSSQL_SA_PASSWORD=Karu-dev-2019' \
  -p 1433:1433 -v karu-mssqldata:/var/opt/mssql mcr.microsoft.com/mssql/server:2019-latest
podman logs -f karu-sqlserver   # wait for "SQL Server is now ready for client connections", then Ctrl+C
podman exec karu-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P 'Karu-dev-2019' -Q "CREATE DATABASE karu"
podman start karu-sqlserver     # later runs
```

If `sqlcmd` is not at that path, look in `/opt/mssql-tools/bin/` (older images, without `-C`).

## How to run one change

The same loop as [karu-brownfield.md](karu-brownfield.md), for S1 to S5. **Terminal** blocks (`bash`) go into a shell at the repository
root; **Hermes** blocks (`text`) go into a `hermes` session started there. Every Hermes prompt is complete: paste it as it is.

| Block | Where | What happens | Your gate |
| --- | --- | --- | --- |
| A Propose | Terminal, Hermes, Terminal | Branch; Opus writes proposal, delta specs, design, tasks and any ADR as Proposed; you commit | Read the proposal and the ADR. Fix with `/openspec-update-change` before committing. Accept the ADR (set `status: accepted`) in the proposal PR |
| B Apply | Terminal, Hermes | Sonnet workers build the task groups in worktrees, one at a time; Opus merges and tests | Watch with Ctrl+T; `/stop` if it loops |
| C Verify | Terminal, Hermes | The gate, then an independent `/review` in a new session | Read the review; send fixes back with the fix prompt |
| D Archive | Hermes, Terminal | Delta specs fold into `openspec/specs/`; commit, push, PR | Merge the PR; tick the status line above |

**Gate** (block C of every change):

```bash
export PATH=$HOME/.dotnet:$PATH
export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
export KARU_TEST_SQLSERVER="Server=localhost,1433;User Id=sa;Password=Karu-dev-2019;Database=karu;TrustServerCertificate=true"   # used from S2 on
openspec validate <change> && dotnet build Karu.slnx && dotnet test Karu.slnx
dotnet run --project src/Karu.Cli -- validate samples/backoffice
dotnet run --project src/Karu.Cli -- validate samples/legacy-orders
(cd web && npm ci && npm run build && npx playwright test)
dotnet run tools/licence-check.cs   # needs the npm ci above
```

With both containers running, no PostgreSQL or SQL Server test may be reported as skipped.

**Fix prompt** (block C, when the review finds problems; replace the numbers and the change name):

```text
Fix review findings 1, 2 and 4 for <change> as one small wave of task groups, then rerun the backend gate with KARU_TEST_POSTGRES and
KARU_TEST_SQLSERVER and, if the renderer changed, the frontend gate. Report what you fixed and what you left, with reasons.
```

**Rescue prompt** (block B, when a task group fails twice):

```text
Task group <n> of <change> failed twice. Read both reports and the failing test output. Either split the group into smaller groups with
disjoint files and update tasks.md (an OpenSpec task, so you may edit openspec/), or do it yourself in the main session. Do not raise
max_iterations. Then continue /karu-apply-delegated <change> from that group.
```

Rules for every change:

- **One agent per branch.** Hermes and Claude Code share the plan's limits; do not run both on the same branch at once.
- **Names.** Branches are `feat/<change>`; worker commits are `<change>: group <n>`; only the planner edits `openspec/`.
- **Slow host.** The repository is on `/mnt/d`; give `dotnet test`, `npm ci` and git merges 600 s timeouts.
- **Packages.** S2 adds `Microsoft.Data.SqlClient` and what it depends on. No other new NuGet or npm package in any of these changes.
- **SQLite and PostgreSQL unchanged.** Goldens, sample scripts, snapshots and stored values stay byte-identical.
- **Public docs.** `README.md` and `docs/guide/` keep saying SQL Server is "being considered" until S5. Give no date.

---

## S0 — Spike

**Why first.** The design rests on how SQL Server is documented to behave; nothing has run against a server. Wrong assumptions are cheap
to correct here and expensive in S2.

**Scope.** A scratch console project outside the repository, and the "Spike findings" table in the design plan. No OpenSpec change, no
workers, no product code.

```bash
git switch main && git pull && git switch -c docs/sqlserver-findings
podman start karu-sqlserver
export KARU_TEST_SQLSERVER="Server=localhost,1433;User Id=sa;Password=Karu-dev-2019;Database=karu;TrustServerCertificate=true"
hermes
```

```text
Run the SQL Server spike of docs/design/karu-sqlserver-plan.md (section "Spike findings", F1 to F11) yourself, in this session, without
delegating. Read AGENTS.md and the whole design plan first. Create a console project in $HOME/karu-sqlserver-spike, outside this
repository, targeting net10.0 with Dapper and the latest stable Microsoft.Data.SqlClient; the user allows that package for this spike.
Connect with the KARU_TEST_SQLSERVER variable and work only in a database you create, karu_spike; drop it at the end.
For each question F1 to F11 write the smallest program that answers it, run it, and keep the SQL and the output.
F1: list every package the driver restores with its version and the licence its nuspec reports, in the form tools/licence-check.cs would
print it; say which are not on the plain list in tools/licences.allow.txt; read the licence file of Microsoft.Data.SqlClient.SNI.runtime
and quote what it asks of someone who redistributes the library inside an application archive for linux-x64, linux-arm64, win-x64,
win-arm64, osx-x64 and osx-arm64; publish the spike self-contained for linux-x64 and win-x64 and report which of these files end up in the
output. Report facts, not legal advice.
F2 and F3: use a table with an AFTER INSERT and AFTER UPDATE trigger that writes a different number of rows to a second table, with and
without SET NOCOUNT ON inside the trigger; report what ExecuteNonQuery returns in each case and which statement form returns the
statement's own count.
F5: insert strings with mixed case, accents and characters above U+FFFF, and compare ORDER BY under Latin1_General_100_BIN2 with
Microsoft.Data.Sqlite's BINARY order.
F7 and F8: use two connections. F9: include a script split on GO in one transaction that is rolled back.
F10: time 50 rounds each of (a) create user, schema and default schema, connect as that user, drop; (b) create and drop a database. Report
connection pool effects.
Then fill in the findings table in docs/design/karu-sqlserver-plan.md: one or two sentences per row, with the statement that works. Where a
finding contradicts the Design or Decisions sections, do not rewrite them: list the contradiction under the table with your recommendation,
and tell me. Do not edit any other file in the repository and do not commit.
```

Read the findings. Update the design plan, and the prompts below, for each contradiction you accept. Check F1 in particular: it decides
whether the driver can be inside the release archives as planned (Q1). Then:

```bash
git add docs/design/karu-sqlserver-plan.md docs/karu-sqlserver.md && git commit -m "docs: record SQL Server spike findings"
git push -u origin docs/sqlserver-findings
```

Open the pull request into `main`, merge it, and tick S0.

---

## S1 — `share-provider-tests`

**Why.** The SQLite and PostgreSQL test projects are about 23,000 lines each and mostly the same text. A third copy would cost more than
the provider itself.

**Scope.** Whole test classes move to `tests/shared/` and compile into each provider's project. Tests only; `src/` does not change.
**Relies on:** ADR-0021. **New ADR:** none. **Models touched:** none.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/share-provider-tests
hermes
```

```text
/openspec-propose share-provider-tests: keep one copy of the provider tests and compile it into each database's test project, per
docs/design/karu-sqlserver-plan.md (Design section 1, change S1). Settled, do not reopen: (1) Tests that say the same thing about every
database move as whole classes to tests/shared/ and are linked into tests/Karu.Data.Sqlite.Tests and tests/Karu.Data.PostgreSql.Tests with
one wildcard, Compile Include="..\shared\**\*.cs", so later groups do not edit the project files; the files already in tests/shared/ keep
working. (2) Each project supplies three things under the same names: TestDb (a fresh empty database or schema with Provider and Open(),
disposed after the test; it wraps today's TempDb and PgSchema), [DbFact] and [DbTheory] as global using aliases ([Fact] and [Theory] on
SQLite, [PostgresFact] and its theory form on PostgreSQL, so skipping without KARU_TEST_POSTGRES works as today), and Dialect, the few
literals that differ. No #if in shared files. (3) Tests about one database stay in its project: DDL text, value conversion, error
mapping, schema reader, migration session, PRAGMA and catalog checks. When only some tests of a class differ, the shared ones move and
the rest stay in a class of the same name with the suffix Specific. (4) Golden files stay where they are and are found through Dialect.
(5) tests/Karu.Runtime.Tests follows AggregateApiCases.cs: the cases once, one small class per database. (6) No production code changes and
no assertion is weakened: before the first group, record the list of test names per project with dotnet test --list-tests in the change
folder; after the last group every recorded test has a counterpart in both projects, and the number of passed tests per project is not
lower. A test that exists for only one database today gets a counterpart when it passes there unchanged; when it does not, list it as a
finding and do not fix product code. (7) Shared code never names SQLite or PostgreSQL types, so a third provider can link it later.
No ADR and no new package. Delta spec: keep it small, one requirement on continuous-integration or the dialect specs saying the shared
provider tests run on every supported database.
Plan groups: G1 TestDb, DbFact, DbTheory, Dialect, the wildcard link and one moved class as the pattern (alone in the first wave); G2 query,
view, filter and row-filter tests; G3 Records/ tests; G4 Commands/, Events/, handlers and ports; G5 approval tests (split, they are the
largest set); G6 audit, notification and job tests; G7 mapped-entity, record-key, user-store and platform-table tests; G8 the
Postgres*ApiTests of tests/Karu.Runtime.Tests and their SQLite counterparts. Measure the files first and split any group that moves more
than about 2,500 lines. Use git mv so history follows the file.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-sqlserver-plan.md, docs/adr/0021-database-dialect-provider.md,
tests/shared/RecordKeyWriteScenarios.cs, tests/Karu.Data.Sqlite.Tests/TestSupport.cs,
tests/Karu.Data.PostgreSql.Tests/{TestSupport,PgSchema,PostgresFactAttribute}.cs, both .csproj files,
tests/Karu.Runtime.Tests/AggregateApiCases.cs, and the newest folder in openspec/changes/archive/ as the pattern. tasks.md follows that
pattern: waves, shared rules, and per group the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, and disjoint
files per group; split any group too large for one Sonnet session (150 turns). Do not implement anything. When done, run openspec validate
share-provider-tests and list open questions.
```

```bash
git add openspec && git commit -m "openspec: propose share-provider-tests" && git push -u origin feat/share-provider-tests
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated share-provider-tests
```

**C. Verify** — run the gate, then by hand: `git diff --stat main -- src` must be empty, and compare the test counts per project with the
recorded lists.

```text
/review the share-provider-tests branch against its proposal and specs. Focus: a test lost, renamed away or no longer discovered in either
project; an assertion weakened, deleted or made conditional to make both databases pass; a PostgreSQL test that now runs on SQLite or is
silently skipped; a shared file naming a SQLite or PostgreSQL type; any change under src/; two tests sharing one database.
```

**D. Archive**

```text
/openspec-archive-change share-provider-tests
```

```bash
git add -A && git commit -m "openspec: archive share-provider-tests" && git push
```

Then open the pull request into `main`, merge it, and tick S1. Fill in "Actual" for S0 and S1 in the token budget and correct the rest.


## S2 to S5: what every prompt assumes

The design plan is the spec. Each prompt below names the plan's section for that change and adds only what the plan leaves open. The
planner reads the plan, mirrors what PostgreSQL already does, and adds nothing the plan does not ask for.

These four rules hold in every change, and each prompt says "the usual rules" for them:

1. Mirror `src/Karu.Data.PostgreSql` and its test project file by file. Copy the shape and do not redesign shared code.
2. SQLite and PostgreSQL output stays byte-identical: goldens, sample scripts, snapshots and stored values (Q8).
3. No new package except in S2. The planner alone edits `openspec/`. `tasks.md` follows the newest folder in
   `openspec/changes/archive/`: waves, disjoint files per group, an exact test command per group, and the gate with both
   `KARU_TEST_*` variables.
4. `README.md` and `docs/guide/` keep saying SQL Server is "being considered" until S5. New notes go in `src/Karu.Runtime/README.md`.

---

## S2: `add-sqlserver-provider`

**Result.** A new application creates its tables and runs on SQL Server. **Plan:** Design 2, Spike findings, Q1–Q3, Q5–Q7.
**New ADR:** 0047.

```bash
git switch main && git pull && git switch -c feat/add-sqlserver-provider
hermes
```

```text
/openspec-propose add-sqlserver-provider: run a new Karu application on SQL Server, as docs/design/karu-sqlserver-plan.md "Design 2"
describes. Read AGENTS.md, the whole plan (Spike findings included) and src/Karu.Data.PostgreSql/. Follow the usual rules in
docs/karu-sqlserver.md. Where the plan leaves something open:
- Packages: Microsoft.Data.SqlClient, plus a direct Microsoft.Bcl.Cryptography 10.0.16 reference (F1). One exception line in
  tools/licences.allow.txt for Microsoft.Data.SqlClient.SNI.runtime only. AGENTS.md and README.md name this exception in one sentence.
  release.yml copies the SNI LICENSE.txt into the Windows archives.
- Follow the recommendations under "Contradictions" in Spike findings, items 2 to 6.
- A list of ids that would need more than 2,100 parameters is refused with a clear message. It is not split.
- .sql queries, model changes that alter a table, and mapped entities are refused by karu validate or the command, with a message saying
  they come later.
- Tests: tests/Karu.Data.SqlServer.Tests links tests/shared/ and adds its own SharedSupport/ (TestDb, DbFact, Dialect), as the PostgreSQL
  project does. Tests are skipped without KARU_TEST_SQLSERVER, and each test runs as its own login, user and schema (F10).
- Write ADR-0047 (driver licence exception, binary collation, application lock) as Proposed.
Aim for about 8 task groups, with the project, package and licence group alone in the first wave. Do not implement. Run openspec
validate and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-sqlserver-provider" && git push -u origin feat/add-sqlserver-provider
```

**Apply** (after you accept ADR-0047): `podman start karu-postgres karu-sqlserver`, then `hermes` and `/karu-apply-delegated add-sqlserver-provider`.

**Verify.** Run the gate. Then copy `tests/Karu.Runtime.Tests/fixtures/catalogue-views` to a temporary folder, delete its `migrations/`
and make `sqlserver` its only data source. Run `karu migrations add` and `karu migrate`, start the runtime, and create, edit, filter and
delete a product.

```text
/review the add-sqlserver-provider branch against its proposal and specs. Focus: SQLite or PostgreSQL output changed; values or names
built from unescaped input; a GO inside a string splitting a script, or a script half applied; the application lock or SNAPSHOT setting
left on a pooled connection; two first sign-ins creating two users; a refused feature failing later instead of in karu validate; licence
exceptions wider than the SNI package.
```

**Archive.** `/openspec-archive-change add-sqlserver-provider`. Then run `git add -A && git commit -m "openspec: archive add-sqlserver-provider" && git push`, merge the PR and tick S2.

---

## S3: `add-sqlserver-migrations`

**Result.** Models can change after an application starts on SQL Server, and developer-written `.sql` queries run. **Plan:** Design 3,
Q4, Q9. **New ADR:** none. Amend ADR-0047 with the read-only login.

```bash
git switch main && git pull && git switch -c feat/add-sqlserver-migrations
hermes
```

```text
/openspec-propose add-sqlserver-migrations: altered tables and developer SQL on SQL Server, as docs/design/karu-sqlserver-plan.md
"Design 3" describes. Read AGENTS.md, the plan, src/Karu.Data.SqlServer/ and src/Karu.Data.PostgreSql/{PostgreSqlDdlGenerator,
PostgreSqlConversions}.cs. Follow the usual rules in docs/karu-sqlserver.md. Where the plan leaves something open:
- Support every SchemaOperation that PostgreSQL supports, with the same converted text. Do not add operations.
- Keep the rule that refuses a new dialect in an application that already has migrations (Q9). Only make its message say what to do.
- readOnlyConnectionEnv is required on a sqlserver data source when the model has .sql queries, and refused on other dialects. Its
  value never appears in a log or an error.
- In .sqlserver.sql files, GO is refused and [name] is read with ]] as the escape. Other dialects scan as before.
- Remove the S2 refusals for .sql queries and altered tables.
Aim for about 5 task groups. Do not implement. Run openspec validate and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-sqlserver-migrations" && git push -u origin feat/add-sqlserver-migrations
```

**Apply:** `podman start karu-postgres karu-sqlserver`, then `hermes` and `/karu-apply-delegated add-sqlserver-migrations`.

**Verify.** Run the gate. Then add a few rows to the S2 application, rename a field, make another field required and change a type. Run
`karu migrations add`, read the script and migrate: the rows must still be there. An application with a `.sql` query must refuse to start
when `readOnlyConnectionEnv` points at the `sa` connection.

```text
/review the add-sqlserver-migrations branch against its proposal and specs. Focus: data lost by a type change or a rename; an index or
constraint not recreated; a batch using a column it adds; a login that can write accepted as read-only; a connection string in a log;
SQLite or PostgreSQL scripts or SQL file scanning changed.
```

**Archive.** `/openspec-archive-change add-sqlserver-migrations`. Then commit, push, merge the PR and tick S3.

---

## S4: `add-sqlserver-existing-databases`

**Result.** `karu db import`, `karu db verify` and mapped tables work on SQL Server. **Plan:** Design 4, Q5, F3, F6, F11. **New ADR:** 0048.
You can postpone this change.

```bash
git switch main && git pull && git switch -c feat/add-sqlserver-existing-databases
hermes
```

```text
/openspec-propose add-sqlserver-existing-databases: map, check and import existing SQL Server databases, as
docs/design/karu-sqlserver-plan.md "Design 4" describes. Read AGENTS.md, the plan, src/Karu.Data.SqlServer/,
src/Karu.Data.PostgreSql/PostgreSqlSchemaIntrospector.cs and samples/legacy-orders/. Follow the usual rules in docs/karu-sqlserver.md.
Where the plan leaves something open:
- dialect: sqlserver in infra/storage/ takes the same keys and rules as PostgreSQL.
- Mapped writes read the statement's own row count through a new dialect member (F3, Contradictions item 5). SQLite and PostgreSQL keep
  their SQL.
- No COLLATE on mapped columns (Q5). Document where database and in-memory text comparison can differ.
- samples/legacy-orders/fixtures/sqlserver.sql holds the same schema as the other two fixtures. Tests that need a trigger or a rowversion
  column use a separate test fixture, so the sample's model does not change.
- karu test stays on SQLite.
- Remove the S2 refusal for mapped entities.
- Write ADR-0048 (the database's own text comparison, UTC for types without a time zone) as Proposed.
Aim for about 5 task groups. Do not implement. Run openspec validate and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-sqlserver-existing-databases" && git push -u origin feat/add-sqlserver-existing-databases
```

**Apply** (after you accept ADR-0048): `podman start karu-postgres karu-sqlserver`, then `hermes` and `/karu-apply-delegated add-sqlserver-existing-databases`.

**Verify.** Run the gate. Then load the SQL Server fixture into an empty database, run `karu db import` into a temporary folder and
`karu db verify` on the result, start the runtime, and edit an order on a table that has a trigger.

```text
/review the add-sqlserver-existing-databases branch against its proposal and specs. Focus: an update on a table with a trigger
reported as not found, or a missing row reported as saved; a datetime shifted by a time zone; money or decimal losing digits; a
computed, rowversion or identity column written; COLLATE on a mapped column; a remaining branch that treats SQL Server as SQLite;
import goldens of the other databases changed.
```

**Archive.** `/openspec-archive-change add-sqlserver-existing-databases`. Then commit, push, merge the PR and tick S4.

---

## S5: `add-sqlserver-sample-and-ci`

**Result.** SQL Server is supported: the sample runs on it, CI tests it and the guide documents it. **Plan:** Verification, Q2, Q9.
**New ADR:** none.

```bash
git switch main && git pull && git switch -c feat/add-sqlserver-sample-and-ci
hermes
```

```text
/openspec-propose add-sqlserver-sample-and-ci: make SQL Server a supported database, per docs/design/karu-sqlserver-plan.md
"Verification". Read AGENTS.md, the plan, samples/backoffice/, .github/workflows/ci.yml and docs/guide/. Follow the usual rules in
docs/karu-sqlserver.md (rule 4 ends here). Scope, nothing more:
- samples/backoffice gains a sqlserver data source (connectionEnv, readOnlyConnectionEnv), migrations/sqlserver/ with the same numbers
  and names as the other folders, and BrandSummary.sqlserver.sql. One test migrates an empty database with those scripts and checks the
  schema against the model. SQLite stays the default.
- samples/legacy-orders: its README says how to run it on SQL Server. Skip this if S4 was postponed.
- CI: the backend job gains a SQL Server 2019 service, a step that creates the database, and KARU_TEST_SQLSERVER. The password is a test
  value in the workflow. Update WorkflowTests. CI fails when SQL Server tests are skipped.
- Docs: docs/guide/databases.md gets a SQL Server section covering setup, SNAPSHOT, the read-only login, the permissions Karu needs and
  the differences listed in the plan. Every "being considered" sentence about SQL Server becomes "supported". MySQL wording stays.
  README.md lists SQL Server.
Aim for 3 task groups: sample, CI, docs. Do not implement. Run openspec validate and list open questions.
```

```bash
git add openspec && git commit -m "openspec: propose add-sqlserver-sample-and-ci" && git push -u origin feat/add-sqlserver-sample-and-ci
```

**Apply:** `podman start karu-postgres karu-sqlserver`, then `hermes` and `/karu-apply-delegated add-sqlserver-sample-and-ci`.

**Verify.** Run the gate. Follow the guide's SQL Server section from an empty database, then run the backoffice sample with one approval
from start to finish. Check the CI run on the pull request.

```text
/review the add-sqlserver-sample-and-ci branch against its proposal and specs. Focus: a guide step that does not work as written; CI
passing with SQL Server tests skipped; SQLite or PostgreSQL sample scripts or the snapshot changed; a real credential in a sample; wording
that still says SQL Server is being considered, or that promises MySQL.
```

**Archive.** `/openspec-archive-change add-sqlserver-sample-and-ci`. Then commit, push, merge the PR and tick S5. Record in the design
plan anything that was built differently from it.
