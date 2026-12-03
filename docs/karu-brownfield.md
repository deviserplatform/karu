# Karu brownfield — Hermes prompts

Dec 3, 2026 · @Karthick · design in [design/karu-brownfield-plan.md](design/karu-brownfield-plan.md)

Copy-and-paste prompts that take Karu from greenfield-only to existing databases, one OpenSpec change at a time. The decisions
are fixed in the design plan (B1–B10). Every prompt below repeats the ones it needs, so Opus confirms them and does not reopen them.
To change a decision, edit the design plan first, then the prompt.

## Status

Tick each line when its change is archived and merged.

- [ ] C1 `add-storage-mapping` — mapped entities, name overrides, schema reader, `karu db verify`
- [ ] C2 `add-platform-schema` — `karu_` tables in their own PostgreSQL schema
- [ ] C3 `add-db-import` — `karu db import`
- [ ] C4 `add-record-keys` — `RecordKey`, typed single ids, platform `record_key`
- [ ] C5 `add-composite-keys` — `key: [...]`, multi-column references
- [ ] C6 `add-legacy-values` — tolerate legacy enum, date and text values
- [ ] C7 `add-entity-adoption` — snapshot v3, baselines, `karu db adopt`

Run them in this order. C2 does not depend on C1 and may go first; C6 may move anywhere after C1. Hermes runs one child at a time
on the Pro plan, so nothing runs in parallel.

```text
C1 ──┬── C3 (also after C2)
     ├── C4 ── C5 ── C7
     └── C6
C2 ──┘
```

## Before you start

- Hermes is set up as in [handoff/agent-dev-setup.md](handoff/agent-dev-setup.md): Opus 5.5 main session, Sonnet 5.5 children,
  `.hermes/skills/` trusted.
- No other change is open under `openspec/changes/` (archive `add-dispatch-release` and `add-nuget-distribution` first), and ADR
  numbers 0042 onwards are free. If another ADR lands first, shift the numbers in the prompts.
- The PostgreSQL container exists ([src/Karu.Runtime/README.md](../src/Karu.Runtime/README.md)): `podman start karu-postgres`.
- `docs/design/karu-brownfield-plan.md` is on `main`. Opus reads it in every propose prompt.

## How to run one change

The same loop as Phase 5. **Terminal** blocks go into a shell at the repository root; **Hermes** blocks go into a `hermes` session
started there. Every Hermes prompt is complete: paste it as it is.

| Block | Where | What happens | Your gate |
| --- | --- | --- | --- |
| A Propose | Terminal, Hermes, Terminal | Branch; Opus writes proposal, delta specs, design, tasks and the ADR as Proposed; you commit | Read the proposal and the ADR. Fix with `/openspec-update-change` before committing. Accept the ADR (set `status: accepted`) in the proposal PR |
| B Apply | Terminal, Hermes | Sonnet workers build the task groups in waves in worktrees; Opus merges and tests | Watch with Ctrl+T; `/stop` if it loops |
| C Verify | Terminal, Hermes | Both gates, then an independent `/review` | Read the review; send fixes back with the fix prompt |
| D Archive | Hermes, Terminal | Delta specs fold into `openspec/specs/`; commit, push, PR | Merge the PR; tick the status line above |

**Gate** (block C of every change; the `legacy-orders` line from C1 on):

```bash
export PATH=$HOME/.dotnet:$PATH
export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate <change> && dotnet build Karu.slnx && dotnet test Karu.slnx
dotnet run --project src/Karu.Cli -- validate samples/backoffice
dotnet run --project src/Karu.Cli -- validate samples/legacy-orders
(cd web && npm ci && npm run build && npx playwright test)
```

**Fix prompt** (block C, when the review finds problems; replace the numbers and the change name):

```text
Fix review findings 1, 2 and 4 for <change> as one small wave of task groups, then rerun the backend gate with KARU_TEST_POSTGRES and,
if the renderer changed, the frontend gate. Report what you fixed and what you left, with reasons.
```

**Rescue prompt** (block B, when a task group fails twice):

```text
Task group <n> of <change> failed twice. Read both reports and the failing test output. Either split the group into smaller groups with
disjoint files and update tasks.md (an OpenSpec task, so you may edit openspec/), or do it yourself in the main session. Do not raise
max_iterations. Then continue /karu-apply-delegated <change> from that group.
```

Rules for every change:

- **One agent per branch.** Hermes and Claude Code share the Pro limits; do not run both on the same branch at once.
- **Names.** Branches are `feat/<change>`; worker commits are `<change>: group <n>`; only the planner edits `openspec/`.
- **Slow host.** The repository is on `/mnt/d`; give `dotnet test`, `npm ci` and git merges 600 s timeouts.
- **Packages.** No new NuGet or npm package in any of these changes. Npgsql and Microsoft.Data.Sqlite are already there.
- **Greenfield unchanged.** `samples/backoffice`, its committed snapshot and scripts, and every existing golden file stay
  byte-identical unless a prompt says otherwise.

**Shared context**, already inside each propose prompt: read AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md
(Data, queries and migrations; D28), docs/design/karu-brownfield-plan.md, the ADRs named, and the newest folder in
openspec/changes/archive/ as the pattern for proposal, design, tasks and delta specs. ADRs go in docs/adr/ in MADR format with
`status: proposed`, `date`, `decision-makers: Karthick`, plus a row in docs/adr/README.md.

---

## C1 — `add-storage-mapping`

**Why first.** It is the smallest step that serves an existing database: tables with integer keys, under their own names, with
Karu never touching their DDL.

**Scope.** `infra/storage/<feature>.yaml` with `mode`, `schema`, `table`, `id`, `columns`, `type`, `softDelete`, `delete`,
`readOnly`, `ignore`; mapped entities with a single integer key (any column name, `smallint`/`integer`/`bigint`); the schema
reader on both dialects; `MappedSchemaCheck` at startup and in `karu db verify`; mapped tables in scenario databases; the sample
`samples/legacy-orders`. **Relies on:** ADR-0001, 0003, 0006, 0021, 0022. **New ADR:** 0042. **Models touched:** infrastructure
(new file); application and UI unchanged.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-storage-mapping
hermes
```

```text
/openspec-propose add-storage-mapping: map existing database tables as Karu entities without Karu owning their DDL, per
docs/design/karu-brownfield-plan.md (decisions B1, B2, B3, B8, B9, B11; Design sections 1 and 4; change C1). Settled, do not reopen:
(1) Each entity is managed (default, today's behaviour, byte-identical) or mapped. The physical mapping lives in the infrastructure
model, one file per feature, infra/storage/<feature>.yaml, checked by a new schemas/storage.schema.json; MetamodelBuilder applies it to
the application model the way connector bindings are applied, and the application model never refers to it. The file has dialect
(the dialect its physical types describe, checked only on a data source of that dialect) and entities, keyed by the feature's
unqualified entity names. Keys per entity: mode, schema (PostgreSQL only, refused on SQLite), table, id { column, generate: identity |
sequence: <name> | default | none }, owner (a child entity's column holding its root's key), columns (field to column; value-object
parts as a map; a reference as a column name), optional physical type per column, softDelete (none default | { column, kind: timestamp }
| { column, kind: flag }), delete (disabled default | hard, only with softDelete none), readOnly, ignore. Binding follows Design section 1
"How the mapping binds to the application model": the file name must be a feature in app.yaml, each entity key an entity of that
feature, each columns key a field of that entity with a column (a computed field that is not stored must not be listed). A mapped entity
is complete (B11): table, its id (absent when the entity declares key:), every stored field including references, every value-object
part, stored computed and snapshot fields, and a child entity's owner are listed, nothing falls back to a derived name, and each
omission is a validation error naming the entity, field and file:line. The two files must agree as in the design's agreement table
(an assigned id needs generate: none; a generated id needs another generate; readOnly entities cannot be written by any command). A
column appears at most once across id, columns, owner, softDelete and ignore. Mapped names match ^[A-Za-z_][A-Za-z0-9_$]*$, at most 63
bytes, never starting with karu_ in any case; the schema is its own metamodel property, quoted separately in the write builders. Make
samples/legacy-orders follow the design's sales example for the parts this change supports (Product, and the integer-keyed entities). (2) Only single integer keys in this change (smallint, integer, bigint, SQLite INTEGER); the
converters widen and narrow with range checks; ids stay long in the engine. Overrides on managed entities are refused until a later
change. Turning an entity that is in migrations/model-snapshot.json into mapped is refused by migrations add and migrations check,
because the diff would drop its table. (3) The soft-delete strategy replaces the platform deletedAt for mapped entities in every
compiled query, uniqueness check and the pending-approval EXISTS in PlatformQueryCompiler; readOnly entities and views have no create,
update or delete (405 readOnlyEntity, no UI actions, a command that writes one is a validation error); delete disabled returns 405; hard
delete issues DELETE. Two writable fields on one column are refused. (4) ISchemaIntrospector on IDialectProvider returning neutral
records in src/Karu.Data/Schema/DatabaseSchema.cs (tables and views, columns with native type, family, length, precision, scale,
nullability, default, identity and collation, ordered primary key, foreign keys with ordered columns, indexes with predicates, checks,
has-triggers); PostgreSQL from pg_catalog, SQLite from sqlite_schema and pragma_table_xinfo, foreign_key_list, index_list and
index_info; fixed provider SQL, like the journal SQL. (5) MappedSchemaCheck in src/Karu.Data/Migrations/ with the error and warning
table of Design section 4; it runs in MigrationStatus at runtime startup (exit 3 on errors, warnings logged), in ScenarioContext, and in a
new CLI command karu db verify <folder> [--datasource <name>]. ModelSnapshot covers managed entities only. A managed table referencing a
mapped one uses the target's schema, table and key column in REFERENCES. Snapshot format stays 2. (6) Scenario and test databases get
mapped tables from a MappedFixture that renders CREATE TABLE from the mapping through IDdlGenerator before the app migrations. (7) New
sample samples/legacy-orders: fixtures/sqlite.sql and fixtures/postgresql.sql (plain SQL, the same logical schema, never built by Karu
migrations) with customers, employees, orders, products with an is_deleted flag, categories, a product_sales view, mixed-case names and
a timestamp column; a hand-written model (app.yaml, features/sales/sales.app.yaml, infra/storage/sales.yaml, infra/datasources.yaml)
and a few scenarios. Diagnostics: new KARU7xx codes from KARU714 in src/Karu.Model/Diagnostics/Codes.cs. Write ADR-0042 "Storage mapping
for existing databases: managed and mapped entities in infra/storage" as Proposed, and amend the More Information of ADR-0001
(infra/storage), ADR-0006 (mapped entities excluded from migrations), ADR-0021 (the schema reader now exists) and ADR-0022 (soft-delete
strategies for mapped entities). Relies on ADR-0001, 0003, 0006, 0021, 0022. Touches the infrastructure model only. No new package.
Plan groups as in the design plan, C1 suggested task groups: G0 fixtures and sample model; G1 loading, schema, StorageRules, formatter
kind for infra/storage/*.yaml; G2 metamodel (StorageDef, EntityDef, FieldDef, ReferenceTarget, MetamodelBuilder); G3a reads; G3b writes
and values; G4 API and UI; G5 both introspectors; G6 MappedSchemaCheck, snapshot filter, db verify; G7 MappedFixture in scenarios; G8 docs
(new docs/guide/build/existing-databases.md, docs/guide/host/databases.md, docs/guide/reference/cli.md). PostgreSQL tests use
[PostgresFact] and PgSchema, with the fixture loaded into t_<guid>, and skip without KARU_TEST_POSTGRES. Add a shared behaviour test that
runs list, sort, filter, get, create, update and delete on mapped entities on both dialects, and golden SQL for mapped queries per
dialect. samples/backoffice and every existing golden stay byte-identical.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-brownfield-plan.md, the ADRs named above,
openspec/specs/{metamodel,schema-migrations,soft-delete,postgresql-dialect,sqlite-dialect}/spec.md, src/Karu.Metamodel/{Naming,EntityDef,
FieldDef}.cs, src/Karu.Model/MetamodelBuilder.cs, src/Karu.Data/Dialect/Contracts.cs, src/Karu.Data/Query/QueryResolver.cs,
src/Karu.Data/Migrations/{ModelSnapshot,MigrationStatus}.cs, src/Karu.Data/Query/SqlQueries/SqlColumnCheck.cs, and the newest folder in
openspec/changes/archive/ as the pattern. tasks.md follows that pattern: waves, shared rules, and per group the files, an exact test
command, the backend gate with KARU_TEST_POSTGRES, and disjoint files per group; split any group too large for one Sonnet session (150
turns). Do not implement anything. When done, run openspec validate add-storage-mapping and list open questions.
```

```bash
git add openspec docs/adr && git commit -m "openspec: propose add-storage-mapping" && git push -u origin feat/add-storage-mapping
```

**B. Apply** — after you accept ADR-0042.

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-storage-mapping
```

**C. Verify** — run the gate, then by hand: build the SQLite fixture, run `karu db verify samples/legacy-orders`, start the runtime on
it and click through orders, a product and the read-only `product_sales` view.

```text
/review the add-storage-mapping branch against its proposal and specs. Focus: any greenfield output that changed (snapshot, scripts,
goldens, JSON); a place still assuming deleted_at or the column "id" for a mapped entity (resolver, write builders, uniqueness, platform
EXISTS, aggregates, child queries); schema and table quoted as one identifier; a mapped entity reaching ModelSnapshot or DDL; managed to
mapped not refused; MappedSchemaCheck missing a row of the design table or passing a writable entity on a view; integer narrowing
without a range check; catalog SQL built from unescaped input; YAML that branches; the application model referring to infra.
```

**D. Archive**

```text
/openspec-archive-change add-storage-mapping
```

```bash
git add -A && git commit -m "openspec: archive add-storage-mapping" && git push
```

Then open the pull request into `main`, merge it, and tick C1.

---

## C2 — `add-platform-schema`

**Why.** A legacy schema belongs to someone else; Karu's journals, audit, approvals and notifications should not appear in it.

**Scope.** `platformSchema` on a PostgreSQL data source; `PlatformNames` instead of every unqualified `karu_` literal; the
platform scripts run under `SET LOCAL search_path`; a startup guard against two platform histories. **Relies on:** ADR-0021,
ADR-0025, ADR-0032. **New ADR:** 0043. **Models touched:** infrastructure (`infra/datasources.yaml`).

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-platform-schema
hermes
```

```text
/openspec-propose add-platform-schema: keep Karu's platform tables and both migration journals in their own PostgreSQL schema, per
docs/design/karu-brownfield-plan.md (decision B7, Design section 5, change C2). Settled, do not reopen: (1) infra/datasources.yaml gets
platformSchema: <name> on a postgresql data source (schemas/datasources.schema.json, pattern ^[a-z_][a-z0-9_]*$; refused on sqlite with a
KARU7xx error; DataSourceDef.PlatformSchema). Absent means today's unqualified names, so existing installs never move tables. When a
data source serves mapped entities (from add-storage-mapping) and has no platformSchema, karu validate warns. (2) Queries use qualified
names through an injected PlatformNames(schema?) that replaces the static PlatformSchema.TableName and every raw karu_ literal in
PlatformContracts, PlatformQueries, PlatformQueryCompiler, AuditTrailWriter, NotificationStore, JobRunStore, JobRunner,
ApprovalRepository, CommandRequestStore, PlatformRegistrySynchronizer, PlatformUserDirectory, PostgreSqlPlatformSql and
PostgreSqlJournalSql; PostgreSqlProvider takes (connectionString, platformSchema) from src/Karu.Data.Providers/DataSources.cs. (3) When
platform tables are created, the provider runs CREATE SCHEMA IF NOT EXISTS and SET LOCAL search_path inside the initialization
transaction, so the embedded scripts 0001 to 0006 run unchanged and keep their checksums; karu_platform_migrations and karu_migrations
are qualified. No connection-level Search Path. (4) Startup and karu migrate refuse (exit 3 and 1) when karu_platform_migrations exists in
a different schema than the configured one, printing the ALTER TABLE ... SET SCHEMA steps. (5) A test fails the build if karu_ appears
in src/ outside an allow-list of files that build names through PlatformNames or hold embedded scripts. Write ADR-0043 "Platform tables
in a configurable PostgreSQL schema" as Proposed and amend docs/design/platform-tables.md. Relies on ADR-0021, 0025, 0032. Touches the
infrastructure model only. No new package. Plan groups: G1 setting, schema and rules; G2 PlatformNames through every store and journal
(split if too big; files disjoint); G3 startup guard and karu migrate; G4 docs (docs/guide/host/databases.md, upgrading.md,
troubleshooting.md, configuration.md). PostgreSQL tests use PgSchema with the platform schema <PgSchema.Name>_karu, include one run with
REVOKE CREATE ON SCHEMA public for the test role, and cover approvals, audit, notifications, jobs and idempotent commands end to end.
SQLite output, samples/backoffice and every golden stay byte-identical.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-brownfield-plan.md,
docs/design/platform-tables.md, the ADRs named above, openspec/specs/{postgresql-dialect,schema-migrations}/spec.md and the platform
specs, src/Karu.Data/Platform/*, src/Karu.Data.PostgreSql/*, src/Karu.Data.Providers/DataSources.cs, tests/*/PgSchema.cs, and the newest
folder in openspec/changes/archive/ as the pattern. tasks.md follows that pattern: waves, shared rules, and per group the files, an exact
test command, the backend gate with KARU_TEST_POSTGRES, and disjoint files per group; split any group too large for one Sonnet session
(150 turns). Do not implement anything. When done, run openspec validate add-platform-schema and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-platform-schema" && git push -u origin feat/add-platform-schema
```

**B. Apply** — after you accept ADR-0043.

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-platform-schema
```

**C. Verify** — run the gate, then by hand: create an empty database, set `platformSchema: karu` on the backoffice `postgres` data
source in a scratch copy, run `karu migrate` and the runtime, and check with `\dt karu.*` and `\dt public.*` in psql.

```text
/review the add-platform-schema branch against its proposal and specs. Focus: any karu_ name still unqualified on a PostgreSQL path
(raw SQL, SqlKata, Dapper, journals, registry sync, jobs); the embedded platform scripts or their checksums changed; search_path set
outside the initialization transaction or at connection level; the guard missing a case (tables in public, journal elsewhere);
behaviour change when platformSchema is absent; SQLite accepting platformSchema; identifiers concatenated without quoting.
```

**D. Archive**

```text
/openspec-archive-change add-platform-schema
```

```bash
git add -A && git commit -m "openspec: archive add-platform-schema" && git push
```

Then open the pull request into `main`, merge it, and tick C2.

---

## C3 — `add-db-import`

**Why.** Writing the mapping by hand for a hundred tables is the real barrier; the schema reader from C1 can write it.

**Scope.** `karu db import`, a pure `ModelImporter`, golden import of both fixtures. **Relies on:** ADR-0036, ADR-0042, ADR-0043.
**New ADR:** 0044. **Models touched:** writes application and infrastructure files; changes no model format.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-db-import
hermes
```

```text
/openspec-propose add-db-import: generate a Karu model from an existing database, per docs/design/karu-brownfield-plan.md (decision B10,
Design section 3, change C3). Settled, do not reopen: (1) CLI karu db import <folder> --datasource <name> [--schema <s>]... [--tables
<glob>]... [--feature <name>] [--strip-prefix <p>] [--dry-run] [--force] in a new src/Karu.Cli/DbCommand.cs, wired into Program.cs and
its usage text. (2) src/Karu.Data/Import/ModelImporter.cs is pure: a DatabaseSchema (from ISchemaIntrospector) and options in, file
texts and diagnostics out. Names: entity = PascalCase of the table after --strip-prefix, field = camelCase of the column, a foreign key
column becomes a reference named after the column without _id or ID; no plural or singular guessing; collisions get a numeric suffix
and a warning. Types through a per-provider compatibility table; unsupported columns go to ignore: with a warning. Keys: a generated
single integer becomes the default id with id.column and generate; anything the current model cannot express (uuid, string or
composite keys before add-record-keys and add-composite-keys exist) makes the table readOnly with a warning naming the change that
will lift it; no primary key makes it readOnly with a warning; a view is readOnly; triggers give a note. Foreign keys to tables outside
the import become plain fields with a warning. (3) It writes features/<f>/<f>.app.yaml and infra/storage/<f>.yaml through ModelFormatter
(application and infrastructure kinds), listing every mapped column explicitly as decision B11 requires, adds the feature to app.yaml, and adds platformSchema: karu to a postgresql data source that
lacks it. Before writing, MetamodelBuilder.Build must succeed on a temporary copy; existing files are refused without --force; --dry-run
prints the files and diagnostics; connection strings are never printed. Write ADR-0044 "Generate the model from an existing database"
as Proposed; it reverses the karu-phase-5-plan.md out-of-scope line for scaffold (amend that line with a pointer). Relies on ADR-0036,
0042, 0043. No new package. Plan groups: G1 ModelImporter and naming with golden tests over hand-built DatabaseSchema values; G2 the
CLI command, write and round-trip checks; G3 golden import of samples/legacy-orders/fixtures/sqlite.sql and, under KARU_TEST_POSTGRES,
postgresql.sql, matching the committed sample mapping apart from labels; G4 docs (docs/guide/build/existing-databases.md import
walkthrough, docs/guide/reference/cli.md).
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-brownfield-plan.md, the ADRs named above,
the storage-mapping and schema-introspection specs in openspec/specs/, src/Karu.Data/Schema/DatabaseSchema.cs, the two introspectors,
src/Karu.Model/Format/ModelFormatter.cs, src/Karu.Cli/Program.cs, samples/legacy-orders/, and the newest folder in openspec/changes/archive/
as the pattern. tasks.md follows that pattern: waves, shared rules, and per group the files, an exact test command, the backend gate
with KARU_TEST_POSTGRES, and disjoint files per group; split any group too large for one Sonnet session (150 turns). Do not implement
anything. When done, run openspec validate add-db-import and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-db-import" && git push -u origin feat/add-db-import
```

**B. Apply** — after you accept ADR-0044.

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-db-import
```

**C. Verify** — run the gate, then by hand: import the SQLite fixture into an empty folder, run `karu validate` and `karu db verify`
on it, and start the runtime.

```text
/review the add-db-import branch against its proposal and specs. Focus: generated YAML that fails karu fmt --check or karu validate;
files written before the round-trip check or overwritten without --force; connection strings in output or logs; names that collide or
are not valid model names; unsupported types silently mapped instead of ignored with a warning; tables made writable without a usable
key; nondeterministic output order; logic that belongs in the introspector leaking into the CLI.
```

**D. Archive**

```text
/openspec-archive-change add-db-import
```

```bash
git add -A && git commit -m "openspec: archive add-db-import" && git push
```

Then open the pull request into `main`, merge it, and tick C3.

---

## C4 — `add-record-keys`

**Why.** Legacy tables use uuid and string keys, and the platform tables store keys as `bigint`. One key type is needed everywhere
before composite keys can exist.

**Scope.** `RecordKey`, `KeyDef`, `id:` syntax; int32, int64, uuid and string ids; uuidv7; platform migration `0007_record_keys.sql`;
API, SDK, generator and web. **Relies on:** D28, ADR-0004, ADR-0015, ADR-0025, ADR-0032, ADR-0042. **New ADR:** 0045, which you
must sign because it keeps the int64 default against D28. **Models touched:** application (`id:`), infrastructure
(`id.generate: uuidv7`), renderer.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-record-keys
hermes
```

```text
/openspec-propose add-record-keys: one canonical record key throughout Karu and typed single ids, per docs/design/karu-brownfield-plan.md
(decisions B4, B5, B6; Design section 2; Relationship to D28; change C4). Settled, do not reopen: (1) Application model: an entity may
declare id: <int32 | int64 | uuid | string> or id: { type, assigned: true|false, max } (string needs max); absent means today's id,
int64, identity, a JSON number, byte-identical. Infrastructure: id.generate gains uuidv7 (generated in SavePipeline) for uuid ids; string
ids must be assigned. Rules in KARU3xx. (2) KeyDef on EntityDef (ordered parts, surrogate or declared, generation); every use of id moves
to entity.Key. RecordKey in src/Karu.Extensions.Sdk/RecordKey.cs, with no dependencies: integer as ASCII decimal without sign or leading
zeros, uuid lowercase hyphenated, string as stored and not empty; single-part keys are unescaped; the composite form (parts joined by
comma, % as %25 and comma as %2C) is defined and tested now but only used by add-composite-keys. (3) JSON: int32 ids and the implicit
default id are numbers; declared or mapped int64, uuid and string ids are strings; RefValue carries a RecordKey. (4) API: every route
with {id} reads the raw path segment through a RecordKeyRoute helper (IHttpRequestFeature.RawTarget) and unescapes it once; tests for /,
%, comma, space, + and non-ASCII. (5) Platform migration 0007_record_keys.sql for both dialects: record_id and target_record_id become
record_key and target_record_key (TEXT COLLATE "C" on PostgreSQL, TEXT on SQLite), filled with CAST(record_id AS TEXT), in
karu_approval_request, karu_approval_audit, karu_audit_entry, karu_notification and karu_command_request; indexes and the record_id > 0
check rebuilt on the key; the pending-approval EXISTS compares the entity key with record_key. SQLite rebuilds those tables, so
IPlatformMigrationProvider gets an optional hook like IMigrationSessionSql (foreign keys off before BEGIN, foreign_key_check before commit,
back on in finally). (6) SDK and generator: EntityRecord.Key, HandlerData.Run(string, RecordKey, ...) and Create returning RecordKey,
EventRecord.SourceKey, typed records expose Key; the long overloads stay and keep working. (7) Web: id is number | string, every URL
uses encodeURIComponent(String(id)), reference equality compares String(), approvals use recordKey. (8) Import: uuid and string keyed
tables become writable. The fixtures gain a uuid-keyed and a string-keyed table. Write ADR-0045 "Record keys and typed single ids
(partial implementation of D28)" as Proposed, stating the deferrals: uuid as default, unsigned, 128-bit and arbitrary ids, custom key
domains, the rest of the type catalogue. Update docs/design/platform-tables.md. Relies on D28 and ADR-0004, 0015, 0025, 0032, 0042. No new
package. Plan groups as in the design plan, C4: G1 RecordKey, KeyDef, id syntax and rules; G2 long to RecordKey in records and queries;
G2b commands and events; G3 platform 0007 and the hook, with an upgrade test from platform version 6 with approvals, audit, notifications
and command requests on both dialects; G4 API and RecordKeyRoute; G5 SDK, generator and testing fakes; G6 web; G7 import, fixtures and
docs (docs/guide/build/entities-and-fields.md, existing-databases.md, docs/guide/host/upgrading.md with the 0007 lock warning).
samples/backoffice JSON and every greenfield golden stay byte-identical.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md (D28 in full), docs/design/karu-brownfield-plan.md,
docs/design/platform-tables.md, the ADRs named above, openspec/specs/{metamodel,entity-references,platform-records}/spec.md and the
approvals, audit, notifications and idempotent-commands specs, src/Karu.Extensions.Sdk/, src/Karu.Extensions.Generator/,
src/Karu.Data/Records/, src/Karu.Data/Platform/, src/Karu.Runtime/ApiEndpoints.cs, web/src/app/templates/, and the newest folder in
openspec/changes/archive/ as the pattern. tasks.md follows that pattern: waves, shared rules, and per group the files, an exact test
command, the backend gate with KARU_TEST_POSTGRES, the frontend gate for G6, and disjoint files per group; split any group too large for
one Sonnet session (150 turns). Do not implement anything. When done, run openspec validate add-record-keys and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-record-keys" && git push -u origin feat/add-record-keys
```

**B. Apply** — after you sign ADR-0045.

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-record-keys
```

**C. Verify** — run the gate, then by hand: upgrade a copy of a backoffice database that has approvals and audit entries, and open a
customer with a string key containing `/` in the browser.

```text
/review the add-record-keys branch against its proposal and specs. Focus: a remaining long id on any path a non-integer key can reach
(records, commands, events, aggregates, approvals, audit, notifications, jobs, idempotent requests, scenarios, web); greenfield JSON or
goldens that changed; route values read after ASP.NET decoding; 0007 losing or misconverting rows, or leaving SQLite foreign keys off on
failure; int64 above 2^53 as a JSON number; SDK source compatibility for existing extensions; RecordKey parsing that accepts two forms
for one key.
```

**D. Archive**

```text
/openspec-archive-change add-record-keys
```

```bash
git add -A && git commit -m "openspec: archive add-record-keys" && git push
```

Then open the pull request into `main`, merge it, and tick C4.

---

## C5 — `add-composite-keys`

**Why.** Order lines, ERP periods and link tables are keyed by several columns; until now import marks them read-only.

**Scope.** `key: [...]`, multi-column references, joins and foreign keys, children of composite roots, generated key structs,
date key parts. **Relies on:** ADR-0015, ADR-0033, ADR-0042, ADR-0045. **New ADR:** 0046. **Models touched:** application (`key:`),
infrastructure (multi-column `columns`), renderer.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-composite-keys
hermes
```

```text
/openspec-propose add-composite-keys: natural and composite record keys, per docs/design/karu-brownfield-plan.md (decision B4, Design
section 2 "Composite specifics", change C5). Settled, do not reopen: (1) Application model: key: [field, ...] on an entity declares a
natural key of its own fields in key order, instead of the surrogate id; key fields are required, read-only after create (changing one
is 422 readOnly), and of type int, string (with max), uuid, date, or a reference whose target has an allowed key. Decimal, bool, enum
and datetime parts are refused. Rules in KARU3xx. (2) Infrastructure: a reference to a composite target maps to a list of columns in the
target's key order (columns: { order: [OrderID, CompanyID] }); two writable fields on one column stay refused unless one is read-only.
(3) RecordKey composite form from add-record-keys: parts in key order joined by comma, % as %25 and comma as %2C, dates as YYYY-MM-DD,
composite reference parts flattened depth-first. (4) Metamodel: KeyDef with several parts; a reference to a composite target is stored as
synthetic part fields named <field>.<targetPart>, like value-object parts. (5) Reads: ResolvedJoin joins on a list of column pairs; the
sort tie-break appends every key column in order; get-by-key and reference filters expand to an AND of equalities; golden SQL per
dialect. (6) Writes: INSERT returns every key column; UPDATE and DELETE match every key column plus the live condition; children of a
composite root carry a multi-column owner reference; collection commands work on them. (7) SDK and generator: a readonly record struct
<Entity>Key(...) with ToRecordKey() and Parse for each composite entity, HandlerData.Run(string, <Entity>Key, ...). (8) Web and API:
composite keys in URLs, lookups and reference pickers. (9) Import emits key: for composite primary keys and multi-column references; the
fixtures gain order_details (order_id, product_id) with a composite foreign key from a child table, and a table keyed by
(company_code, period_date). Write ADR-0046 "Composite record keys (extends D28)" as Proposed, stating that date parts are allowed.
Relies on ADR-0015, 0033, 0042, 0045. No new package. Plan groups as in the design plan, C5: G1 rules and metamodel; G2 reads, joins and
golden SQL; G3 writes, aggregates and collection actions; G4 generator key structs; G5 API, web and a Playwright test in
web/e2e/brownfield.spec.ts (composite detail URL round trip, keys with comma and slash); G6 import, fixtures and docs. Greenfield output
stays byte-identical.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md (D28), docs/design/karu-brownfield-plan.md, the ADRs named
above, openspec/specs/{record-keys,storage-mapping,entity-references,aggregates,collection-commands}/spec.md (whichever exist),
src/Karu.Data/Query/{QueryResolver,ResolvedQuery}.cs, src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs, both write builders,
src/Karu.Data/Records/{SavePipeline,AggregateWriter}.cs, src/Karu.Extensions.Generator/, and the newest folder in
openspec/changes/archive/ as the pattern. tasks.md follows that pattern: waves, shared rules, and per group the files, an exact test
command, the backend gate with KARU_TEST_POSTGRES, the frontend gate for G5, and disjoint files per group; split any group too large for
one Sonnet session (150 turns). Do not implement anything. When done, run openspec validate add-composite-keys and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-composite-keys" && git push -u origin feat/add-composite-keys
```

**B. Apply** — after you accept ADR-0046.

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-composite-keys
```

**C. Verify** — run the gate, then by hand: edit an order line and a period-keyed row in the browser, and check the audit trail
shows their keys.

```text
/review the add-composite-keys branch against its proposal and specs. Focus: a join, filter, update, delete or EXISTS matching only the
first key column; key order differing between URL, RecordKey, joins and generated structs; a key part changeable after create; parsing
ambiguity in escaped keys; children of composite roots losing their owner; date parts formatted by culture; greenfield output changed.
```

**D. Archive**

```text
/openspec-archive-change add-composite-keys
```

```bash
git add -A && git commit -m "openspec: archive add-composite-keys" && git push
```

Then open the pull request into `main`, merge it, and tick C5.

---

## C6 — `add-legacy-values`

**Why.** Legacy data breaks Karu's strict converters: enum values nobody declared, dates in three formats, padded `char(n)` codes.

**Scope.** Value policies per mapped field, read leniently and written in one declared form. **Relies on:** ADR-0002, ADR-0021,
ADR-0042. **New ADR:** 0047. **Models touched:** infrastructure (`values:`), renderer (unknown enum display).

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-legacy-values
hermes
```

```text
/openspec-propose add-legacy-values: read and write imperfect legacy values on mapped entities, per docs/design/karu-brownfield-plan.md
(Design section 7, change C6). Settled, do not reopen: (1) infra/storage/<feature>.yaml gets values: per field on mapped entities only:
unknown: keep for enums (an undeclared stored value is read as it is, shown as "Unknown (X)" in the UI, and accepted back only when
unchanged; any new value must be declared); formats: [...] for date and datetime text on SQLite (read any listed format, write the
first); epoch: seconds | millis for SQLite Unix time; trim: true for PostgreSQL char(n). Integer booleans (0 and 1 in smallint or integer)
and real or double columns read as decimal (with a startup warning that they are inexact) are recognised from the physical type without
a policy. (2) The policies are codecs in both *ValueConverter.cs, selected by the metamodel; no logic in YAML beyond these named options.
(3) Every tolerated value is counted per field and logged at a bounded rate, so lenient reads do not hide damage. (4) MappedSchemaCheck
accepts the newly compatible types; karu db import emits policies it can infer (char(n) gives trim, an enum-like check constraint gives
values, a text date column gives a formats placeholder with a warning). (5) The fixtures gain rows with an undeclared status, three date
formats, epoch times and padded codes. Write ADR-0047 "Value policies for legacy data on mapped entities" as Proposed. Relies on ADR-0002,
0021, 0042. No new package. Plan groups: G1 schema, rules and StorageDef value policies; G2 codecs in both converters with round-trip
tests; G3 validation (unchanged-value acceptance), UiMetadata and the web unknown-enum display with a Playwright test; G4 check, import,
fixtures and docs. Managed entities and greenfield output are unchanged.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-brownfield-plan.md, the ADRs named above,
openspec/specs/{storage-mapping,sqlite-dialect,postgresql-dialect}/spec.md, src/Karu.Data.Sqlite/SqliteValueConverter.cs,
src/Karu.Data.PostgreSql/PostgreSqlValueConverter.cs, src/Karu.Data/Records/RecordRules.cs, and the newest folder in
openspec/changes/archive/ as the pattern. tasks.md follows that pattern: waves, shared rules, and per group the files, an exact test
command, the backend gate with KARU_TEST_POSTGRES, the frontend gate for G3, and disjoint files per group; split any group too large for
one Sonnet session (150 turns). Do not implement anything. When done, run openspec validate add-legacy-values and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-legacy-values" && git push -u origin feat/add-legacy-values
```

**B. Apply** — after you accept ADR-0047.

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-legacy-values
```

**C. Verify** — run the gate, then by hand: open an order with an undeclared status, save it unchanged, then try to save a new
undeclared status.

```text
/review the add-legacy-values branch against its proposal and specs. Focus: a policy reachable on a managed entity; an unknown enum value
accepted when it changed; writes in a format other than the first declared; date parsing that depends on culture or time zone; tolerated
values not counted; real columns silently treated as exact; logging that floods on a large table.
```

**D. Archive**

```text
/openspec-archive-change add-legacy-values
```

```bash
git add -A && git commit -m "openspec: archive add-legacy-values" && git push
```

Then open the pull request into `main`, merge it, and tick C6.

---

## C7 — `add-entity-adoption`

**Why.** A team that has moved to Karu wants Karu migrations to own the table from now on, without recreating it.

**Scope.** Snapshot format 3 with a v2 upgrade; DDL for physical names, schemas and typed or composite keys; baseline scripts;
`karu db adopt`. **Relies on:** ADR-0006, ADR-0010, ADR-0042, ADR-0045, ADR-0046. **New ADR:** 0048. **Models touched:**
infrastructure (`mode`), migrations.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-entity-adoption
hermes
```

```text
/openspec-propose add-entity-adoption: turn mapped entities into managed ones without recreating their tables, per
docs/design/karu-brownfield-plan.md (decisions B1, B9; Design section 6; change C7). Settled, do not reopen: (1) Snapshot format 3 adds
the table schema, the key (parts and generation), physical column names (always written), the soft-delete strategy, and references as
{ table, schema, columns }. Format 2 is still read: physical names come from today's naming rule (moved from AlterDiff.OldField into the
parser), and the key and soft delete take their defaults. MigrationStatus and MigrationCheck compare a v2 file by structure, not bytes;
karu migrations add with no model change rewrites v2 as v3, writes no script and prints "snapshot upgraded to format 3". No database is
recreated; only format 1 keeps the "recreate" message. (2) Managed entities may now use the storage overrides, typed ids and key: (lifting
the add-storage-mapping refusal); SchemaOperation, AlterDiff, SnapshotDiff, ScriptWriter and both DDL generators handle schema-qualified
names, physical names, typed and composite primary keys, multi-column foreign keys and soft-delete strategies. (3) karu db adopt <folder>
<Feature.Entity>... [--datasource <name>]: runs MappedSchemaCheck for those entities and stops on any error; on SQLite refuses tables with
triggers, partial indexes or checks the model cannot express, saying to keep the entity mapped; changes mode: mapped to mode: managed in
infra/storage/<f>.yaml keeping comments; writes migrations/<dialect>/NNNN_adopt_<entity>.sql for every declared dialect starting with
"-- karu:baseline <Feature.Entity>, ..." and holding the full CREATE TABLE and indexes from the mapping; writes snapshot v3; journals the
script as applied in the selected data source without running it. (4) MigrationRunner: a baseline script whose listed tables all exist
and pass the check is journaled without running ("baselined <script>"); if none exist it runs normally (fresh dev, CI and scenario
databases); if only some exist it fails and names them. Write ADR-0048 "Adopting mapped tables with baseline migrations" as Proposed and
amend ADR-0006 and ADR-0010. Relies on ADR-0006, 0010, 0042, 0045, 0046. No new package. Plan groups as in the design plan, C7: G1 snapshot
v3, v2 upgrade and structural comparison, with a test that the committed samples/backoffice/migrations/model-snapshot.json (v2) passes
startup unchanged; G2 DDL and diff for physical names and keys, with golden DDL per dialect; G3 baseline handling in MigrationRunner;
G4 karu db adopt, including the SQLite refusal; G5 docs (docs/guide/build/migrations.md, existing-databases.md) and greenfield examples
of id: uuid and key:. samples/legacy-orders adopts one entity (customers) and gains its first migrations/ folder.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-brownfield-plan.md, the ADRs named above,
openspec/specs/schema-migrations/spec.md in full, src/Karu.Data/Migrations/*, both DDL generators and type mappers, and the newest folder
in openspec/changes/archive/ as the pattern. tasks.md follows that pattern: waves, shared rules, and per group the files, an exact test
command, the backend gate with KARU_TEST_POSTGRES, and disjoint files per group; split any group too large for one Sonnet session (150
turns). Do not implement anything. When done, run openspec validate add-entity-adoption and list open questions.
```

```bash
git add openspec docs && git commit -m "openspec: propose add-entity-adoption" && git push -u origin feat/add-entity-adoption
```

**B. Apply** — after you accept ADR-0048.

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-entity-adoption
```

**C. Verify** — run the gate, then by hand: on a PostgreSQL copy of the fixture, `karu db adopt samples/legacy-orders
Sales.Customer`, add an optional field, `karu migrations add`, `karu migrate`, and start the runtime. Then run `karu migrate` on an
empty database and check the baseline script creates the table.

```text
/review the add-entity-adoption branch against its proposal and specs. Focus: false drift on an existing v2 snapshot; a v2 snapshot that
reads back differently from what its scripts built; baseline scripts run against existing tables or skipped on empty ones; partial
baselines not refused; adopt rewriting YAML it should not or losing comments; SQLite adoption of tables whose rebuild would drop
triggers or checks; DDL that differs between the two dialects in meaning; greenfield scripts or goldens changed.
```

**D. Archive**

```text
/openspec-archive-change add-entity-adoption
```

```bash
git add -A && git commit -m "openspec: archive add-entity-adoption" && git push
```

Then open the pull request into `main`, merge it, and tick C7. Brownfield is done: update the design plan's "Existing databases"
paragraph and the D28 follow-up with what was built.
