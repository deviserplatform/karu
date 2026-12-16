# Design: add-sqlserver-provider

## Context

The spec for this change is the SQL Server plan, `docs/design/karu-sqlserver-plan.md`. This change is its step S2, built
from "Design 2", decisions Q1–Q3 and Q5–Q8, the spike findings F1–F11, and contradictions 2–6. The settled points are
confirmed in D1 and not reopened. The rules in `docs/karu-sqlserver.md` also apply:
- Mirror `src/Karu.Data.PostgreSql` file by file.
- Keep SQLite and PostgreSQL output byte-identical.
- Add no package except the two named in D2.
- Leave public docs saying "being considered".

What already exists:
- **`IDialectProvider`** (`src/Karu.Data/Dialect/Contracts.cs:145`) bundles every dialect part.
  - Each member has a default where a provider may stay silent: `BeginWriteTransaction`, `BeginReadTransaction`,
    `OpenReadOnlySession`, `Introspector` and `CheckPlatformSchema`.
  - No shared code switches on dialect, except `KataDialect` in `src/Karu.Data.SqlKata` and the name switches in
    `src/Karu.Data.Providers/DataSources.cs` (`Dialects`, `Probe`, `Select`).
- **`KataDialect.SqlServer`** exists, and so do seven `.sqlserver.sql` goldens under
  `tests/Karu.Data.Sqlite.Tests/golden/`, driven by `GoldenSqlTestsSpecific` and `ParamGoldenSqlTestsSpecific`.
  - `ApplyTextMatch` (`SqlKataQueryCompiler.cs:159-167`) folds case only for PostgreSQL. On SQL Server it renders a
    plain `LIKE`, which is case-sensitive under BIN2.
  - Nothing escapes `[`.
- **`DialectLimits.MaxParameters`** (`src/Karu.Data/Dialect/DialectLimits.cs:6`) is declared and read nowhere.
- **Platform SQL.**
  - `PlatformSqlBuilder.Insert` and `UpsertUser` (`PlatformContracts.cs:144-192`) hard-code `RETURNING` and
    `ON CONFLICT`. Both are reached through overridable `IPlatformSql` members.
  - `PlatformMigrationRunner.Run` (`PlatformContracts.cs:56-109`) runs each script as one command and checksums the
    text it runs.
  - `MigrationRunner.Migrate` (`src/Karu.Data/Migrations/MigrationRunner.cs:71-80`) does the same for application
    scripts.
- **Startup database checks** already have a slot. `MigrationRunner` (:49) and `MigrationStatus` (:50) call
  `provider.CheckPlatformSchema(connection, dataSourceName)`. Its lines become a `PlatformSchema` problem: startup
  exits 3 and `karu migrate` exits 1, before anything is written.
- **The model** knows dialects only through these places:
  - `DatasourceRules.Shapes` (`src/Karu.Model/Rules/DatasourceRules.cs:12-16`).
  - The `platformSchema` check at :69-90, which splits sqlite from "everything else = postgresql".
  - `Karu.Model.DialectLimits`, whose runtime values come from `DataSources.Known`.
  - `SqlFileRules`, which loops over the declared dialects and reports KARU327.
- **Test sharing (S1).**
  - `tests/shared/**/*.cs` compiles into each provider test project. Each project supplies `SharedSupport/`:
    `TestDb`, the `DbFact`/`DbTheory` aliases, and `Dialect` with about 40 members over six partial files.
  - The shared files about `.sql` queries and mapped entities need features this change refuses (D16).
- **Open changes.** `add-dispatch-release` and `add-nuget-distribution` are open, and both touch `release-packaging`.
  This change only ADDS a requirement there under a new name, so it does not depend on them.

## Goals / Non-Goals

**Goals:**
- A new application without `.sql` queries or mapped entities migrates from nothing and runs on SQL Server 2019+. That
  covers records, queries, commands, approvals, audit, notifications, jobs and idempotent commands.
- Server-free goldens for DDL and SQL, and server tests that run under `KARU_TEST_SQLSERVER`.
- Every refused feature fails in `karu validate`, or in `karu migrations add` for altered tables, never later.

**Non-Goals:**
- Altered tables, `.sql` queries and `readOnlyConnectionEnv` (S3).
- Mapped entities, `karu db verify`/`import` on SQL Server, and the statement's own row count under triggers (S4).
- CI service, samples, `docs/guide/` (S5).
- Azure sign-in.
- `karu test` on SQL Server.
- Splitting long id lists.

## Decisions

### D1. Settled points, confirmed

| Source | Decision | Where |
| --- | --- | --- |
| Q1 | Microsoft's driver is allowed; one named exception line per package not under an allowed licence, and that is only `Microsoft.Data.SqlClient.SNI.runtime` | D2 |
| Q2 | SQL Server container image for development and CI only | D16, README |
| Q3 | SQL Server 2019 minimum | D12 |
| Q5 | Tables Karu creates compare exactly (BIN2). Mapped tables come in S4 | D6 |
| Q6 | Trailing-space equality accepted, documented and tested | spec, D17 |
| Q7 | Dialect name `sqlserver`; `migrations/sqlserver/`; `<Query>.sqlserver.sql` | everywhere |
| Q8 | SQLite and PostgreSQL output byte-identical | every seam has a "no change" default |
| Contradiction 2 | Direct `Microsoft.Bcl.Cryptography` 10.0.16 reference; licence needs only the SNI line | D2 |
| Contradiction 3 | Document F5 (above U+FFFF before U+E000–U+FFFF) and F6 (trailing-space ties) beside the uuid note; no code | D17 |
| Contradiction 4 | Read snapshot resets to `READ COMMITTED` before the pool; startup reads `sys.databases` | D11, D12 |
| Contradiction 5 | Negative `sp_getapplock` return code maps to `ApprovalBusyException`; the row-count dialect member is S4's | D11 |
| Contradiction 6 | One login, user and schema per test; `ClearPool` before `DROP LOGIN` | D16 |
| Prompt | Id lists over the parameter limit are refused, not split | D9 |
| Prompt | `.sql` queries, altered tables and mapped entities are refused with "comes later" | D5 |

Contradiction 1 (what the SNI terms ask beyond a notice) was the user's to settle. The prompt settles it: release.yml
copies the SNI `LICENSE.txt` into the Windows archives (D3). ADR-0047 records the terms the archives carry.

### D2. Project, packages and boundary

`src/Karu.Data.SqlServer/Karu.Data.SqlServer.csproj` mirrors the PostgreSQL csproj:
- `<PackageReference Include="Microsoft.Data.SqlClient" Version="8.0.0" PrivateAssets="compile" />`.
- `<PackageReference Include="Microsoft.Bcl.Cryptography" Version="10.0.16" PrivateAssets="compile" />`.
- `InternalsVisibleTo Karu.Data.SqlServer.Tests`.
- `EmbeddedResource migrations/sqlserver/*.sql`.
- References to `Karu.Data` and `Karu.Data.SqlKata`.

The project is wired in as follows:
- `Karu.Data.Providers.csproj` gains the project reference in group 1. That puts the driver into the CLI's and
  runtime's restore graph for the licence check and release.
- The `DataSources` code arms come in group 9.
- `ProjectBoundaryTests.Allowed` gains `new("Microsoft.Data.SqlClient", "Karu.Data.SqlServer")` and
  `new("Microsoft.Bcl.Cryptography", "Karu.Data.SqlServer")`.

The licence exception goes into `tools/licences.allow.txt`:
`exception: nuget | Microsoft.Data.SqlClient.SNI.runtime | file:LICENSE.txt | Microsoft Software License Terms for the
SQL Server driver's native Windows library (Distributable Code); the one named exception to the open-source rule,
ADR-0047`
- `RepositoryLicenceTests` goes from 11 to 12 exceptions, in file order.
- AGENTS.md "Dependencies" gains one sentence: *The one exception is Microsoft's SQL Server driver: its native Windows
  library `Microsoft.Data.SqlClient.SNI.runtime` is under Microsoft's licence terms (ADR-0047).*
- README.md line 42 changes "uses only open-source dependencies" to "uses only open-source dependencies, except the
  native Windows library of Microsoft's SQL Server driver (ADR-0047)". The README line about databases ("SQL Server
  ... being considered") stays as it is (rule 4).

### D3. SNI licence in the Windows bundles

In release.yml, the step "Add schemas, licence and readme" gains a Windows-only block:
- It locates the global packages folder with `dotnet nuget locals global-packages --list`.
- It takes `microsoft.data.sqlclient.sni.runtime/<version>/LICENSE.txt`. The version is read from
  `src/Karu.Data.SqlServer/obj/project.assets.json`, as the `Microsoft.Data.SqlClient.SNI.runtime/<v>` library key.
- It copies the file to `stage/$BUNDLE/Microsoft.Data.SqlClient.SNI.LICENSE.txt`.
- It fails when the file is missing.

Supporting changes:
- `tools/release-smoke.cs` checks the file is present for `win-*` RIDs and absent otherwise. The RID is taken from the
  bundle folder name.
- `tools/bundle-readme.txt` lists the file as "Windows bundles only".
- `ReleaseWorkflowTests` pins the step.

Rejected: copying from the publish output. Single-file publish embeds the DLL and no publish copies the licence (F1).

### D4. Data source declaration and platformSchema

- `DatasourceRules.Shapes` gains `("sqlserver", "connectionEnv", "connectionEnv: KARU_SQLSERVER_CONNECTION")`.
  `SupportedList` therefore reads `sqlite, postgresql, sqlserver`.
- These tests pin today's text and move to the new list in their groups:
  - `RuleAndBuilderTests.cs:49` (group 4).
  - `DataSourcesTests.cs:123` (group 9).
- `CheckPlatformSchema` becomes a per-dialect switch:
  - sqlite: refused.
  - postgresql: `pg_` prefix.
  - sqlserver: `sys`, `guest`, `information_schema` or a `db_` prefix, all with KARU725.
  - Pattern and 63-byte limit for both. 63 rather than SQL Server's 128 keeps one rule, and matches `AlterDiff`'s
    63-byte identifiers.
- KARU726 (mapped entities without a platform schema) stays PostgreSQL-only. Mapped entities are refused on SQL Server
  (D5).
- `DataSourceDef` and `datasources.schema.json` change only in their description text.

### D5. Refusals and size limits (KARU727, KARU728)

`Codes.cs` gains two codes; KARU727 and KARU728 are free:
- `NotYetOnDialect = "KARU727"`.
- `KeySizeAboveDialect = "KARU728"`.

| Case | Where | Message |
| --- | --- | --- |
| `kind: sql` query, sqlserver declared | `SqlFileRules` (sqlserver is skipped in the KARU327 per-dialect file loop) | `sql query '<Name>' cannot run on sqlserver data source '<ds>' yet: sql queries on SQL Server come in a later Karu release` |
| mapped entity, sqlserver declared | `StorageRules.CheckMapped` | `mapped entity '<Feature>.<Entity>' cannot run on sqlserver data source '<ds>' yet: mapped entities on SQL Server come in a later Karu release` |
| unique string, no max or max > 850 | `FieldRules.Check` | `unique string '<field>' needs max 850 or less on sqlserver (an index key holds at most 1,700 bytes)` |
| unique enum | `FieldRules.Check` | `'<field>' is a unique enum; sqlserver cannot index an nvarchar(max) column. Use a string field with max 850 or less` |
| string id with max > 450 | `KeyRules.Check` (gains a `limits` parameter, passed from `ModelRules`) | `a string id needs max 450 or less on sqlserver (a primary key holds at most 900 bytes)` |
| composite key > 900 bytes | `KeyRules.Check` | `the key of '<Entity>' needs <n> bytes; sqlserver primary keys hold at most 900` |
| altered table | `SqlServerDdlGenerator.Render(AlterTable)` throws `NotSupportedException`; `Program.cs` `migrations add` catches it around `PlanAll`, prints it, exits 1 | `sqlserver: changing an existing table ('<table>') is not supported yet; it comes in a later Karu release. No script was written.` |

`Karu.Model.DialectLimits` gains two optional members and a third static entry:
- `int? MaxIndexKeyBytes = null` and `int? MaxPrimaryKeyBytes = null`. They are optional, so `Sqlite` and `PostgreSql`
  stay as they are.
- `SqlServer = new("sqlserver", 28, 1700, 900)`.

`Karu.Data.Dialect.DialectLimits` gains the same two optional members:
- SQL Server's provider sets `new(MaxParameters: 2100, MaxDecimalPrecision: 28, MaxIndexKeyBytes: 1700,
  MaxPrimaryKeyBytes: 900)`.
- `DataSources.Known` (group 9) copies them into the model record.

KARU728 is generic over these members, so no rule names SQL Server, and a declared sqlite/postgresql-only model gets
nothing new.

The byte rule is 2 bytes per `nvarchar` character (`max`), `int` 4, integer id/reference 8, `uuid` 16. A reference
part to a string id counts the target's `max`.

**Unique enum: please review.** The plan's type table gives enums `nvarchar(max)` because enums have no `max`. SQL Server
cannot index `nvarchar(max)`, so a unique enum would fail at `CREATE INDEX`. Two alternatives were rejected:
- Sizing the column to the longest value: adding a value would then become an S3 alter that the snapshot does not
  record.
- A fixed `nvarchar(450)` for enums: it is not the plan's type.

KARU728 refuses it at load instead.

The refusal is load-time only: `karu validate`, runtime start and `migrations add` all load the model. `.sql` and
mapped entities therefore never reach SQL Server code.

### D6. Tables Karu creates

`SqlServerTypeMapper` and `SqlServerDdlGenerator` follow the plan's table (create only):

| Field | Column |
| --- | --- |
| default `id` | `bigint IDENTITY(1,1) CONSTRAINT "pk_<t>" PRIMARY KEY` |
| int id, assigned | `bigint CONSTRAINT "pk_<t>" PRIMARY KEY CONSTRAINT "ck_<t>_id" CHECK ("id" > 0)` |
| uuid id | `uniqueidentifier CONSTRAINT "pk_<t>" PRIMARY KEY`, plus `CONSTRAINT "df_<t>_id" DEFAULT NEWID()` when generated |
| string id | `nvarchar(<max>) COLLATE Latin1_General_100_BIN2 CONSTRAINT "pk_<t>" PRIMARY KEY CONSTRAINT "ck_<t>_id" CHECK (DATALENGTH("id") > 0)` |
| composite key | key columns, then `CONSTRAINT "pk_<t>" PRIMARY KEY (<cols>)` |
| reference | the target key's type, `[NOT NULL] CONSTRAINT "fk_<t>_<col>" REFERENCES "<target>" ("<key>")`, plus `ix_<t>_<col>` |
| `string`, `enum` | `nvarchar(<max>)` or `nvarchar(max)`, `COLLATE Latin1_General_100_BIN2` |
| `int`, `decimal`, `bool` | `int`, `decimal(p,s)`, `bit` |
| `date`, `datetime`, `deleted_at` | `date`, `datetimeoffset(3)` |
| unique field | `CREATE UNIQUE INDEX "ux_<t>_<c>" ON "<t>" ("<c>") WHERE "deleted_at" IS NULL;` |

Notes on the table:
- `DATALENGTH` rather than `LEN` or `<> N''`: those ignore trailing spaces, so they would refuse `' '`, which PostgreSQL
  accepts.
- Every statement ends with `;`. There is no `GO`, because create-only scripts need none.
- The sample's self-reference (`catalogue_category.parent_id`) is fine: there is no `ON DELETE CASCADE`, so there are
  no "multiple cascade paths".
- Names stay within `AlterDiff`'s 63 bytes, as on PostgreSQL. Using one limit keeps all dialects' names identical.

The rendering itself:
- `AlterTable` throws the D5 message.
- `RenderMappedCreateTable` (fixtures) throws `NotSupportedException` until S4.
- Goldens live in `tests/Karu.Data.SqlServer.Tests/golden/*.sqlserver.sql` and `Migrations/golden/0001_create_catalogue.sql`
  (rendered from `samples/backoffice` like the other two projects).

### D7. Values

`SqlServerValueConverter` mirrors `PostgreSqlValueConverter`:
- `ToDb`:
  - datetime becomes `DateTimeOffset` with offset 0 (`DbType.DateTimeOffset`).
  - date becomes `DateOnly` (`DbType.Date`).
  - uuid becomes `Guid`.
  - bool becomes `bool`.
  - It never binds a bare `DateTime`, which would go as `datetime` and lose precision (F11).
- `FromDb`:
  - `DateTimeOffset` becomes `.UtcDateTime`.
  - date comes back as `DateTime`, Kind Unspecified, in dynamic rows; it becomes a `DateOnly`.
  - `Guid` becomes lower-case text, as on PostgreSQL. `CONVERT(nvarchar(36), …)` would give upper case, so Karu never
    converts in SQL.
  - `bit` becomes `bool`.
  - decimals keep the field's scale.
- `RegisterTypeHandlers` is a no-op.

`Migrations/SqliteTypeHandlerIsolationTests` is cloned. With SQLite's process-wide handlers registered, a datetime and a
uuid key round-trip on SQL Server unchanged. If SQLite's `Guid` handler rewrites `Guid` parameters to text, the clone
shows it. In that case the converter binds uuids through a `DbParameter` with `DbType.Guid`, as the PostgreSQL
provider does for its own types. The group checks which and reports it.

### D8. Writes and errors

`SqlServerWriteBuilder` mirrors `PostgreSqlWriteBuilder`:
- Insert:
  `DECLARE @k TABLE ("<key>" <key type>); INSERT INTO "<t>" (<cols>) OUTPUT INSERTED."<key>" INTO @k VALUES (<params>); SELECT "<key>" FROM @k;`
- `DEFAULT VALUES` when there are no columns.
- Composite keys take a table variable with every key column.
- Flags are `= 1`, not `= TRUE`.
- Update and delete keep `Execute` row counts. Karu-created tables have no triggers, and S4 adds the statement-count
  member.

`SqlServerErrorMapper` reads `SqlException.Number`. The name comes from the first `'...'`-quoted token after
`constraint`/`index` in the message. Rows of the same table only, as on PostgreSQL. A test pins the parser on the
driver's real messages.

| Number | Meaning | Mapped to |
| --- | --- | --- |
| 2601 | unique index | `ux_<t>_<c>` gives the field; `pk_<t>` gives the id |
| 2627 | primary key or unique constraint | `pk_<t>` gives the id field (assigned keys) |
| 547 | message contains `FOREIGN KEY` | the reference field |
| 547 | CHECK violation | not mapped (rethrown), as on PostgreSQL |

### D9. Compiler: text match, `[` and the parameter limit

These go in `src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs` (group 3).

**Text match.** `ApplyTextMatch` gains a SQL Server arm that renders
`translate([t0].[c], 'ABC…Z', 'abc…z') LIKE @p ESCAPE '\'` with an ASCII-lowered pattern. That is PostgreSQL's form with
SQL Server's brackets. F4 checked it on BIN2 `nvarchar(max)`.

**`[` escape.**
- The resolver already escapes `\`, `%` and `_` dialect-neutrally (`LikePattern.Escape`). The SQL Server arm
  additionally replaces `[` with `\[` in the bound pattern.
- `]` needs nothing.
- `LikePattern.cs` and the resolver stay unchanged, so the SQLite and PostgreSQL goldens and the tests in
  `QueryResolverTests` do not move.
- In the SQLite project, `brand_lookup.sqlserver.sql` (and any other `.sqlserver.sql` with a text match) is
  regenerated with `KARU_UPDATE_GOLDEN=1`, and the diff is reviewed. These are SQL Server files only.

**Parameter limit.**
- `SqlKataQueryCompiler` gains an optional constructor parameter `int? maxParameters = null`. The SQL Server provider
  passes `Limits.MaxParameters`; SQLite and PostgreSQL pass nothing and are unchanged.
- `Compile(ResolvedQuery)` counts the bindings of the data and count statements. When either exceeds the limit, it
  throws `TooManyValuesException(needed, limit)`.
- The exception is new, in `src/Karu.Data/Query/TooManyValuesException.cs`, and the SqlKata project already references
  `Karu.Data`. Its message is
  `This request needs <n> values in one database statement, but SQL Server accepts at most <limit>; send fewer records or values at once.`
- This covers every unbounded id list at one place: `RecordActions.cs:59`, `RecordKeyActions.cs:79`,
  `SnapshotReader.cs:37` and any `Op.In` filter.
- Platform queries bind role lists (small) and are not guarded.
- The runtime maps the exception in `ApprovalErrors.Map` (the global error mapper at `RuntimeHost.cs:200`) to 422 with
  `FieldError(null, "tooManyValues", message)` (group 9).

**Limit value: please review.** It is 2,100 as the prompt states, and group 5 confirms on the server that a statement
binding exactly `MaxParameters` values runs. SqlClient sends statements through `sp_executesql`, and the server may
count `@stmt` and `@params` against its 2,100. If 2,100 user parameters fail, `MaxParameters` becomes the largest count
that runs (expected 2,098). The group reports the value, and the message always names the effective limit.

### D10. Connections

`SqlServerConnectionFactory`:
- Validates the connection string in the constructor. `SqlConnectionStringBuilder` throws `ArgumentException`, and
  `DataSources` already maps that to "does not hold a valid connection string".
- Opens a connection per unit of work.
- Throws `InvalidOperationException` when constructed without a connection string, so it can serve as the offline/DDL
  probe.

`SqlServerProvider : IDisposable`. `Dispose` calls `SqlConnection.ClearPool` for its connection string. Tests need
this to drop logins (F10), and `ActiveDataSource.Dispose` already disposes providers.

Unreachable servers already go through `MigrationStatus.TryOpen` (Unreachable). `SqlException` messages hold no
password. The spec scenario tests this with a wrong password.

### D11. Write gate and read snapshot

`BeginWriteTransaction(connection, timeout)` runs, inside a new transaction:

```sql
DECLARE @r int; EXEC @r = sp_getapplock @Resource = N'karu_write', @LockMode = N'Exclusive',
  @LockOwner = N'Transaction', @LockTimeout = @ms; SELECT @r;
```

- A result below 0 rolls back, disposes, and throws
  `ApprovalBusyException(new TimeoutException("sp_getapplock returned <r>"))`. The busy error's public message is
  unchanged.
- Any other exception rolls back and rethrows.

`BeginReadTransaction(connection)` returns a `SnapshotReadTransaction : DbTransaction` that wraps
`BeginTransaction(IsolationLevel.Snapshot)`:
- Commit, Rollback and Dispose delegate to the inner transaction, then run
  `SET TRANSACTION ISOLATION LEVEL READ COMMITTED` on the connection, once.
- The reset is skipped when the connection is already closed or broken.
- Rejected: resetting on every `Open()`. It costs a round trip on every unit of work instead of only after snapshot
  reads.

Platform initialization takes `sp_getapplock N'karu_platform_init'` the same way. It is `InitializationLock`, and its
return code is checked.

### D12. Database checks before use

`SqlServerProvider.CheckPlatformSchema(connection, ds)` is the existing pre-write slot. It returns the lines of the
first failing check, in this order (D13 explains the last two):
1. Version: `SERVERPROPERTY('ProductMajorVersion')` below 15 gives
   `Data source '<ds>' runs SQL Server <version>; Karu needs SQL Server 2019 or later.`
2. Snapshot: `SELECT snapshot_isolation_state_desc FROM sys.databases WHERE name = DB_NAME()` not `ON` gives
   `Data source '<ds>': the database does not allow SNAPSHOT isolation, which Karu's reads need. A db_owner can allow it with:`
   followed by `ALTER DATABASE [<db>] SET ALLOW_SNAPSHOT_ISOLATION ON;`. `<db>` is bracket-quoted with `]` doubled.
3. The "never shared" guard.
4. The "two histories" guard.

The member name stays: renaming a shared interface member is a redesign. Its doc comment gains "and other checks a
provider runs before writing". `IN_TRANSITION_TO_ON` counts as not on.

### D13. Platform tables (one version-7 script)

**Script.** `src/Karu.Data.SqlServer/migrations/sqlserver/0007_platform.sql` creates the current shape of the 16
platform tables. That shape is PostgreSQL's scripts 0001–0007 folded together: `record_key` columns, escalation
columns, `source`, the audit action list with `Escalated`.
- Every table is written `$(karu_schema).karu_<name>`.
- `SqlServerPlatformMigrationProvider.Prepare(sql)` replaces `$(karu_schema).`:
  - with `"<platformSchema>".` when the schema is set;
  - with nothing when it is not, so names resolve to the login's default schema.
- The runner checksums the text before `Prepare` (D14).
- Version numbers stay aligned: the next platform script is 0008 on every database. The runner already accepts a
  first script at version 7 (`PlatformContracts.cs:64-79`).

**Rewrites of PostgreSQL constructs:**

| PostgreSQL | SQL Server |
| --- | --- |
| `BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY` | `bigint IDENTITY(1,1) CONSTRAINT pk_<t> PRIMARY KEY` |
| `TIMESTAMPTZ(3)` | `datetimeoffset(3)` |
| `TEXT COLLATE "C"` | `nvarchar(<n>) COLLATE Latin1_General_100_BIN2` (sizes below) |
| other `TEXT` | `nvarchar(max)` (BIN2 too) |
| `rule ~ '^atLeast [1-9][0-9]*$'` | `rule LIKE 'atLeast [1-9]%' AND SUBSTRING(rule, 9, 4000) NOT LIKE '%[^0-9]%'` |
| `(a IS NULL) = (b IS NULL)` | `((a IS NULL AND b IS NULL) OR (a IS NOT NULL AND b IS NOT NULL))` |
| `(status = 'Sent') = (sent_at IS NOT NULL)` | `((status = 'Sent' AND sent_at IS NOT NULL) OR (status <> 'Sent' AND sent_at IS NULL))` |
| `length(x) > 0`, `= 64`, `<= 1000` | `DATALENGTH(x) > 0`, `= 128`, `<= 2000` (UTF-16 bytes; .NET string lengths match) |
| `WHERE status='Pending'` partial index | filtered index, same text |
| auto-named constraints | named `pk_`/`fk_`/`ck_`/`uq_<table>_<n>`/`df_` |

**Text sizes.** Indexed and unique text columns get bounded sizes. Every key fits 1,700 bytes, and 900 for the
clustered `karu_user_role` primary key:

| Column | Type |
| --- | --- |
| `subject`, every `qualified_name`, channel `name`, `job_name`, `field_name` | `nvarchar(450)` |
| `role`, `approver_role`, `escalate_role` | `nvarchar(256)` |
| `record_key` (all five tables), `target_record_key` | `nvarchar(450)` (matches `PlatformQueryCompiler`'s `CAST(... AS nvarchar(450))`) |
| `karu_command_request.command_name` | `nvarchar(128)` |
| `karu_command_request.request_key` | `nvarchar(256)` |
| `status`, `action`, `actor_kind`, `approver_kind`, `source` | `nvarchar(32)` |
| everything else | `nvarchar(max)` |

The `karu_command_request` unique key is `(entity_type_id, record_key, command_name, request_key)`:
8 + 900 + 256 + 512 = 1,676 bytes.

**Platform SQL.** `SqlServerPlatformSql : IPlatformSql`:
- `Insert`: `OUTPUT INSERTED.id INTO @k`, then `SELECT`.
- `UpsertUser`:
  `DECLARE @k TABLE (id bigint); UPDATE <user> WITH (UPDLOCK, SERIALIZABLE) SET display_name = @displayName, email = @email, last_seen_at = @now OUTPUT INSERTED.id INTO @k WHERE subject = @subject; IF NOT EXISTS (SELECT 1 FROM @k) INSERT INTO <user> (subject, display_name, email, first_seen_at, last_seen_at) OUTPUT INSERTED.id INTO @k VALUES (@subject, @displayName, @email, @now, @now); SELECT id FROM @k;`
  The key-range lock on the unique `subject` index serializes two first sign-ins. `PlatformUserStore` already runs it
  in a transaction.
- `GeneratedIdExpression` is `OUTPUT INSERTED.id`.
- Journal SQL uses `IF OBJECT_ID(N'<qualified>', N'U') IS NULL CREATE TABLE ...`.
- `BeginInitialization` creates a missing platform schema with `IF SCHEMA_ID(@s) IS NULL EXEC(N'CREATE SCHEMA "<s>"')`.
  `CREATE SCHEMA` must start a batch. `<s>` has already passed KARU725's pattern, and `"` is doubled anyway.

**Guards.** `SqlServerPlatformSchemaGuard` mirrors `PlatformSchemaGuard`:
- The current schema is `SCHEMA_NAME()`.
- The catalog query uses `IN (@n0 … @n17)` over `PlatformNames.All`.
- "Never shared" is `platformSchema == SCHEMA_NAME()`.
- The two-histories message steps are `ALTER SCHEMA "<p>" TRANSFER "<cur>"."<table>";`.

**Permissions** (documented in the README): the login owns its default schema, has `CREATE TABLE`, and has `CREATE
SCHEMA` when `platformSchema` names a missing schema.

### D14. Batches and the placeholder seam (shared code, no-change defaults)

New default interface members:
- `IMigrationSessionSql.Batches(string script) => [script]`.
- `IPlatformMigrationProvider.Prepare(string sql) => sql`.

The runners:
- `MigrationRunner.Migrate` (:75-80) and `PlatformMigrationRunner.Run` (:81) execute
  `session?.Batches(text) ?? [text]` in order, in their existing transaction.
- The platform runner executes `Prepare(script.Sql)` and keeps `Checksum(script.Sql)` over the raw text.
- On a failing batch, the runner rolls back before reporting. F9: SQL Server leaves the transaction open.
- SQLite and PostgreSQL keep the defaults, so they run the same single command as today.

`SqlServerMigrationSessionSql.Batches` scans the text once:
- It splits at a line matching `^\s*GO\s*$` (case-insensitive).
- It skips `'...'` strings (`''` escape, `N'` prefix), `"..."`/`[...]` identifiers, `--` comments and nested
  `/* */` comments.
- A line `GO <n>` outside them throws `MigrationScriptException`, which becomes a migration failure naming the script
  and the line.
- Empty batches are dropped.
- Its `BeforeScript`, `ForeignKeyCheck` and `AfterScript` are all null. Constraints are enforced immediately.

### D15. Wiring

These are in group 9.
- `DataSources.Dialects` gains `SqlServerProvider.DialectName`.
- `Probe` gains `new SqlServerProvider(null)`.
- `Select` gains a `sqlserver` case. It is a copy of the postgresql case, with `--database` refused, and constructs
  `new SqlServerProvider(cs, def.PlatformSchema)`.
- `Known` passes the new limit members.
- `RuntimeHost` needs no change: provider disposal and registration are generic.

### D16. Tests

**Project.** `tests/Karu.Data.SqlServer.Tests` copies the PostgreSQL project's shape.
- References the provider, `Karu.Scenarios` and `Karu.Model`, and `Karu.Data.Sqlite` for the isolation test.
- Has `Using Include="Xunit"`.
- Links `..\shared\**\*.cs` and `condition-cases.json` (group 8).

**Left-out shared files.** Group 8 adds a `Compile Remove` list. Each line carries a comment naming S3
(`add-sqlserver-migrations`) or S4 (`add-sqlserver-existing-databases`).
- S3: `SqlColumnCheckTests`, `SqlQueryKit`, `SqlQueryServiceTests`, `ReadOnlySessionTests`,
  `QueryParameterParityReviewTests`.
- S4: `MappedBehaviourScenarios`, `MappedGoldenSqlTests`, `MappedReadModelG5`, `MappedReadTests`,
  `MappedRecordScenariosG10`, `MappedValueTests`, `MappedWriteGoldenSqlTests`, `CompositeMappedKeyCheckTests`,
  `CompositeKey{Aggregate,Read,Write}Scenarios`, `RecordKey{Read,Write}Scenarios`. These scenario holders build
  mapped entities.
- The group compiles, then adds to the list only files that fail to compile because they depend on a removed file. It
  reports each one.
- The Dialect members only those files use (`Dialect.Sql.cs`, `Dialect.Mapped.cs`) are not written.
- The provider-specific wrappers that run the record-key and composite-key scenarios in the other two projects get no
  SQL Server counterpart yet.
- **Declared uuid, string and composite keys on managed tables** are still tested on SQL Server. Group 5 adds its own
  tests for them.

**Support files** (all in group 2):
- `SqlServerFactAttribute` and `SqlServerTheoryAttribute` skip when `KARU_TEST_SQLSERVER` is unset or empty.
- `SharedSupport/GlobalUsings.cs` maps `DbFact` and `DbTheory` to them.
- `SharedSupport/TestDb.cs` wraps `SqlServerTestLogin`, which does the following, as the admin connection from
  `KARU_TEST_SQLSERVER` (sa in development):
  - Once per process, `ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON` when it is off.
  - `CREATE LOGIN [t_<guid>] WITH PASSWORD = '<random 32 chars>Aa1!', CHECK_POLICY = OFF`.
  - `CREATE USER [t_<guid>] FOR LOGIN [t_<guid>] WITH DEFAULT_SCHEMA = [t_<guid>]`.
  - `CREATE SCHEMA [t_<guid>] AUTHORIZATION [t_<guid>]`.
  - `GRANT CREATE TABLE, CREATE VIEW, CREATE SCHEMA TO [t_<guid>]`.
  - The test connection string replaces `User ID`/`Password` with the test login's.
- `Dispose`:
  - Disposes the providers, which runs `ClearPool`.
  - Drops every foreign key, then every view and table, in each schema the user owns, then the schemas.
  - Then `DROP USER` and `DROP LOGIN`.
- A `TestDbTests` smoke test checks that `SCHEMA_NAME()` is the test schema and nothing remains.

**Without a server.** `env -u KARU_TEST_SQLSERVER dotnet test tests/Karu.Data.SqlServer.Tests` has 0 failed, the
server tests are skipped, and the goldens pass.

**Runtime.**
- `tests/Karu.Runtime.Tests/fixtures/catalogue-views/infra/datasources.yaml` gains
  `sqlserver: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION }`.
- Its `migrations/sqlserver/0001_create_catalogue.sql` is generated by the SQL Server DDL generator. The snapshot and
  the other folders stay untouched.
- `SqlServerViewApiTests` mirrors the PostgreSQL runtime test of that fixture (create, edit, filter, delete, list views).

### D17. Documentation

`src/Karu.Runtime/README.md` gains "## Run on SQL Server" after "## Run on PostgreSQL". It covers:
- the container command from `docs/karu-sqlserver.md`, with a development-only password;
- `CREATE DATABASE` and `ALLOW_SNAPSHOT_ISOLATION`;
- the permissions in D13;
- `KARU_TEST_SQLSERVER`;
- what is refused until S3/S4;
- the documented differences (Q6, F5, F6, F11 uuid order);
- the parameter limit.

`README.md` and `docs/guide/` keep "being considered".

### D18. ADR-0047

`docs/adr/0047-sql-server-provider.md`, status Proposed, also listed in `docs/adr/README.md`. It covers:
- The driver licence exception: the one SNI package; the terms it puts on the Windows archives (3.a.ii, 5) and that
  they ship unchanged in the archive.
- BIN2 collation for tables Karu creates.
- The transaction-owned application lock as the writer gate.
- SNAPSHOT reads with the pool reset.

The planner writes it with this proposal. Apply groups do not edit it.

## Risks / Trade-offs

- **The SNI terms ask more than a notice** (3.a.ii: distributors agree to protective terms and indemnify Microsoft).
  Mitigation: the user settled on shipping the terms file in the Windows archives. ADR-0047 states the obligation, so
  the decision is visible at acceptance.
- **Parity hazards, each with a test:**
  - NULL order: SQL Server sorts NULLs first like SQLite, and the shared sort tests run.
  - Case folding: the TRANSLATE scenarios.
  - Trailing spaces: the spec scenario.
  - Text order: BIN2 against SQLite, with an F5 test that asserts the documented difference rather than equality.
  - Uuid order: a test asserts it follows SQL Server's byte order.
  - Decimal precision 28.
  - `datetimeoffset` offset: always written in UTC.
- **A local container masks nothing collation-wise.** BIN2 is set per column, independent of the server's default
  collation. A test reads `sys.columns.collation_name` to confirm it.
- **Isolation leak through the pool** (F8): the "Isolation does not leak" scenario.
- **The parameter limit may be 2,098 in practice:** confirmed on the server in group 5 (D9).
- **Platform keys over 450 characters:** a composite key's canonical text can exceed `nvarchar(450)`, and the insert
  would then fail. Mitigation: KARU728 keeps composite keys at 900 bytes or less (450 characters of part text). The
  `,`/`%2C` escapes can still push the text over 450 in theory. This is listed as an open question.
- **Two dialect switches outside DataSources** read SQL Server as "not PostgreSQL": `MappedSchemaCheck.cs:48` and
  `ImportTypes`. They are unreachable while mapped entities are refused; S4 fixes them.
- **Shared runner change** (`MigrationRunner`, `PlatformMigrationRunner`): the defaults keep one command per script.
  Every SQLite and PostgreSQL migration test must stay green, and no golden changes.

## Migration Plan

Nothing changes for existing SQLite or PostgreSQL applications. To try SQL Server:
1. Add a `sqlserver` data source to a new application without `.sql` queries or mapped entities.
2. Run `karu migrations add`. It needs an application without migrations yet, or one whose folders can be regenerated
   (Q9).
3. Allow snapshot isolation.
4. Run `karu migrate`.

Rollback is removing the data source.

## Open Questions

None block the specs or the task split. These are decided above and listed for review:
1. Unique enum refused on SQL Server (D5).
2. The effective parameter limit, 2,100 or 2,098 (D9).
3. Platform `record_key` as `nvarchar(450)` (D13).
