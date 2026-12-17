# Proposal

## Why

Karu runs on SQLite and PostgreSQL. Step S2 of the SQL Server plan
([docs/design/karu-sqlserver-plan.md](../../../docs/design/karu-sqlserver-plan.md), "Design 2", decisions Q1–Q3 and
Q5–Q8, and the spike findings F1–F11) adds SQL Server as a third database. After this change, a new application with no
`.sql` queries and no mapped entities can create its tables and run on SQL Server 2019 or later. Altered tables and
`.sql` queries come in S3 (`add-sqlserver-migrations`), and mapped entities in S4 (`add-sqlserver-existing-databases`).

## What Changes

**Provider and packages**
- **New project `src/Karu.Data.SqlServer`.** It mirrors `src/Karu.Data.PostgreSql` file by file, and its dialect name
  is `sqlserver`. It reuses `SqlKataQueryCompiler` (`KataDialect.SqlServer`), `StorageValues`, `KeyValues` and
  `SqlIdentifiers`.
- **New packages, named by this task.** The project references:
  - `Microsoft.Data.SqlClient` 8.0.0 and the packages it depends on.
  - `Microsoft.Bcl.Cryptography` 10.0.16 directly. Without that direct reference, NU1903 fails the build under
    `TreatWarningsAsErrors` (F1).
  - Both references use `PrivateAssets="compile"`, so only `Karu.Data.SqlServer` may reference them directly. The
    boundary test gains both rules.
- **Licence exception.**
  - `tools/licences.allow.txt` gains one line:
    `exception: nuget | Microsoft.Data.SqlClient.SNI.runtime | file:LICENSE.txt | <reason>`.
  - No other Microsoft package gets an exception. The other 16 packages the driver restores report MIT.
  - `AGENTS.md` and `README.md` name this exception in one sentence. README's "uses only open-source dependencies"
    is corrected accordingly.
  - The SQL Server section of `README.md` and `docs/guide/` still says SQL Server is "being considered". That stays
    until S5.

**Release and model**
- **Release bundles.** `release.yml` copies the SNI package's `LICENSE.txt` into the win-x64 and win-arm64 bundles, as
  `Microsoft.Data.SqlClient.SNI.LICENSE.txt`. Those are the only bundles that contain the native library (F1). The
  bundle smoke test checks the file is there on Windows and absent elsewhere.
- **Model (infrastructure only).** `infra/datasources.yaml` accepts `dialect: sqlserver` with `connectionEnv` and an
  optional `platformSchema`.
  - The supported-dialect list in errors becomes `sqlite, postgresql, sqlserver`.
  - On `sqlserver`, the `platformSchema` names `sys`, `guest`, `information_schema` and any `db_` prefix are refused
    with KARU725.
- **Load-time size limits (new KARU728).** These apply when a `sqlserver` data source is declared:
  - A unique `string` field needs `max` of 850 or less.
  - A `string` id needs `max` of 450 or less.
  - A composite key must fit 900 bytes.
  - A unique `enum` field is refused (please review, design D5).
  - Decimal precision is limited to 28, as on PostgreSQL (KARU703).
- **Features that come later are refused (new KARU727, and one CLI message).**
  - `karu validate` refuses `.sql` queries and mapped entities when a `sqlserver` data source is declared. The
    message says they come in a later Karu release.
  - KARU327 (missing `.sqlserver.sql` file) is not reported in their place.
  - `karu migrations add` refuses a model change that alters an existing table when `sqlserver` is declared. It
    writes no script for any dialect.

**Tables, queries and writes**
- **Tables Karu creates.** Types follow the plan's table:
  - Ids: `bigint IDENTITY(1,1)`, `uniqueidentifier` with `NEWID()`, or a binary-collated `nvarchar(n)`.
  - Strings and enums: `nvarchar(n|max) COLLATE Latin1_General_100_BIN2`.
  - Other types: `int`, `decimal(p,s)`, `bit`, `date` and `datetimeoffset(3)`.
  - Every constraint is named (`pk_`, `fk_`, `ck_`, `df_`), so S3 can drop it. Unique fields get a filtered
    `ux_<table>_<column>` index `WHERE "deleted_at" IS NULL`.
- **Inserts.** A new key comes back through `OUTPUT INSERTED.<key> INTO` a table variable, then a `SELECT` (F2).
- **Text matching.**
  - `contains` and `startsWith` fold A–Z with `TRANSLATE` on the column, as on PostgreSQL.
  - `[` in the search text is escaped as `\[` on SQL Server only (F4).
  - These change only the `.sqlserver.sql` golden files.
- **Parameter limit.** A statement that would bind more ids or values than SQL Server accepts is refused before the
  database sees it. The API answers 422 `tooManyValues` with a message that names the limit. The list is not split.
- **Write gate.** `sp_getapplock` is owned by the transaction. Its negative return code maps to the existing
  `ApprovalBusyException`, which answers 503 `approvalBusy` (F7, contradiction 5).
- **Read snapshot.** Reads use `SNAPSHOT` isolation, and the provider sets `READ COMMITTED` again before the connection
  goes back to the pool (F8, contradiction 4).
- **Startup and `karu migrate` checks.** These read `sys.databases` and stop before writing anything (startup exits 3,
  `karu migrate` exits 1):
  - A database without `ALLOW_SNAPSHOT_ISOLATION` is refused, and the message prints the `ALTER DATABASE` statement.
  - A server older than SQL Server 2019 is refused.

**Platform, scripts and sign-in**
- **Platform tables.**
  - One embedded script, `0007_platform.sql`, holds the current shape of every platform table as platform version 7.
  - The script names the schema with the placeholder `$(karu_schema).`, which the provider fills in. The checksum
    covers the text before that.
  - PostgreSQL-only checks are rewritten.
  - The `karu_command_request` unique key fits 1,700 bytes.
  - The guard against two platform histories compares with `SCHEMA_NAME()`.
- **Scripts split on `GO`.** A line holding only `GO`, outside strings and comments, separates batches. Both migration
  runners run the batches in one transaction, through a new `IMigrationSessionSql` member whose default is "one batch".
  SQLite and PostgreSQL keep running each script as one command.
- **User sign-in.** SQL Server has its own `UpsertUser`: an update, then an insert when no row matched, under
  `UPDLOCK, SERIALIZABLE`. Two first sign-ins at once create one user.

**Documented differences, tests and ADR**
- **Documented differences** (Q5, Q6, contradiction 3), in `src/Karu.Runtime/README.md`:
  - Trailing spaces are ignored by `=` and by unique indexes, and one test pins this (F6).
  - Characters above U+FFFF sort before U+E000–U+FFFF (F5).
  - Lists ordered by a uuid key follow SQL Server's byte order (F11).
- **Tests.**
  - New `tests/Karu.Data.SqlServer.Tests` links `tests/shared/` and adds its own `SharedSupport/` (`TestDb`,
    `DbFact`/`DbTheory`, `Dialect`), as the PostgreSQL project does.
  - Server tests run when `KARU_TEST_SQLSERVER` is set and are reported as skipped otherwise. Each test runs as its
    own login, user and schema (F10, contradiction 6).
  - Shared tests of `.sql` queries and mapped entities are left out of this project by a named list until S3 and S4.
  - A runtime test runs the `catalogue-views` fixture on SQL Server.
- **ADR-0047** "SQL Server provider: driver licence exception, binary collation and application lock", status
  Proposed.
- **Unchanged.** SQLite and PostgreSQL output stays byte-identical (Q8): goldens, sample scripts, snapshots and stored
  values. The `catalogue-views` test fixture gains a `sqlserver` data source and `migrations/sqlserver/`. Its other
  files stay as they are.

Precondition, not met: the SQL Server prompts doc asks that `add-dispatch-release` and `add-nuget-distribution` be
archived first. Both are still open, and both modify `release-packaging`. This change only ADDS a requirement there,
under a new name, so the deltas do not collide.

## Capabilities

### New Capabilities
- `sqlserver-dialect`: how the SQL Server provider stores, creates, queries, matches text, writes, locks, reads
  snapshots, creates platform tables, splits scripts, signs users in, refuses features that come later, and how it is
  tested against a real server.

### Modified Capabilities
- `model-loading`:
  - "Datasource declaration" accepts `dialect: sqlserver` and lists three dialects.
  - "Dialect limits checked at load" adds SQL Server's decimal limit.
  - A new requirement adds the SQL Server key and index size limits (KARU728).
- `platform-schema`: "Platform schema setting" accepts `platformSchema` on `sqlserver`, with its own reserved names.
- `postgresql-dialect`: "Shared behaviour tests on every provider" names SQL Server and `KARU_TEST_SQLSERVER`. It also
  allows a named list of left-out tests for features a database does not support yet.
- `licence-check`: a new requirement for the single SQL Server driver exception.
- `release-packaging`: a new requirement for the SNI licence file in the Windows bundles.

## Impact

- **Relies on:** ADR-0002, 0003, 0006, 0021, 0029, 0032, 0043, 0045 and 0046. **New ADR:** 0047.
- **Models touched:** infrastructure only (`infra/datasources.yaml`). The application and UI models are unchanged.
- **Code:**
  - New: `src/Karu.Data.SqlServer/`, `tests/Karu.Data.SqlServer.Tests/`.
  - `src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs`.
  - `src/Karu.Data/Dialect/Contracts.cs`, `src/Karu.Data/Migrations/MigrationRunner.cs` and
    `src/Karu.Data/Platform/PlatformContracts.cs` (batch and placeholder seams with "no change" defaults).
  - `src/Karu.Data/Dialect/DialectLimits.cs`.
  - `src/Karu.Data.Providers/`, `src/Karu.Cli/Program.cs`, `src/Karu.Runtime/ApprovalErrors.cs`.
  - In `src/Karu.Model`: `DialectLimits.cs`, `Diagnostics/Codes.cs`, and `Rules/{Datasource,Field,Key,SqlFile,Storage,Model}Rules.cs`.
  - `schemas/datasources.schema.json` (description text only).
- **Tests:** `tests/Karu.Data.Sqlite.Tests` (ProjectBoundaryTests, the `.sqlserver.sql` goldens),
  `tests/Karu.Model.Tests`, `tests/Karu.Data.Providers.Tests`, `tests/Karu.Tools.Tests`, `tests/Karu.Runtime.Tests`
  (the `catalogue-views` fixture).
- **CI and release:** `.github/workflows/release.yml`, `tools/release-smoke.cs`, `tools/bundle-readme.txt`.
  `ci.yml` is unchanged; S5 adds the SQL Server service.
- **Docs:** `AGENTS.md`, `README.md` (the licence sentence only), and `src/Karu.Runtime/README.md` (a new
  "Run on SQL Server" section).
