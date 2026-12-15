# Karu SQL Server — Hermes prompts

Dec 13, 2026 · @Karthick · design in [design/karu-sqlserver-plan.md](design/karu-sqlserver-plan.md)

Copy-and-paste prompts that add SQL Server as Karu's third database, one OpenSpec change at a time. The decisions are fixed in the
design plan (Q1–Q9). Every prompt below repeats the ones it needs, so Opus confirms them and does not reopen them. To change a
decision, edit the design plan first, then the prompt.

## Status

Tick each line when its change is archived and merged (S0: when its findings are merged).

- [ ] S0 Spike — SQL Server's behaviour confirmed on a real server; findings in the design plan, code not merged
- [ ] S1 `share-provider-tests` — provider tests exist once, in `tests/shared/`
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
| S2 | 15 | 55–150M | 55–115M | |
| S3 | 8 | 55–75M | 15–60M | |
| S4 | 9 | 55–75M | 15–70M | |
| S5 | 5 | 45–65M | 5–25M | |
| **Total** | **45** | **280–465M** | **105–330M** | |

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

---

## S2 — `add-sqlserver-provider`

**Why.** The smallest step that is useful: a new application creates its tables and runs on SQL Server.

**Scope.** `src/Karu.Data.SqlServer` with the driver; `dialect: sqlserver` for a data source; creating tables, reading, writing, commands,
approvals, audit, notifications, jobs and idempotent commands. Changed models, `.sql` queries and mapped entities are refused with a
clear message until S3 and S4. **Relies on:** ADR-0003, 0006, 0021, 0029, 0032, 0043, 0045, 0046. **New ADR:** 0047. **Models touched:**
infrastructure (`infra/datasources.yaml`).

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-sqlserver-provider
hermes
```

```text
/openspec-propose add-sqlserver-provider: run a new Karu application on SQL Server, per docs/design/karu-sqlserver-plan.md (decisions Q1,
Q2, Q3, Q5, Q6, Q7, Q8; Design section 2; Spike findings; change S2). Where the findings and the design differ, the findings win. Settled,
do not reopen:
(1) New project src/Karu.Data.SqlServer mirroring src/Karu.Data.PostgreSql file by file; dialect name sqlserver; scripts in
migrations/sqlserver/. Minimum SQL Server 2019, checked when a connection is first opened. Reuse SqlKataQueryCompiler with
KataDialect.SqlServer, StorageValues, KeyValues and SqlIdentifiers.
(2) Licences. The task allows the NuGet package Microsoft.Data.SqlClient and the packages it depends on. Each package that is not under a
licence on the plain list gets its own exception line in tools/licences.allow.txt with the licence exactly as the checker reports it and a
reason; no blanket rule for Microsoft. AGENTS.md, CONTRIBUTING.md and tools/README.md gain one sentence saying that Microsoft's SQL Server
driver and its dependencies are the named exception to the open-source rule. README.md's "uses only open-source dependencies" is corrected
to name that exception. If finding F1 says the native library's terms need a notice in the release archives, .github/workflows/release.yml
adds it.
(3) Types for created tables: bigint IDENTITY(1,1) for the default id; uniqueidentifier with DEFAULT NEWID() when generated; a string id is
nvarchar(max length) with the binary collation, at most 450 characters; string and enum nvarchar(n), or nvarchar(max) without max, COLLATE
Latin1_General_100_BIN2; int, decimal(p,s), bit, date, datetimeoffset(3). A unique string needs max of 850 or less, and the same for a
string id above 450: a validation error naming entity, field and file:line when a sqlserver data source is declared, through
src/Karu.Model/DialectLimits.cs like decimal precision. Every constraint and index is named (pk_, fk_, ck_, df_ and today's index names), so
the next change can drop them.
(4) Writes: OUTPUT INSERTED.<key> INTO a table variable, then SELECT it, because plain OUTPUT fails on tables with triggers. Trailing-space
equality ('A' = 'A ') is accepted: add one test and one line of documentation.
(5) Compiler: contains and startsWith fold A to Z with TRANSLATE on the column as on PostgreSQL, and [ is escaped as a LIKE wildcard for this
dialect only. DialectLimits.MaxParameters is declared but read nowhere: a list of ids that would pass 2,100 parameters is split where the
caller can merge results, and refused with a clear message elsewhere, before the database sees it; name each place in design.md.
(6) Transactions: BeginWriteTransaction takes sp_getapplock with owner Transaction and maps its timeout to ApprovalBusyException;
BeginReadTransaction uses SNAPSHOT isolation; startup and karu migrate check that the database allows it and print the ALTER DATABASE
statement when it does not. Karu never changes a database setting itself.
(7) Scripts: GO alone on a line separates batches, ignoring lines inside strings and comments. Splitting is a new member of
IMigrationSessionSql whose default is one batch, used by both MigrationRunner and PlatformMigrationRunner; all batches of a script run in
one transaction.
(8) Platform tables: one embedded script holding the current shape of all platform tables as version 7, so later platform scripts keep one
number on every database. There is no search_path: scripts name the schema with a placeholder the provider fills in, and the checksum covers
the text before filling. platformSchema works as on PostgreSQL; the guard against two platform histories compares with SCHEMA_NAME(). The
unique key of karu_command_request must fit in 1,700 bytes. Rewrite the PostgreSQL-only checks (the regular expression on rule; checks that
compare two conditions). UpsertUser is an update and then an insert when no row matched, safe against two first sign-ins at once; the shared
PlatformSqlBuilder must not write RETURNING or ON CONFLICT for this dialect.
(9) Refused until later changes, each with a clear message from karu validate or the command: a model with .sql queries on a sqlserver data
source; karu migrations add when the diff alters an existing table; mapped entities, karu db import and karu db verify.
(10) Adding a sqlserver data source to an application that already has migrations keeps today's rule: ScriptWriter.PlanAll refuses folders
that do not hold the same scripts. Do not change that here.
(11) Tests: new project tests/Karu.Data.SqlServer.Tests linking tests/shared/ with its own TestDb, DbFact (skipped without
KARU_TEST_SQLSERVER) and Dialect, isolated the way finding F10 recommends. AGENTS.md documents KARU_TEST_SQLSERVER, and
src/Karu.Runtime/README.md the development container, next to the PostgreSQL ones. README.md and docs/guide/ keep saying SQL Server is being
considered. SQLite and PostgreSQL output, goldens, sample scripts and stored values stay byte-identical.
Write ADR-0047 "SQL Server provider: Microsoft.Data.SqlClient as a named licence exception, binary collation, application lock" as Proposed,
and amend the More Information of ADR-0021. Relies on ADR-0003, 0006, 0021, 0029, 0032, 0043, 0045, 0046. Touches the infrastructure model
only.
Plan groups: G1 project, package, licence lines and wording, ProjectBoundaryTests, release notice; G2 schemas/datasources.schema.json,
DatasourceRules, src/Karu.Model/DialectLimits.cs and the refusals of (9) that karu validate reports; G3 type mapper and CREATE TABLE; G4 value
converter and type handlers; G5 write builder and error mapper; G6 query compiler and parameter limit; G7 connection factory, version and
snapshot checks, transactions; G8 journals and batch splitting in both runners; G9 platform script and guard; G10 platform SQL and user
upsert; G11 DataSources, CLI and runtime, so the first application runs end to end; G12 shared read tests; G13 shared record and command
tests; G14 shared approval, audit, notification and job tests; G15 API tests in tests/Karu.Runtime.Tests. G1 is alone in the first wave.
G12 to G15 fix what they find inside src/Karu.Data.SqlServer; a needed change to shared code goes back to the planner.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-sqlserver-plan.md,
docs/design/platform-tables.md, the ADRs named above, openspec/specs/{postgresql-dialect,platform-schema,schema-migrations,licence-check}/spec.md,
src/Karu.Data/Dialect/{Contracts,DialectLimits}.cs, src/Karu.Data.PostgreSql/*,
src/Karu.Data.SqlKata/{SqlKataQueryCompiler,PlatformQueryCompiler}.cs, src/Karu.Data/Platform/{PlatformContracts,PlatformNames}.cs,
src/Karu.Data/Migrations/{MigrationRunner,ScriptWriter}.cs, src/Karu.Data/Query/QueryResolver.cs, src/Karu.Data.Providers/DataSources.cs,
src/Karu.Model/Rules/DatasourceRules.cs, src/Karu.Model/DialectLimits.cs, tests/Karu.Data.Sqlite.Tests/ProjectBoundaryTests.cs,
tests/Karu.Data.Tests/PlatformNameSourceTests.cs, tools/README.md, and the newest folder in openspec/changes/archive/ as the pattern.
tasks.md follows that pattern: waves, shared rules, and per group the files, an exact test command, the backend gate with
KARU_TEST_POSTGRES and KARU_TEST_SQLSERVER, and disjoint files per group; split any group too large for one Sonnet session (150 turns). Do
not implement anything. When done, run openspec validate add-sqlserver-provider and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-sqlserver-provider" && git push -u origin feat/add-sqlserver-provider
```

**B. Apply** — after you accept ADR-0047.

```bash
podman start karu-postgres karu-sqlserver
hermes
```

```text
/karu-apply-delegated add-sqlserver-provider
```

**C. Verify** — run the gate, then by hand: copy `tests/Karu.Runtime.Tests/fixtures/catalogue-views` to a temporary folder, delete its
`migrations/`, make its only data source `sqlserver`, then run `karu migrations add`, `karu migrate` and the runtime on an empty database.
Create, edit, filter and delete a product in the browser. Read the licence lines and the README sentence yourself.

```text
/review the add-sqlserver-provider branch against its proposal and specs. Focus: SQLite or PostgreSQL output, goldens or stored values
changed; OUTPUT without INTO; string literals or names built from unescaped input; [ % _ or \ not escaped in LIKE; an id list that can still
pass 2,100 parameters; a GO inside a string or comment splitting a script, or batches of one script committed separately; the application
lock surviving a rollback or held by the session; a missing SNAPSHOT setting reported as an unclear error; two first sign-ins creating two
users or failing; a platform name without its schema; a unique index wider than 1,700 bytes; a refused feature that fails later instead of
in karu validate; licence exceptions wider than one package, or wording that still says only open-source dependencies; public docs claiming
SQL Server support.
```

**D. Archive**

```text
/openspec-archive-change add-sqlserver-provider
```

```bash
git add -A && git commit -m "openspec: archive add-sqlserver-provider" && git push
```

Then open the pull request into `main`, merge it, and tick S2.

---

## S3 — `add-sqlserver-migrations`

**Why.** After S2 an application can start on SQL Server but not change. This change adds altered tables and developer-written SQL.

**Scope.** `ALTER TABLE` scripts for every model change the other databases support; `readOnlyConnectionEnv` and `<Query>.sqlserver.sql`.
**Relies on:** ADR-0006, 0021, 0047. **New ADR:** none; amends 0021 and 0047. **Models touched:** infrastructure (`infra/datasources.yaml`).

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-sqlserver-migrations
hermes
```

```text
/openspec-propose add-sqlserver-migrations: change models and run developer SQL on SQL Server, per docs/design/karu-sqlserver-plan.md
(decisions Q4, Q7, Q8, Q9; Design section 3; change S3). Settled, do not reopen:
(1) karu migrations add writes sqlserver scripts for every operation in src/Karu.Data/Schema/SchemaOperation.cs that PostgreSQL supports: add,
drop, rename and change columns, required and unique flags, references, enum values, renamed and dropped tables. Indexes and constraints that
use a column are dropped and recreated around its change, by the names add-sqlserver-provider gave them. Renames use sp_rename. GO is
written between a statement that adds a column and one that uses it. (2) Type conversions store the same text as
src/Karu.Data.PostgreSql/PostgreSqlConversions.cs and the SQLite rebuild; karu_review placeholders work as today. (3) migrations add, check
and migrate work with two or three declared dialects, same number and name in each folder. Adding a dialect to an application that already
has migrations keeps today's rule (regenerate the migrations folder), so it is for applications without a live database; do not add a
backfill command, but make the refusal text and the docs say this plainly. (4) SQL Server has no read-only transaction. A sqlserver data
source names readOnlyConnectionEnv, an environment variable whose connection string uses a login that can only read. It is required when the
model has .sql queries and refused on other dialects. OpenReadOnlySession uses it, and still rolls back. Startup checks that the login cannot
insert, update, delete, execute or alter in the database, and refuses to start naming the variable, never its value. (5)
<Query>.sqlserver.sql is checked like the other dialects: src/Karu.Model/Sql/SqlText.cs reads [name] with ]] as the escape for this dialect
only, SqlFileRules accepts the file, SqlColumnCheck compares result columns with the declared types. GO is refused in a query file. (6) The
refusals of .sql queries and altered tables from add-sqlserver-provider are removed. SQLite and PostgreSQL scripts, goldens and samples stay
byte-identical. README.md and docs/guide/ keep saying SQL Server is being considered; write the new documentation in
src/Karu.Runtime/README.md.
Amend the More Information of ADR-0021 and ADR-0047 (read-only login instead of a read-only transaction). No new ADR and no new package.
Touches the infrastructure model only.
Plan groups: G1 add and drop columns; G2 type changes and conversions; G3 renames, indexes, named constraints, references; G4 round-trip
tests (create, change, compare values and schema) reusing the shared cases; G5 migrations add, check and migrate with three dialects; G6
readOnlyConnectionEnv, OpenReadOnlySession and the startup check; G7 SqlText, SqlFileRules and SqlColumnCheck; G8 docs. G1 to G3 share
the DDL generator: either split it into one file per operation kind in G1, or run them one after another.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-sqlserver-plan.md, the ADRs named above,
openspec/specs/{schema-migrations,sql-queries,postgresql-dialect}/spec.md and the SQL Server spec from add-sqlserver-provider,
src/Karu.Data.SqlServer/*, src/Karu.Data.PostgreSql/{PostgreSqlDdlGenerator,PostgreSqlConversions}.cs,
src/Karu.Data/Schema/{SchemaOperation,Conversions}.cs, src/Karu.Data/Migrations/{ScriptWriter,MigrationCheck,AlterDiff}.cs,
src/Karu.Model/Sql/SqlText.cs, src/Karu.Model/Rules/{SqlFileRules,DatasourceRules}.cs, src/Karu.Data/Query/SqlQueries/SqlColumnCheck.cs,
the AlterDdl, AlterExecution, AlterRoundTrip and ReadOnlySession tests of the PostgreSQL project, and the newest folder in
openspec/changes/archive/ as the pattern. tasks.md follows that pattern: waves, shared rules, and per group the files, an exact test command,
the backend gate with KARU_TEST_POSTGRES and KARU_TEST_SQLSERVER, and disjoint files per group; split any group too large for one Sonnet
session (150 turns). Do not implement anything. When done, run openspec validate add-sqlserver-migrations and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-sqlserver-migrations" && git push -u origin feat/add-sqlserver-migrations
```

**B. Apply**

```bash
podman start karu-postgres karu-sqlserver
hermes
```

```text
/karu-apply-delegated add-sqlserver-migrations
```

**C. Verify** — run the gate, then by hand: take the temporary application from S2 with a few rows in it, rename one field, make another
required and change a type, then `karu migrations add`, read the script, migrate and check the rows. Start an application with a `.sql` query
using the `sa` connection as `readOnlyConnectionEnv`: it must refuse.

```text
/review the add-sqlserver-migrations branch against its proposal and specs. Focus: data lost or changed by a type change or a rename; an
index or constraint dropped and not recreated, or recreated differently; a script that fails because a batch uses a column it adds; a partly
applied script after a failure; converted text that differs from SQLite or PostgreSQL; a login that can write accepted as read-only (through
a role, a schema grant or ownership); a connection string in a log or error; [name] handling that changes how SQLite or PostgreSQL files are
scanned; a .sql query that can run more than one statement; SQLite or PostgreSQL scripts changed.
```

**D. Archive**

```text
/openspec-archive-change add-sqlserver-migrations
```

```bash
git add -A && git commit -m "openspec: archive add-sqlserver-migrations" && git push
```

Then open the pull request into `main`, merge it, and tick S3.

---

## S4 — `add-sqlserver-existing-databases`

**Why.** Many of the databases Karu should sit beside run on SQL Server. This brings the brownfield features to parity.

**Scope.** The schema reader, `karu db verify`, `karu db import`, mapped entities and the `legacy-orders` fixture on SQL Server.
**Relies on:** ADR-0042, 0043, 0044, 0045, 0046, 0047. **New ADR:** 0048. **Models touched:** infrastructure (`infra/storage/`).

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-sqlserver-existing-databases
hermes
```

```text
/openspec-propose add-sqlserver-existing-databases: map, check and import existing SQL Server databases, per
docs/design/karu-sqlserver-plan.md (decisions Q3, Q5, Q6, Q8; Design section 4; Spike findings F3, F6 and F11; change S4). Settled, do not
reopen:
(1) dialect: sqlserver in infra/storage/<feature>.yaml, with the same keys and rules as PostgreSQL, schema included. Messages that say
something needs PostgreSQL name both databases. Two-way branches (PostgreSQL or else SQLite) in ImportTypes, ModelImporter, MappedSchemaCheck,
StorageRules and ModelEdits become a lookup per dialect. (2) The schema reader uses fixed provider SQL over the sys.* views and returns the
records of src/Karu.Data/Schema/DatabaseSchema.cs, including collation, filtered indexes and triggers. Computed and rowversion columns are
generated: import ignores them and the check refuses a writable field on one. (3) Physical types: tinyint, smallint, int, bigint, decimal,
numeric, money, smallmoney, bit, date, char, varchar, nchar, nvarchar, uniqueidentifier, datetimeoffset. datetime, datetime2 and
smalldatetime have no time zone, so the mapping must declare the physical type, as for PostgreSQL's timestamp; they are read and written as
UTC, and a value is rounded to the column's precision before it is compared or audited. float and real are ignored with a warning. Char
padding is trimmed on read. Integer narrowing is range-checked, tinyint as 0 to 255. (4) Mapped tables keep the database's own text
comparison: no COLLATE is added to a mapped column, so its indexes stay usable. Karu's in-memory conditions stay exact. Document where the
two can differ: filters, uniqueness checks, string keys and state guards. A string key that the database matches with different case is
reported in the stored spelling everywhere, audit and approvals included. (5) Triggers can change affected-row counts, and Karu reads 0 rows
as not found: mapped updates and deletes return the statement's own count in the form F3 found, and inserts return the key with OUTPUT INTO.
Sequences and database defaults work as key sources. (6) karu db verify, the startup check and karu db import cover SQL Server; karu test
keeps running on SQLite only. (7) samples/legacy-orders/fixtures/sqlserver.sql holds the same logical schema as the other two fixtures, plus
a trigger, a rowversion column, a money column and a case-insensitive collation where tests need them; keep the extras in a test-only fixture
if the sample's model would change. (8) SQLite and PostgreSQL import goldens, diagnostics and mapped SQL stay byte-identical unless a message
now names both databases. README.md and docs/guide/ keep saying SQL Server is being considered; write the new documentation in
src/Karu.Runtime/README.md and list the guide pages S5 must change.
Write ADR-0048 "Existing SQL Server databases: the database's own text comparison, UTC for types without a time zone" as Proposed, and amend
the More Information of ADR-0042 and ADR-0044. No new package. Touches the infrastructure model only.
Plan groups: G1 the sqlserver legacy-orders fixture and its test loader; G2 StorageRules, schemas/storage.schema.json and messages; G3 the
schema reader; G4 MappedSchemaCheck and karu db verify; G5 mapped writes, key sources and triggers; G6 mapped reads, value conversion and
collations; G7 ImportTypes; G8 ModelImporter, DbImportCommand and import goldens; G9 docs.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-sqlserver-plan.md, docs/design/karu-brownfield-plan.md, the ADRs named above,
openspec/specs/{storage-mapping,schema-introspection,mapped-schema-check,model-import,record-keys,composite-keys}/spec.md,
src/Karu.Data.SqlServer/*, src/Karu.Data.PostgreSql/{PostgreSqlSchemaIntrospector,PostgreSqlValueConverter,PostgreSqlWriteBuilder}.cs,
src/Karu.Data/Schema/*, src/Karu.Data/Import/*, src/Karu.Data/Migrations/{MappedSchemaCheck,MappedFixture,MigrationStatus}.cs,
src/Karu.Data/Records/{SavePipeline,AggregateWriter}.cs, src/Karu.Model/Rules/StorageRules.cs, src/Karu.Model/Format/ModelEdits.cs,
src/Karu.Cli/DbImportCommand.cs, samples/legacy-orders/, and the newest folder in openspec/changes/archive/ as the pattern. tasks.md follows
that pattern: waves, shared rules, and per group the files, an exact test command, the backend gate with KARU_TEST_POSTGRES and
KARU_TEST_SQLSERVER, and disjoint files per group; split any group too large for one Sonnet session (150 turns). Do not implement anything.
When done, run openspec validate add-sqlserver-existing-databases and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-sqlserver-existing-databases" && git push -u origin feat/add-sqlserver-existing-databases
```

**B. Apply** — after you accept ADR-0048.

```bash
podman start karu-postgres karu-sqlserver
hermes
```

```text
/karu-apply-delegated add-sqlserver-existing-databases
```

**C. Verify** — run the gate, then by hand: load the SQL Server fixture into an empty database, run `karu db import` into a temporary folder
and `karu db verify` on the result, start the runtime on it, then edit an order on a table that has a trigger. If you have a copy of a real
SQL Server database, import that too.

```text
/review the add-sqlserver-existing-databases branch against its proposal and specs. Focus: an update on a table with a trigger reported as
not found, or a missing record reported as saved; a key or audit entry stored in a different case than the row; a datetime shifted by a time
zone or failing to match because of rounding; money or decimal values losing digits; a computed, rowversion or identity column written;
COLLATE added to a mapped column; catalog SQL built from unescaped input; a remaining branch that treats SQL Server as SQLite; schema and
table quoted as one name; the mapped schema check passing something a write would fail on; import goldens of the other databases changed.
```

**D. Archive**

```text
/openspec-archive-change add-sqlserver-existing-databases
```

```bash
git add -A && git commit -m "openspec: archive add-sqlserver-existing-databases" && git push
```

Then open the pull request into `main`, merge it, and tick S4.

---

## S5 — `add-sqlserver-sample-and-ci`

**Why.** Until CI runs SQL Server and the guide describes it, it is not supported. This change makes it official.

**Scope.** Both samples on SQL Server, the CI service, the guide, and one comparison of all three databases. **Relies on:** ADR-0021, 0047,
0048. **New ADR:** none. **Models touched:** infrastructure (the samples' data sources).

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-sqlserver-sample-and-ci
hermes
```

```text
/openspec-propose add-sqlserver-sample-and-ci: make SQL Server a supported database in the samples, CI and the guide, per
docs/design/karu-sqlserver-plan.md (decisions Q2, Q3, Q4, Q5, Q6, Q9; section Verification; change S5). Settled, do not reopen:
(1) samples/backoffice gains a sqlserver data source with connectionEnv and readOnlyConnectionEnv, migrations/sqlserver/ with the same
numbers and names as the other two folders, and BrandSummary.sqlserver.sql. migrations add cannot add a dialect to an application that
already has scripts, so produce each script by rendering the model change it belongs to with the SQL Server generator, and prove with a test
that the five scripts give the same schema as one script created from the final model. The snapshot and the SQLite and PostgreSQL scripts
stay byte-identical; SQLite stays the default data source. (2) samples/legacy-orders gains a sqlserver data source if its storage file can
serve it; a storage file names one dialect for its physical types, so explain in the sample's README how to run it when it cannot. (3) CI:
the backend job in .github/workflows/ci.yml gains a SQL Server 2019 service and KARU_TEST_SQLSERVER, with a health check and a step that
creates the database; the password is a test value in the workflow, not a secret. The image is used for tests only and is never shipped.
Update WorkflowTests. Report the added CI time. CI fails when SQL Server tests are skipped. (4) One end-to-end test runs the same API
requests on samples/backoffice on SQLite, PostgreSQL and SQL Server and compares status codes and bodies, approvals included; list every
accepted difference in the guide. (5) Guide: databases.md (data source, version 2019, SNAPSHOT isolation, read-only login, platformSchema,
permissions Karu needs), configuration.md, troubleshooting.md, upgrading.md, install.md, migrations.md, queries-and-reports.md,
existing-databases.md (text comparison, dates without a time zone, triggers), cli.md and model-files.md. Say plainly that text in tables Karu
creates compares exactly, that trailing spaces are ignored in comparisons, and that existing tables keep their own rules. Every "being
considered" sentence about SQL Server changes to supported; the ones about MySQL stay. README.md lists SQL Server, and keeps the licence
sentence from add-sqlserver-provider. docs/design/karu-brownfield-plan.md's out-of-scope row gets a pointer to the new plan. No ADR and no
new package.
Plan groups: G1 backoffice data source, scripts, query and the schema-equality test; G2 legacy-orders; G3 CI service, skipped-test check and
WorkflowTests; G4 guide and README (split by page if large); G5 the three-database comparison.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-sqlserver-plan.md, the ADRs named above,
openspec/specs/{continuous-integration,schema-migrations,sql-queries}/spec.md and the SQL Server specs, samples/backoffice/,
samples/legacy-orders/, .github/workflows/ci.yml, tests/Karu.Tools.Tests/WorkflowTests.cs, src/Karu.Runtime/README.md, docs/guide/, and the
newest folder in openspec/changes/archive/ as the pattern. tasks.md follows that pattern: waves, shared rules, and per group the files, an
exact test command, the backend gate with KARU_TEST_POSTGRES and KARU_TEST_SQLSERVER, and disjoint files per group; split any group too large
for one Sonnet session (150 turns). Do not implement anything. When done, run openspec validate add-sqlserver-sample-and-ci and list open
questions.
```

```bash
git add openspec && git commit -m "openspec: propose add-sqlserver-sample-and-ci" && git push -u origin feat/add-sqlserver-sample-and-ci
```

**B. Apply**

```bash
podman start karu-postgres karu-sqlserver
hermes
```

```text
/karu-apply-delegated add-sqlserver-sample-and-ci
```

**C. Verify** — run the gate, then by hand: follow the guide's SQL Server pages from an empty database without using anything you remember
from the work, and run the backoffice sample with an approval from start to finish. Check the CI run on the pull request.

```text
/review the add-sqlserver-sample-and-ci branch against its proposal and specs. Focus: a guide step that does not work as written; a difference
between databases that the comparison test hides or the guide does not mention; CI passing with SQL Server tests skipped; SQLite or
PostgreSQL sample scripts or the snapshot changed; a sample connection string with a real credential; a permission Karu needs that the guide
leaves out; wording that still says SQL Server is only being considered, or that promises MySQL.
```

**D. Archive**

```text
/openspec-archive-change add-sqlserver-sample-and-ci
```

```bash
git add -A && git commit -m "openspec: archive add-sqlserver-sample-and-ci" && git push
```

Then open the pull request into `main`, merge it, and tick S5. SQL Server support is done: update the design plan with what was built
differently, and the "Databases" lines of the README if they still name two.
