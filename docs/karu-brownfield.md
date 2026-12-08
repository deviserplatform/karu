# Karu brownfield — Hermes prompts

Dec 3, 2026 · revised Dec 6, 2026 · @Karthick · design in [design/karu-brownfield-plan.md](design/karu-brownfield-plan.md)

Copy-and-paste prompts that take Karu from greenfield-only to existing databases, one OpenSpec change at a time. The decisions
are fixed in the design plan (B1–B13). Every prompt below repeats the ones it needs, so Opus confirms them and does not reopen them.
To change a decision, edit the design plan first, then the prompt.

## Status

Tick each line when its change is archived and merged.

- [x] C1 `add-storage-mapping` — mapped entities, name overrides, schema reader, `karu db verify`
- [x] C2 `add-platform-schema` — `karu_` tables in their own PostgreSQL schema
- [ ] C3 `add-db-import` — `karu db import`, `char(n)` trimming
- [ ] C4 `add-record-keys` — `RecordKey`, int, uuid and string ids, platform `record_key`
- [ ] C5 `add-composite-keys` — `key: [...]` on entities nothing references

Run them in this order. C4 may come before C3 if a uuid- or string-keyed database is waiting. Hermes runs one child at a time on
the Pro plan, so nothing runs in parallel.

```text
C1 ──┬── C3 (also after C2)
     └── C4 ── C5
C2 ──┘
```

**Deferred** (revision of 6 December 2026, decision B12): `add-legacy-values` (was C6) and `add-entity-adoption` (was C7). Their
designs are under "Deferred" in the design plan; they get a prompt here only when a real database needs them.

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

**Scope.** `karu db import`, a pure `ModelImporter`, golden import of both fixtures, and `char(n)` padding trimmed on read
(B13). **Relies on:** ADR-0036, ADR-0042, ADR-0043. **New ADR:** 0044. **Models touched:** writes application and
infrastructure files; changes no model format.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-db-import
hermes
```

```text
/openspec-propose add-db-import: generate a Karu model from an existing database, per docs/design/karu-brownfield-plan.md (decisions B7,
B10, B11, B13; Design section 3; change C3). Settled, do not reopen: (1) CLI karu db import <folder> --datasource <name> --feature <name>
[--schema <s>] [--tables <glob>]... [--dry-run] [--force] in a new src/Karu.Cli/DbImportCommand.cs, dispatched from the existing
src/Karu.Cli/DbCommand.cs (karu db verify), wired into Program.cs and its usage text. One schema per run; no prefix stripping. (2) src/Karu.Data/Import/ModelImporter.cs is pure: a
DatabaseSchema (from ISchemaIntrospector) and options in, file texts and diagnostics out. Names: entity = PascalCase of the table, field
= camelCase of the column, a foreign key column becomes a reference named after the column without _id or ID; no plural or singular
guessing; collisions get a numeric suffix and a warning. Types through a per-provider compatibility table; unsupported columns go to
ignore: with a warning. Keys: a single integer primary key becomes the default id with id.column, generate and, on PostgreSQL, the
physical type; an integer key the database does not generate makes the table readOnly; anything the current model cannot express
(uuid or string keys before add-record-keys, composite keys before add-composite-keys, no usable key) leaves the table out with a
warning naming the change that will lift it; no primary key but a single integer unique index makes it readOnly; a view is
readOnly; triggers give a note. Foreign keys to tables outside the import, and foreign keys of more than one column, become plain fields
with a warning. (3) It writes features/<f>/<f>.app.yaml and infra/storage/<f>.yaml through ModelFormatter (application and
storage kinds), listing every mapped column explicitly as decision B11 requires and writing the physical type of every char(n)
column, adds the feature to app.yaml, and adds platformSchema: karu_platform to a postgresql data source that lacks it. Before writing,
MetamodelBuilder.Build must succeed on a temporary copy; existing files are refused without --force; --dry-run prints the files and
diagnostics; connection strings are never printed; output order is deterministic. (4) B13: on PostgreSQL, a mapped string field whose
physical type is char(n) or character(n) is read with trailing spaces removed by the PostgreSQL value converter, selected by the
metamodel; writes are unchanged because PostgreSQL pads them; no setting, managed entities and SQLite unchanged. Write ADR-0044 "Generate
the model from an existing database" as Proposed, covering the char(n) rule; it reverses the karu-phase-5-plan.md out-of-scope line for
scaffold (amend that line with a pointer). Relies on ADR-0036, 0042, 0043. No new package. Plan groups: G1 ModelImporter and naming
with golden tests over hand-built DatabaseSchema values; G2 the CLI command, write and round-trip checks; G3 golden import of
samples/legacy-orders/fixtures/sqlite.sql and, under KARU_TEST_POSTGRES, postgresql.sql, covering every table, key column, column and
reference of the committed sample mapping, with the remaining differences asserted; G4 char(n) trimming, with a char(n) code column added to both fixtures and the sample; G5 docs
(docs/guide/build/existing-databases.md import walkthrough, docs/guide/reference/cli.md, docs/guide/reference/model-files.md).
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-brownfield-plan.md, the ADRs named above,
the storage-mapping and schema-introspection specs in openspec/specs/, src/Karu.Data/Schema/DatabaseSchema.cs, the two introspectors,
src/Karu.Data.PostgreSql/PostgreSqlValueConverter.cs, src/Karu.Model/Format/ModelFormatter.cs, src/Karu.Cli/Program.cs,
samples/legacy-orders/, and the newest folder in openspec/changes/archive/ as the pattern. tasks.md follows that pattern: waves, shared
rules, and per group the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, and disjoint files per group; split any
group too large for one Sonnet session (150 turns). Do not implement anything. When done, run openspec validate add-db-import and list
open questions.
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
on it, and start the runtime. On PostgreSQL, open a row with a `char(n)` code and check it shows without padding.

```text
/review the add-db-import branch against its proposal and specs. Focus: generated YAML that fails karu fmt --check or karu validate;
files written before the round-trip check or overwritten without --force; connection strings in output or logs; names that collide or
are not valid model names; unsupported types silently mapped instead of ignored with a warning; tables made writable without a usable
key; nondeterministic output order; logic that belongs in the introspector leaking into the CLI; char(n) trimming reaching a managed
entity, SQLite or the write path.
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

**Scope.** `RecordKey`, `KeyDef`, `id:` syntax; int, uuid and string ids; platform migration `0007_record_keys.sql`; API, SDK,
generator and web. **Relies on:** D28, ADR-0004, ADR-0015, ADR-0025, ADR-0032, ADR-0042. **New ADR:** 0045, which you must sign
because it keeps the int64 default and integer ids as JSON numbers against D28. **Models touched:** application (`id:`), renderer.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-record-keys
hermes
```

```text
/openspec-propose add-record-keys: one canonical record key throughout Karu and typed single ids, per docs/design/karu-brownfield-plan.md
(decisions B4, B5, B6, B12; Design section 2; Relationship to D28; change C4). Settled, do not reopen: (1) Application model: an entity
may declare id: <int | uuid | string> or id: { type, assigned: true|false, max } (string needs max). There is no int32/int64 split: an
int id is long in the engine whatever its physical width, as mapped ids are since add-storage-mapping. Absent means today's id, int64,
identity, a JSON number, byte-identical. String ids must be assigned; uuid ids are assigned or generated by the database (generate:
default); there is no uuidv7 generation in Karu. Rules in KARU3xx. (2) KeyDef on EntityDef (ordered parts, surrogate or declared,
generation); every use of id moves to entity.Key. RecordKey in src/Karu.Extensions.Sdk/RecordKey.cs, with no dependencies: integer as
ASCII decimal without sign or leading zeros, uuid lowercase hyphenated, string as stored and not empty; single-part keys are unescaped;
the composite form (parts joined by comma, % as %25 and comma as %2C) and RecordKey.Of(parts...) are defined and tested now but only
used by add-composite-keys. (3) JSON: every integer id, implicit or declared, stays a number; uuid and string ids are strings; RefValue
carries a RecordKey. (4) API: every route with {id} reads the raw path segment through a RecordKeyRoute helper
(IHttpRequestFeature.RawTarget) and unescapes it once; tests for /, %, comma, space, + and non-ASCII. (5) Platform migration
0007_record_keys.sql for both dialects: record_id and target_record_id become record_key and target_record_key (TEXT COLLATE "C" on
PostgreSQL, TEXT on SQLite), filled with CAST(record_id AS TEXT), in karu_approval_request, karu_approval_audit, karu_audit_entry,
karu_notification and karu_command_request; indexes and the record_id > 0 check rebuilt on the key; the pending-approval EXISTS compares
the entity key with record_key. Platform names go through PlatformNames (add-platform-schema). SQLite rebuilds those tables, so
IPlatformMigrationProvider gets an optional hook like IMigrationSessionSql (foreign keys off before BEGIN, foreign_key_check before
commit, back on in finally). (6) SDK and generator: EntityRecord.Key, HandlerData.Run(string, RecordKey, ...) and Create returning
RecordKey, EventRecord.SourceKey, typed records expose Key; the long overloads stay and keep working. (7) Web: id is number | string,
every URL uses encodeURIComponent(String(id)), reference equality compares String(), approvals use recordKey. (8) Import: uuid and
string keyed tables become writable. The fixtures gain a uuid-keyed and a string-keyed table (a key containing / and comma in the rows).
Write ADR-0045 "Record keys and typed single ids (partial implementation of D28)" as Proposed, stating the deferrals: uuid as default,
UUIDv7 generation, int64 ids as JSON strings, unsigned, 128-bit and arbitrary ids, custom key domains, the rest of the type catalogue.
Update docs/design/platform-tables.md. Relies on D28 and ADR-0004, 0015, 0025, 0032, 0042. No new package. Plan groups as in the design
plan, C4: G1 RecordKey, KeyDef, id syntax and rules; G2 long to RecordKey in records and queries; G2b commands and events; G3 platform
0007 and the hook, with an upgrade test from platform version 6 with approvals, audit, notifications and command requests on both
dialects, PostgreSQL also with a platformSchema; G4 API and RecordKeyRoute; G5 SDK, generator and testing fakes; G6 web; G7 import,
fixtures and docs (docs/guide/build/entities-and-fields.md, existing-databases.md, docs/guide/reference/model-files.md,
docs/guide/host/upgrading.md with the 0007 lock warning). samples/backoffice JSON and every greenfield golden stay byte-identical.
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
goldens that changed; an integer id serialised as a string; route values read after ASP.NET decoding; 0007 losing or misconverting rows,
or leaving SQLite foreign keys off on failure; an unqualified platform name in 0007 or the hook; SDK source compatibility for existing
extensions; RecordKey parsing that accepts two forms for one key.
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

**Why.** Order lines and link tables are keyed by several columns; until now import marks them read-only. Nothing usually references
them, which keeps this change small.

**Scope.** `key: [...]` on entities that no other entity references and that have no children; key match in reads, writes and
aggregates; composite keys in URLs and platform records. **Relies on:** ADR-0015, ADR-0033, ADR-0042, ADR-0045. **New ADR:** 0046.
**Models touched:** application (`key:`), renderer.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-composite-keys
hermes
```

```text
/openspec-propose add-composite-keys: composite record keys on entities that no other entity references, per
docs/design/karu-brownfield-plan.md (decisions B4, B12; Design section 2 "Composite specifics", change C5). Settled, do not reopen: (1)
Application model: key: [field, ...] on an entity declares a natural key of its own fields in key order, instead of the surrogate id; key
fields are required, always given by the caller (never generated), read-only after create (changing one is 422 readOnly), and of type
int, string (with max), uuid, or a reference to an entity with a single-part key. Date, datetime, decimal, bool and enum parts are
refused. No entity may reference an entity with key: (fields, snapshot: fields, command inputs), such an entity has no children of its
own, and approval rules on it are refused; it may itself be a child of a single-key root. Rules in KARU3xx. (2) Infrastructure: a mapped
entity with key: has no id: entry; its key columns are the key fields' columns, and MappedSchemaCheck already compares them, in order,
with the primary key or a unique index. (3) RecordKey composite form from add-record-keys: parts in key order joined by comma, % as %25
and comma as %2C; a reference part is its target's single key; RecordKey.Of(parts...) builds one. (4) Metamodel: KeyDef with several
parts; references, joins and foreign keys stay single-column, because every reference target still has a one-part key. (5) Reads:
get-by-key expands to an AND of equalities; the sort tie-break appends every key column in order; golden SQL per dialect. (6) Writes:
INSERT takes every key column as given; UPDATE and DELETE match every key column plus the live condition; AggregateWriter and collection
commands match the rows of a composite child entity by every key column. Audit, notifications and idempotent command requests store the
composite form in record_key. (7) SDK: no generated key structs; extensions use RecordKey.Of and RecordKey parts. (8) API and web:
composite keys in detail URLs and lookups through RecordKeyRoute and encodeURIComponent. (9) Import emits key: for a composite primary
key when no imported table references it, and otherwise keeps the table readOnly with a warning; a foreign key to a composite key stays
plain fields with a warning. The fixtures gain order_details (order_id, product_id, quantity) as a child of orders. Write ADR-0046
"Composite record keys on unreferenced entities (extends D28)" as Proposed, recording what is deferred: references to composite keys,
multi-column joins and foreign keys, composite roots with children, approvals on composite entities, date parts, generated key structs.
Relies on ADR-0015, 0033, 0042, 0045. No new package. Plan groups as in the design plan, C5: G1 rules and metamodel; G2 reads and golden
SQL; G3 writes, aggregates and collection actions; G4 API, web and a Playwright test in web/e2e/brownfield.spec.ts (composite detail URL
round trip, a key part with comma and slash); G5 import, fixtures and docs. Greenfield output stays byte-identical.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md (D28), docs/design/karu-brownfield-plan.md, the ADRs named
above, openspec/specs/{record-keys,storage-mapping,entity-references,aggregates,collection-commands}/spec.md (whichever exist),
src/Karu.Data/Query/{QueryResolver,ResolvedQuery}.cs, src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs, both write builders,
src/Karu.Data/Records/{SavePipeline,AggregateWriter}.cs, and the newest folder in openspec/changes/archive/ as the pattern. tasks.md
follows that pattern: waves, shared rules, and per group the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, the
frontend gate for G4, and disjoint files per group; split any group too large for one Sonnet session (150 turns). Do not implement
anything. When done, run openspec validate add-composite-keys and list open questions.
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

**C. Verify** — run the gate, then by hand: edit an order's lines in the browser, open an order line's detail URL directly, and
check the audit trail shows its composite key.

```text
/review the add-composite-keys branch against its proposal and specs. Focus: a reference, child collection or approval rule on a
composite entity accepted anywhere (model, commands, import); a get, update, delete or tie-break matching only the first key column;
key order differing between URL, RecordKey and SQL; a key part changeable after create; parsing ambiguity in escaped keys; composite
child rows lost or duplicated by AggregateWriter; greenfield output changed.
```

**D. Archive**

```text
/openspec-archive-change add-composite-keys
```

```bash
git add -A && git commit -m "openspec: archive add-composite-keys" && git push
```

Then open the pull request into `main`, merge it, and tick C5. Brownfield is done for now: update the design plan's "Existing
databases" paragraph and the D28 follow-up with what was built, and keep the deferred designs where they are.
