# Design: add-platform-schema

## Context

See proposal.md for the why, and [docs/design/karu-brownfield-plan.md](../../../docs/design/karu-brownfield-plan.md)
(decision B7, Design section 5) for the settled decisions. This design confirms them and settles how they land in the
code.

What the code does today:

- **Names.** `PlatformSchema.TableName(PlatformTable)` (`src/Karu.Data/Platform/PlatformQueries.cs`) maps the 16 platform
  tables to `karu_*`. Copies of that mapping exist in `PlatformRegistrySynchronizer.TableName` and in the
  `PlatformSqlBuilder.Insert` and `RenameRegistry` switches. Stores pass table names as strings to
  `ApprovalStorage.Insert` (`ApprovalRepository`, `ApprovalAuditWriter`, `AuditTrailWriter`, `NotificationStore`,
  `JobRunStore`, `CommandRequestStore`). `PlatformQueryCompiler.Compile(ApprovalPendingQuery)` joins five literal tables.
- **Quoting.** `PlatformSqlBuilder.Insert` and `RenameRegistry` quote the table (`"karu_user"`); `UpsertUser`,
  `DeleteUserRoles` and `InsertUserRole` do not. SqlKata quotes each dot-separated part itself. The PostgreSQL journal
  quotes `"karu_migrations"`; both platform journals are unquoted `karu_platform_migrations`.
- **Wiring.** `PostgreSqlProvider(connectionString)` builds its platform SQL, journals, platform migration provider and
  `SqlKataQueryCompiler`. `DataSources.Select` is the only place that creates it from a `DataSourceDef`.
- **Order at startup.** `RuntimeHost` runs `MigrationStatus.Check` (reads `karu_migrations`; a missing table reads as
  empty), then `PlatformMigrationRunner.Initialize` in one locked transaction (`BeginInitialization`), then serves.
  `karu migrate` runs `MigrationRunner.Migrate`, which creates `karu_migrations` and applies scripts.
- **Tests.** `PgSchema` gives each PostgreSQL test a `t_<guid>` schema through a connection-level `Search Path`.

## Goals / Non-Goals

**Goals:**
- With `platformSchema: karu`, every platform table and both journals live in `karu`, on every PostgreSQL path: runtime,
  `karu migrate`, scenarios, jobs.
- Without it, nothing changes: same tables in the same schema, same script checksums, same goldens.
- A configuration that would start a second platform history is refused before anything is written.

**Non-Goals:**
- Moving the tables of existing installs (operators run the printed steps).
- Platform schema on SQLite (one file, no schemas), SQL Server.
- Placing managed application tables in a schema (they keep following the connection's search path).

## Decisions

### D1. The setting

`schemas/datasources.schema.json` adds `platformSchema` (`string`, pattern `^[a-z_][a-z0-9_]*$`, `maxLength` 63).
`DatasourceRules` adds it to `AllowedKeys` and reports:

- **KARU725** (error) at the key when the data source is `sqlite`, or when the name starts with `pg_` (PostgreSQL
  reserves it). The message says SQLite keeps platform tables in the database file.
- **KARU726** (warning) at a `postgresql` entry without `platformSchema` when the model has at least one mapped entity:
  "platform tables will be created in the connection's current schema, next to the mapped tables; set platformSchema,
  e.g. platformSchema: karu".

`DataSourceDef` gets `string? PlatformSchema = null` as its last parameter; `MetamodelBuilder` reads it.

Lower case only, unlike mapped names: the schema is Karu's own, so a simple name never needs quoting by hand in psql.

### D2. `PlatformNames`

```csharp
public sealed class PlatformNames(string? schema = null)
{
    public static PlatformNames Default { get; } = new();
    public const string Journal = "karu_migrations";
    public const string PlatformJournal = "karu_platform_migrations";
    public string? Schema => schema;
    public static string Name(PlatformTable table);      // karu_user (moved from PlatformSchema.TableName)
    public string Table(PlatformTable table);             // karu_user | karu.karu_user        (for SqlKata)
    public string Quoted(PlatformTable table);            // "karu_user" | "karu"."karu_user"  (for raw SQL)
    public string Quoted(string name);                    // the same for Journal and PlatformJournal
}
```

- `PlatformSchema.TableName` is removed. `PlatformRegistrySynchronizer.TableName` and the name arms of the
  `PlatformSqlBuilder` switches go away; those switches match on `PlatformTable`.
- `PlatformInsert(PlatformTable Table, …)` replaces the string. `ApprovalStorage.Insert` takes a `PlatformTable`, so the
  stores pass `T.AuditEntry` and not `"karu_audit_entry"`. Doc comments that mention a table name stay.
- `IPlatformSql` gets `PlatformNames Names => PlatformNames.Default`; its default methods and `PlatformSqlBuilder` use it.
  `PostgreSqlPlatformSql(names)` overrides it.
- `PlatformQueryCompiler(KataDialect, PlatformNames? names = null)` and `SqlKataQueryCompiler(dialect, names = null)`
  use `names.Table(...)` in `Compile(PlatformQuery)`, `Compile(PlatformUpdate)` and the pending-approval joins
  (`$"{names.Table(T.ApprovalAssignment)} as a"`).
- `PostgreSqlJournalSql(names)` uses `names.Quoted(PlatformNames.Journal)`. SQLite journal and platform SQL interpolate
  the bare constants, so their text is unchanged.

**Byte identity.** With `Default`, SqlKata output, DDL, snapshots, scripts, script checksums and every golden file are
unchanged. The only text that changes is the three user statements (`UpsertUser`, `DeleteUserRoles`,
`InsertUserRole`) and the PostgreSQL platform journal statements, which now quote their table name (`"karu_user"`). The
SQL is equivalent, and no golden file covers those statements.

### D3. Wiring

`PostgreSqlProvider(string? connectionString, string? platformSchema = null)` builds one `PlatformNames` and passes it to
`PostgreSqlPlatformSql`, `PostgreSqlJournalSql`, `PostgreSqlPlatformMigrationProvider` and `SqlKataQueryCompiler`.
`DataSources.Select` passes `def.PlatformSchema`. `Probe` passes none: DDL rendering never touches platform names.
SQLite providers use `PlatformNames.Default`.

### D4. Creating platform tables in the schema

`PostgreSqlPlatformMigrationProvider.BeginInitialization`, after the advisory lock and only when a schema is set, runs:

```sql
CREATE SCHEMA IF NOT EXISTS "karu";
SET LOCAL search_path TO "karu";
```

`SET LOCAL` ends with the transaction, so pooled connections are never left pointing at `karu`. The embedded scripts
`0001`–`0006` run unchanged, so their checksums stay the same. `CreateJournal`, `ReadJournal` and `InsertJournal`
use the qualified name anyway, so the journal never depends on the search path. Registry sync in the same transaction
uses `PlatformNames`.

`PostgreSqlJournalSql.Create` prefixes `CREATE SCHEMA IF NOT EXISTS "karu";` when a schema is set, because
`karu migrate` may run before the runtime first starts. `MigrationStatus` already reads a missing journal (and so a
missing schema) as "nothing applied".

Rejected: a connection-level `Search Path`. PgBouncer in transaction mode can drop it, managed `CREATE TABLE` in
application scripts would follow it, and reviewers reading SQL would not see where tables are.

### D5. Startup guard

`PlatformSchemaGuard` (`src/Karu.Data.PostgreSql/`) runs one fixed catalog query when a schema is set and differs from
`current_schema()`:

```sql
SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = current_schema() AND c.relkind IN ('r', 'p') AND c.relname = ANY(@names)
ORDER BY c.relname;
```

`@names` is the 16 platform tables and both journals, taken from `PlatformNames`. If the query finds any, the guard
returns a refusal:

```text
platform tables exist in schema 'public', but data source 'postgres' sets platformSchema 'karu'.
Move them before starting (one transaction, with the runtime stopped):
  CREATE SCHEMA IF NOT EXISTS "karu";
  ALTER TABLE "public"."karu_approval_request" SET SCHEMA "karu";
  …
or remove platformSchema to keep them where they are.
```

When `karu` also holds `karu_platform_migrations`, the message says that both schemas hold platform history, names
them, and gives no steps. Merging the two is a manual decision.

Before that, the guard refuses a platform schema that unqualified `CREATE TABLE` would land in (amended during apply,
approved by the decision-maker). It reads `current_user` and `current_setting('search_path')`, resolves `"$user"` to the
role, and takes the first entry that names an existing schema or the platform schema itself (which `CREATE SCHEMA` is
about to create). If that entry is the platform schema, application tables would share it, so it refuses:

```text
platformSchema 'karu' of data source 'postgres' would also hold the application's tables: the search_path is "$user", public, and "$user" is the role 'karu'.
Choose another platformSchema, for example 'karu_platform', or give the role a search_path that does not resolve to 'karu'.
```

Without `"$user"` the first line ends at the search_path; the example is left out when `<name>_platform` would exceed 63
bytes. Found by task 7.3: with the default search_path `"$user", public` and a role named `karu`, `platformSchema: karu`
made `"$user"` resolve to the new schema once it existed, so `karu migrate` created the application tables in `karu` and the
second-history check passed because `current_schema()` then equalled the platform schema. This rule also refuses a
platform schema equal to `current_schema()`, which the guard first let through.

It is exposed as `IDialectProvider.CheckPlatformSchema(DbConnection) => []` (a default member), and PostgreSQL overrides
it. Callers:

- `MigrationStatus.Check` adds its lines as problems, so the runtime exits 3 before platform initialization.
- `MigrationRunner.Migrate` returns `MigrationFailureKind.PlatformSchema` before touching the journal, so
  `karu migrate` exits 1.

Only the search_path and the current schema are inspected, never the whole database. Test databases hold many `t_<guid>` schemas with
platform tables, and so may shared servers. Removing `platformSchema` from an install that uses one is not detected
(the old schema's name is no longer known); `upgrading.md` says so.

### D6. Source check

`tests/Karu.Data.Tests/PlatformNameSourceTests.cs` reads every `src/**/*.cs` (excluding `bin/`, `obj/`) and fails on any
platform table or journal name (from `Enum.GetValues<PlatformTable>()` and the two constants) inside a string literal
on a line that is not a `//` or `///` comment. Allow-list: `src/Karu.Data/Platform/PlatformNames.cs`, plus `src/Karu.DevIdentityServer/SignInPage.cs`, whose
`"karu_user"` is the dev sign-in form field and not a table (amended during apply, approved by the decision-maker). The
message names the file, line and name. `karu_review`, `karu_new_` and cookie names are not platform names, so they
pass.

### D7. Tests

- **Unit.** `PlatformNames` (default and qualified, quoting); `PlatformSqlBuilder` and `PlatformQueryCompiler` with a
  schema; golden files `approval_pending_platform_schema.postgresql.sql` (new) beside the unchanged
  `mapped_approval_pending.*.sql`; datasource rules for KARU725 and KARU726.
- **PostgreSQL** (`[PostgresFact]`, `PgSchema`, platform schema `<PgSchema.Name>_karu`, dropped in `Dispose`):
  platform initialization twice; approvals, audit, notifications, jobs and an idempotent command end to end through
  the runtime test host. Afterwards, the test's current schema holds no `karu_%` relation, and the platform schema holds
  all 18. Because the current schema holds no platform tables, any unqualified platform statement fails the run.
- **Guard.** Tables in the current schema plus `platformSchema` → runtime exit 3 and `karu migrate` exit 1 with the
  steps. Applying the printed steps, then starting, succeeds and keeps the history. Both schemas holding a journal →
  refusal without steps. A platform schema the search_path resolves to (through `"$user"`, named first, or equal to the
  current schema) → runtime exit 3 and `karu migrate` exit 1, nothing created.
- **Unchanged.** The existing suite, goldens and `samples/backoffice` pass untouched.

## Risks / Trade-offs

- **A stray unqualified name silently uses the current schema** → the source check, plus the end-to-end test in which
  the current schema has no platform tables.
- **`SET LOCAL` leaks** → it is transaction-scoped by definition; a test runs a second statement on the same pooled
  connection after commit and checks `current_schema()`.
- **Operators remove the setting** → not detected (D5); documented in `upgrading.md` and `troubleshooting.md`.

## Open Questions

1. The brownfield prompt asks for one run with `REVOKE CREATE ON SCHEMA public` for the test role. The test role
   usually owns `public` (PostgreSQL 15+: `pg_database_owner`), so the revoke has no effect. D7 checks the same thing
   in a stronger way: the current schema holds no platform tables, so any stray unqualified read or write fails. Is
   that acceptable as the replacement?
2. Should `karu db verify` (C1) also run the guard? It is cheap, but it sits outside this change's scope as written.
