# Karu — SQL Server plan

Dec 13, 2026 · @Karthick · follows [karu-design-plan.md](karu-design-plan.md) · prompts in
[../karu-sqlserver.md](../karu-sqlserver.md)

## Summary

Karu runs on SQLite and PostgreSQL. This plan adds SQL Server as a third database with the same features. It is a plan only: there is
no date, and the public guide keeps saying SQL Server is "being considered" until the last change merges.

[ADR-0021](../adr/0021-database-dialect-provider.md) already puts each database behind one `IDialectProvider`, so most of the work is a
new project, `src/Karu.Data.SqlServer`. The rest is a few shared places that assume two databases, and the tests. The work is **one
spike and five OpenSpec changes**, run in this order:

| Step | Change | Result |
| --- | --- | --- |
| S0 | Spike (code not merged) | SQL Server's behaviour confirmed on a real server; findings recorded in this document |
| S1 | `share-provider-tests` | Provider tests exist once and compile into each provider's test project |
| S2 | `add-sqlserver-provider` | A new application creates its tables and runs on SQL Server |
| S3 | `add-sqlserver-migrations` | `karu migrations add` for changed models; developer-written `.sql` queries |
| S4 | `add-sqlserver-existing-databases` | `karu db verify`, `karu db import` and mapped tables |
| S5 | `add-sqlserver-sample-and-ci` | Both samples, CI and the guide |

Each change is useful alone. S4 can be left out until a real database needs it.

| In scope | Out of scope |
| --- | --- |
| SQL Server 2019 and later | Earlier versions |
| New applications and existing databases, at parity with PostgreSQL | MySQL and other databases |
| SQL logins through a connection string in an environment variable | Testing or documenting Azure sign-in |
| Sharing the provider tests, which a later provider can reuse | Running `karu test` scenarios on SQL Server (they run on SQLite only, as today) |

## Where Karu stands

| Concern | Today | Where |
| --- | --- | --- |
| Query SQL | `KataDialect.SqlServer` exists and has golden files. No server has run them | `src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs`, `PlatformQueryCompiler.cs` |
| Provider parts | About 1,200 lines of C# and 124 lines of platform SQL for PostgreSQL | `src/Karu.Data.PostgreSql/` |
| Platform SQL | The shared builder writes `RETURNING id` and `ON CONFLICT ... DO UPDATE` | `src/Karu.Data/Platform/PlatformContracts.cs` |
| Migration scripts | Each script is sent as one command, by two separate runners | `src/Karu.Data/Migrations/MigrationRunner.cs`, `PlatformMigrationRunner` in `PlatformContracts.cs` |
| Parameter limit | `DialectLimits.MaxParameters` is declared and never read | `src/Karu.Data/Dialect/DialectLimits.cs` |
| Missing records | An update or delete that affects 0 rows means "not found" | `src/Karu.Data/Records/SavePipeline.cs` |
| SQL file scan | `[...]` is not special, so `[Order Details]` reads as two names | `src/Karu.Model/Sql/SqlText.cs` |
| Import and schema check | Each rule is "PostgreSQL or else SQLite" | `src/Karu.Data/Import/ImportTypes.cs`, `src/Karu.Data/Migrations/MappedSchemaCheck.cs` |
| Provider tests | Two projects of about 23,000 lines each, mostly the same text | `tests/Karu.Data.Sqlite.Tests/`, `tests/Karu.Data.PostgreSql.Tests/` |

## Decisions

Decided on 13 December 2026. The propose prompts in [../karu-sqlserver.md](../karu-sqlserver.md) point to this plan as the spec, so the
planner confirms these decisions in `design.md` and does not reopen them.

| # | Question | Decision | Change |
| --- | --- | --- | --- |
| Q1 | Driver licence. `Microsoft.Data.SqlClient` is MIT, but on .NET 10 it depends on `Microsoft.Data.SqlClient.SNI.runtime`, which has Microsoft's own licence terms | Microsoft's SQL Server driver and the packages it depends on are allowed as an exception to the open-source rule. Each package that is not under an allowed licence gets its own named line in `tools/licences.allow.txt`; there is no blanket rule for Microsoft packages | S2 |
| Q2 | Test server. The SQL Server container image is proprietary | Allowed for development and CI. Never shipped or required by users | S2, S5 |
| Q3 | Minimum version | SQL Server 2019 | all |
| Q4 | Read-only session for developer-written SQL. SQL Server has no read-only transaction | A `sqlserver` data source names a second variable, `readOnlyConnectionEnv`, whose login can only read. It is required when the model has `.sql` queries | S3 |
| Q5 | Text comparison in existing tables, which often ignore case | Mapped tables keep the database's own comparison. Karu's in-memory conditions stay exact, and the difference is documented. Tables Karu creates compare exactly | S2, S4 |
| Q6 | Trailing spaces. `'A' = 'A '` is true in SQL Server, in unique indexes too | Accepted, documented, and covered by a test | S2 |
| Q7 | Dialect name | `sqlserver`, as the golden files already use: `dialect: sqlserver`, `migrations/sqlserver/`, `<Query>.sqlserver.sql` | S2 |
| Q8 | Other databases | SQLite and PostgreSQL output stays byte-identical: goldens, sample scripts and snapshots | all |
| Q9 | Adding SQL Server to an application that already has migrations. `karu migrations add` refuses when the dialect folders do not hold the same scripts, and says to regenerate the folder | Today's rule stays, so this suits only applications without a live database. A command that fills in the missing scripts is not part of this plan | S3, S5 |

## Design

### 1. Shared tests (S1)

A third copy of 23,000 lines would be wrong twice: expensive now, and a third place to keep in step. Whole test classes move to
`tests/shared/` and are linked into each provider's project, which supplies three things:

- `TestDb`: a fresh, empty database or schema with a `Provider` and an `Open()`, disposed after the test. It wraps today's `TempDb` and
  `PgSchema`.
- `[DbFact]` and `[DbTheory]`: `global using` aliases for `[Fact]` on SQLite and `[PostgresFact]` on PostgreSQL, so skipping works as today.
- `Dialect`: the few literals that differ in shared tests, such as a column type or the suffix of a golden file.

Both projects link `tests/shared/**/*.cs` with one wildcard, so later groups do not all edit the same project files. Tests about one
database stay in its project: DDL text, value conversion, error mapping, the schema reader and the migration session. In
`tests/Karu.Runtime.Tests` the pattern already exists in `AggregateApiCases.cs`: the cases once, and a small class per database.

S1 changes no production code, and the number of tests per project does not drop.

### 2. The provider (S2)

`src/Karu.Data.SqlServer` mirrors `src/Karu.Data.PostgreSql` file by file. `SqlKataQueryCompiler`, `StorageValues`, `KeyValues` and
`SqlIdentifiers` are reused; double-quoted names work because the driver turns `QUOTED_IDENTIFIER` on.

**Types for tables Karu creates**

| Field | Column |
| --- | --- |
| default `id` | `bigint IDENTITY(1,1) PRIMARY KEY` |
| `uuid` id | `uniqueidentifier`, with `DEFAULT NEWID()` when generated |
| `string` id | `nvarchar(max length)` with the binary collation; at most 450 characters, the 900-byte limit of a clustered key |
| `string`, `enum` | `nvarchar(n)`, or `nvarchar(max)` without `max`, `COLLATE Latin1_General_100_BIN2` |
| `int`, `decimal`, `bool` | `int`, `decimal(p,s)`, `bit` |
| `date`, `datetime` | `date`, `datetimeoffset(3)` |

A unique string field needs `max` of 850 or less, because an index key holds at most 1,700 bytes. The validator reports this when a
`sqlserver` data source is declared, the way decimal precision is checked today.

**Where SQL Server differs**

| Area | Handling |
| --- | --- |
| New keys | `OUTPUT INSERTED.<key> INTO` a table variable, then select it. Plain `OUTPUT` is refused on a table with an enabled trigger |
| `contains`, `startsWith` | Fold A–Z with `TRANSLATE` on the column, as on PostgreSQL. `[` is a LIKE wildcard, so the compiler escapes it too |
| Sort order | NULLs already sort as on SQLite. `uniqueidentifier` sorts in its own byte order, so lists ordered by a uuid key differ; document it |
| Parameters | At most 2,100 per statement. Requests that bind a list of ids are split or refused with a clear message before the database sees them |
| User sign-in | Its own `UpsertUser`: an update, then an insert when no row matched, safe against two first sign-ins at once |
| Write gate | `sp_getapplock` owned by the transaction, with the timeout mapped to `ApprovalBusyException` |
| Read snapshot | `SNAPSHOT` isolation. Startup and `karu migrate` check that the database allows it and print the `ALTER DATABASE` statement when not |
| Scripts | `GO` on its own line separates batches. Both runners split on it through a new member of `IMigrationSessionSql`, whose default is "one batch" |

**Platform tables.** There is no `search_path`, so the embedded scripts cannot rely on one. They name the schema with a placeholder that
the provider fills in, and the checksum covers the text before it is filled in. One script holds the current shape of all platform tables
as version 7, so later platform scripts keep the same number on every database. PostgreSQL constructs need rewriting: the regular
expression check on `rule`, and checks that compare two conditions, such as `(a IS NULL) = (b IS NULL)`. The unique key of
`karu_command_request` has three text columns and must fit in 1,700 bytes. The guard against two platform histories compares with
`SCHEMA_NAME()`.

### 3. Changed models and developer SQL (S3)

**Altering tables.** SQL Server refuses to drop or alter a column while an index or constraint uses it, so the generator drops and
recreates them around the change. That needs predictable names, so S2's `CREATE TABLE` already names every constraint
(`pk_`, `fk_`, `ck_`, `df_`). Renames use `sp_rename`. A script that adds a column and then fills it needs a `GO` between the two. The
conversions store the same text as the other two databases.

**Developer SQL.** `readOnlyConnectionEnv` opens the session for `.sql` queries. The host guide shows how to create the login
(`db_datareader`, nothing else). At startup Karu checks that the login cannot write and refuses to start when it can. The transaction is
still rolled back. `SqlText` learns `[name]` with `]]` as the escape, only for `.sqlserver.sql` files.

### 4. Existing databases (S4)

- **Schema reader:** fixed queries over the `sys.*` views, returning the same neutral records. `rowversion` and computed columns are
  reported as generated, so import ignores them and the check refuses to map a writable field to one.
- **Types:** `tinyint`, `smallint`, `int`, `bigint`, `decimal`, `money`, `bit`, `date`, `char` and `varchar` in both widths, and
  `uniqueidentifier`. `datetime`, `datetime2` and `smalldatetime` have no time zone, so the mapping must declare the physical type, as for
  PostgreSQL's `timestamp`; they are read and written as UTC. `float` is ignored with a warning.
- **Two-way branches** in `ImportTypes`, `ModelImporter`, `MappedSchemaCheck` and `StorageRules` become a per-dialect lookup. Messages that
  say a key "needs PostgreSQL" name both databases.
- **Triggers** can add to the affected-row count. Karu reads 0 rows as "not found", so mapped writes must report the statement's own
  count, whatever a trigger does.
- **Comparison (Q5):** no collation is added to mapped columns, so their indexes stay usable.

## Change sizes

| Change | Task groups |
| --- | --- |
| S1 `share-provider-tests` | 8 |
| S2 `add-sqlserver-provider` | about 8 |
| S3 `add-sqlserver-migrations` | about 5 |
| S4 `add-sqlserver-existing-databases` | about 5 |
| S5 `add-sqlserver-sample-and-ci` | 3 |

Each propose prompt gives a target number of groups; `/openspec-propose` splits the work into waves with files and test commands.

## Risks

| Risk | Change | Mitigation |
| --- | --- | --- |
| Moving tests loses or weakens some | S1 | Compare the test lists before and after; no production code in the change |
| The driver's native library ends up in Karu's release archives, under terms Karu must pass on | S2 | S0 lists what the terms ask for; add the notice to the archive. The README's "uses only open-source dependencies" is corrected in the same change |
| The tests need isolation but there is no `search_path` | S2 | S0 compares one user and default schema per test with one database per test, and picks the faster |
| `SNAPSHOT` isolation is off in existing databases, and a host may not be allowed to change it | S2, S4 | Checked at startup with a clear message |
| Shared code changes alter SQLite or PostgreSQL output | all | Goldens, sample scripts and snapshots stay byte-identical |
| Text compares differently in the database and in memory on mapped tables | S4 | Decided in Q5; documented in the existing-databases guide |

## Verification

- Every change: the gate in [../karu-sqlserver.md](../karu-sqlserver.md), with no skipped server tests.
- After S2: a small application without `.sql` queries (the `catalogue-views` test fixture) is migrated from nothing and runs on SQL Server.
- After S3: changed models migrate with their rows kept, and a login that can write is refused for `.sql` queries.
- After S4: `karu db import` and `karu db verify` pass on a SQL Server version of the `legacy-orders` fixture.
- After S5: the backoffice sample migrates and runs on all three databases, CI runs all three with none skipped, and the guide lists SQL Server.

## Spike findings

S0 fills this section in. The statements about SQL Server above come from its documentation and general knowledge; none has been run
against a server yet. Where a finding contradicts the design, change the design here before proposing S2.

| # | Question | Finding |
| --- | --- | --- |
| F1 | Which packages does the driver bring in, with which licences, and what do the native library's terms ask of Karu's release archives | `Microsoft.Data.SqlClient` 8.0.0 restores 17 packages on net10.0, all reporting `MIT` except `Microsoft.Data.SqlClient.SNI.runtime` 8.0.0 (`file:LICENSE.txt`, Microsoft Software License Terms), the only one not on the plain list; transitive `Microsoft.Bcl.Cryptography` 10.0.15 fails the build under `TreatWarningsAsErrors` with NU1903 (GHSA-jhxf-6qff-p2jg) until it is referenced directly at 10.0.16. SNI.runtime holds only `runtimes/win-{x86,x64,arm64}/native/Microsoft.Data.SqlClient.SNI.dll`, so a self-contained publish puts `Microsoft.Data.SqlClient.SNI.dll` in win-x64 and win-arm64 and nothing of it in linux-x64, linux-arm64, osx-x64 or osx-arm64, and no publish copies its `LICENSE.txt`; what the terms ask is quoted under the table |
| F2 | Insert returning the key, on a table with and without a trigger | `DECLARE @k TABLE (id bigint); INSERT INTO t (name) OUTPUT INSERTED.id INTO @k VALUES (@n); SELECT id FROM @k;` returns the key with and without a trigger, also for a `uniqueidentifier DEFAULT NEWID()` key, while plain `OUTPUT INSERTED.id` fails with error 334 on any table with an enabled trigger (`SCOPE_IDENTITY()` also works for identity keys). Its `ExecuteNonQuery` is 1 without a trigger or with a `SET NOCOUNT ON` trigger, 4 with a trigger that writes 3 rows without it, and -1 under `SET NOCOUNT ON`; the `OUTPUT ... INTO` adds no count |
| F3 | What an update reports as affected rows when a trigger also writes | `ExecuteNonQuery` (Dapper `Execute`) adds the trigger's rows when the trigger lacks `SET NOCOUNT ON`: 9 for 2 updated rows whose trigger wrote 7, and 1 for an update that matched nothing, so "0 rows = not found" fails both ways; with `SET NOCOUNT ON` in the trigger it is 2 and 0. `UPDATE ... WHERE ...; SELECT @@ROWCOUNT;` read with `ExecuteScalar` returns the statement's own count (2, 0) in every case, with or without a leading `SET NOCOUNT ON` |
| F4 | Paging, `TRANSLATE` with LIKE, and `[` in the search text | The golden form `ORDER BY [t0].[name] DESC, [t0].[id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY` pages correctly, returns no rows past the end, accepts `FETCH NEXT 0`, and fails (102) without `ORDER BY`; `translate([t0].[c], 'A..Z', 'a..z') LIKE @p ESCAPE '\'` with an ASCII-lowered pattern folds A–Z only, works on `nvarchar(max)` and keeps the BIN2 collation. With today's `LikePattern.Escape`, `[` breaks matches (`%a[1%` finds nothing, `%[1]%` matches any `1`); escaping it as `\[` fixes every case, and `]` and double-quoted names (`QUOTED_IDENTIFIER` is on) need nothing |
| F5 | `Latin1_General_100_BIN2` order compared with SQLite, including characters above U+FFFF | BIN2 orders `nvarchar` by UTF-16 code unit, exactly like .NET `StringComparer.Ordinal`, while SQLite's BINARY orders by code point: they agree on ASCII, Latin-1, case and accents, but SQL Server puts U+10000 and above (😀, 𝔸, U+20000) before U+E000–U+FFFF (private use, ﬁ, Ａ, U+FFFD) and SQLite puts them after. Trailing spaces also tie under BIN2 (`'a'` and `'a '` fall back to the next sort key); every value, surrogate pairs included, round-trips unchanged |
| F6 | Trailing spaces in `=`, in LIKE and in a unique index | `=` ignores trailing spaces on either side (`N'A' = N'A '` is true; `WHERE v = @p` with `'A     '` finds `'A'` and `'A  '`), and a `UNIQUE` or `PRIMARY KEY` on a BIN2 `nvarchar` rejects `'A '` after `'A'` with error 2627; leading spaces and case still count. LIKE treats trailing spaces as significant (`'B'` does not match `'B '`), and stored values keep their spaces |
| F7 | `sp_getapplock` timeout, and release on rollback | `DECLARE @r int; EXEC @r = sp_getapplock @Resource = N'karu_write', @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = @ms; SELECT @r;` returns 0 (granted), 1 (granted after waiting), -1 on timeout after `@ms`, and -999 outside a transaction; it raises no error, so the provider must test the code (or add `IF @r < 0 THROW 51000, ..., 1;`), and the timed-out transaction stays open. Rollback, commit and disposing the connection with the transaction open all release it; without `@LockTimeout` the session's `LOCK_TIMEOUT` applies (-1 waits forever) |
| F8 | `SNAPSHOT` isolation: turning it on, and the error when it is off | When off, `BeginTransaction(IsolationLevel.Snapshot)` succeeds and the first statement fails with error 3952 ("Snapshot isolation transaction failed accessing database '...' because snapshot isolation is not allowed in this database. Use ALTER DATABASE to allow snapshot isolation."); `ALTER DATABASE [db] SET ALLOW_SNAPSHOT_ISOLATION ON` works for a db_owner who is not sysadmin, waits in `IN_TRANSITION_TO_ON` for open transactions (4 s here), and the check reads `SELECT snapshot_isolation_state_desc FROM sys.databases WHERE name = DB_NAME()`. When on, readers keep their view without blocking on open writers and a write to a row changed since the snapshot fails with 3960 and ends the transaction; the level survives in pooled connections, so a reopened connection runs statements outside a transaction at `SNAPSHOT` until `BeginTransaction()` or `SET TRANSACTION ISOLATION LEVEL READ COMMITTED` resets it |
| F9 | Adding and filling a column in one batch and across `GO` | `ALTER TABLE f9 ADD qty int NULL; UPDATE f9 SET qty = 0;` in one batch fails at compile time with error 207 and adds nothing, and `CREATE VIEW` must start a batch (error 111). Splitting on lines matching `^\s*GO\s*$` (any case) and running each batch as its own command in one `SqlTransaction` works for add, fill, `ALTER COLUMN ... NOT NULL`, `CREATE VIEW` and insert, and rollback removes all of it; a failing batch (8134, 207) leaves the transaction open (`XACT_STATE()` 1), so the runner must roll back itself |
| F10 | Test isolation: a user with its own default schema, or a database per test; time for each | Per round (create, connect and create a table, drop), a login plus `CREATE USER ... WITH DEFAULT_SCHEMA` plus `CREATE SCHEMA ... AUTHORIZATION` averaged 35 ms (40 ms without pooling) and `CREATE DATABASE` / `DROP DATABASE` 233 ms (208 ms), 85% of it in `CREATE DATABASE`; a user `WITHOUT LOGIN` used through `EXECUTE AS USER` on one connection took 28 ms. Each login gets its own pool, and an idle pooled connection blocks `DROP LOGIN` (15434) and `DROP DATABASE` (3702) until `SqlConnection.ClearPool`; sa ignores the default schema (`SCHEMA_NAME()` is `dbo`), so tests must connect as the per-test user |
| F11 | How `date`, `datetimeoffset` and `uniqueidentifier` come back through Dapper | `uniqueidentifier` comes back as `Guid`, and `datetimeoffset(3)` as `DateTimeOffset` with the offset it was written with (+01:00, not UTC), rounded to milliseconds (.3456789 to .346); `date` comes back as `DateTime` (Kind Unspecified) in dynamic rows, but `DateOnly` properties, `ExecuteScalar<DateOnly>` and `DateOnly` parameters (sent as `date`) work. A `DateTime` parameter is sent as `datetime` (3.33 ms steps, .3456789 stored as .347), so `datetime2` columns need `DbType.DateTime2`; `CONVERT(nvarchar(36), id)` is upper case, and `ORDER BY` a `uniqueidentifier` compares bytes 10–15 first |

Run on 15 December 2026 against SQL Server 2019 15.0.4520.7 (container `karu-sqlserver`) with Microsoft.Data.SqlClient 8.0.0,
Dapper 2.1.89 and Microsoft.Data.Sqlite 10.0.14. The programs, their SQL and their output are in `$HOME/karu-sqlserver-spike`
(README.md there lists the files); the spike was not merged.

**F1: what the terms of `Microsoft.Data.SqlClient.SNI.runtime` ask.** Its `LICENSE.txt` ("MICROSOFT SOFTWARE LICENSE TERMS,
MICROSOFT.DATA.SQLCLIENT.SNI LIBRARY") states facts that apply to every archive that contains `Microsoft.Data.SqlClient.SNI.dll`,
which after F1 means the win-x64 and win-arm64 archives only:

- 3.a: "The software is comprised of Distributable Code." 3.a.i: "You may copy and distribute the object code form of the software."
  and "You may permit distributors of your applications to copy and distribute the Distributable Code as part of those applications."
- 3.a.ii: "For any Distributable Code you distribute, you must use the Distributable Code in your applications and not as a standalone
  distribution; require distributors and external end users to agree to terms that protect it at least as much as this agreement; and
  indemnify, defend, and hold harmless Microsoft from any claims, including attorneys' fees, related to the distribution or use of your
  applications, except to the extent that any claim is based solely on the unmodified Distributable Code."
- 3.a.iii: "You may not use Microsoft's trademarks in your applications' names or in a way that suggests your applications come from or
  are endorsed by Microsoft; or modify or distribute the source code of any Distributable Code so that any part of it becomes subject to
  an Excluded License."
- 5: no reverse engineering, and do not "remove, minimize, block or modify any notices of Microsoft or its suppliers in the software".
- 4.a: if features of the software are used to collect data from users, comply with applicable law and keep a privacy policy.

**Contradictions with the Design, Decisions and Risks sections** (not rewritten; recommendations only):

1. Risks, "The driver's native library ends up in Karu's release archives": the mitigation "add the notice to the archive" covers less
   than 3.a.ii asks (distributors and end users agreeing to terms at least as protective, and an indemnity of Microsoft); on the other
   hand only the Windows archives contain the library. Recommendation: you decide, with the quoted terms, whether the Windows archives
   ship it as is, ship with an added terms file, or leave it out; the Linux and macOS archives are unaffected. Q1 ("on .NET 10 it depends
   on `Microsoft.Data.SqlClient.SNI.runtime`") is correct for 8.0.0.
2. Decision Q1 and the S2 package rule: S2 also needs a direct `Microsoft.Bcl.Cryptography` 10.0.16 reference (MIT) to build under
   `TreatWarningsAsErrors`. Recommendation: name it in the S2 prompt as part of "what it depends on"; the licence check needs only the
   SNI.runtime exception line, `exception: nuget | Microsoft.Data.SqlClient.SNI.runtime | file:LICENSE.txt | <reason>`.
3. Design 2, "Sort order": the row says only lists ordered by a uuid differ, but string order also differs from SQLite for characters
   above U+FFFF against U+E000–U+FFFF (F5), and strings that differ only in trailing spaces tie (F6). Recommendation: document both next
   to the uuid note; no code change, since in-memory comparison with `StringComparer.Ordinal` already matches SQL Server.
4. Design 2, "Read snapshot": the row does not cover the isolation level surviving in the connection pool (F8); with `SNAPSHOT` left on a
   pooled connection, a later write outside an explicit transaction runs at `SNAPSHOT`, and fails with 3952 if the setting was turned
   off. Recommendation: the provider's read transaction runs `SET TRANSACTION ISOLATION LEVEL READ COMMITTED` before the connection goes
   back to the pool, and the startup check reads `sys.databases` instead of trying a snapshot transaction.
5. Design 2, "Write gate", and Design 4, "Triggers": both work, but neither error surfaces by itself. `sp_getapplock` signals a timeout
   only through its return code (F7), and the statement's own count needs `SELECT @@ROWCOUNT` read as a scalar (F3), while
   `SavePipeline` reads `connection.Execute(...)`. Recommendation: S2 maps a negative return code to `ApprovalBusyException`, and S4 adds
   a dialect member for the affected-row count so SQLite and PostgreSQL keep their SQL byte-identical (Q8).
6. Risks, test isolation: one user and default schema per test is about six times faster than a database per test (F10).
   Recommendation: S1/S2's `TestDb` uses a login, user and schema per test, connects as that user, and calls `SqlConnection.ClearPool`
   before dropping the login.
