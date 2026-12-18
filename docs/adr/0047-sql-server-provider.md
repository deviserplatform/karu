---
status: proposed
date: 2026-12-16
decision-makers: Karthick
---

# SQL Server provider: driver licence exception, binary collation and application lock

## Context and Problem Statement

Karu runs on SQLite and PostgreSQL behind `IDialectProvider` (ADR-0021). SQL Server comes third. The plan is
`docs/design/karu-sqlserver-plan.md`, decisions Q1–Q9, and the spike findings F1–F11 come from SQL Server 2019 with
`Microsoft.Data.SqlClient` 8.0.0. Three choices in that plan reach beyond one provider's code:
- a dependency outside the open-source rule in AGENTS.md;
- how tables Karu creates compare text;
- how the approval writer gate and read snapshots work on a database that has neither PostgreSQL's advisory locks nor
  its read-only transactions.

## Decision Drivers

* Only open-source dependencies, unless the exception is named and as narrow as possible (AGENTS.md)
* SQLite and PostgreSQL output stays byte-identical (Q8)
* Text compares and sorts the same on every database for the tables Karu creates (ADR-0002)
* The writer gate and read snapshot keep their current semantics (ADR-0032, approvals)
* Nothing a test or host relies on may leak through a pooled connection

## Considered Options

* **Driver:**
  - `Microsoft.Data.SqlClient` with one named exception for its Windows native library;
  - the archived `System.Data.SqlClient`;
  - a community TDS driver.
* **Collation:**
  - `Latin1_General_100_BIN2` per column;
  - the database's default collation;
  - a case-insensitive collation plus the ADR-0002 folding.
* **Writer gate:**
  - `sp_getapplock` owned by the transaction;
  - a lock row in a platform table;
  - `SERIALIZABLE` transactions.
* **Read snapshot:**
  - `SNAPSHOT` isolation;
  - `READ COMMITTED SNAPSHOT` for the whole database;
  - `SERIALIZABLE`.

## Decision Outcome

**Driver.** Chosen: `Microsoft.Data.SqlClient` 8.0.0, plus a direct `Microsoft.Bcl.Cryptography` 10.0.16 reference.
Without that reference, the build fails NU1903 under warnings-as-errors (F1). The details:
- Of the 17 packages restored on net10.0, only `Microsoft.Data.SqlClient.SNI.runtime` is not under an allowed licence.
  It reports `file:LICENSE.txt`, the Microsoft Software License Terms for the SNI library.
- It is the one named exception in `tools/licences.allow.txt`. No rule covers Microsoft packages as a group.
- The package holds only `runtimes/win-*/native/Microsoft.Data.SqlClient.SNI.dll`, so only the win-x64 and win-arm64
  release bundles contain it.
- Those bundles ship its `LICENSE.txt` unchanged, as `Microsoft.Data.SqlClient.SNI.LICENSE.txt`.

The terms apply to anyone who redistributes those bundles:
- 3.a.ii: the library is distributed only as part of an application, distributors and end users must agree to terms at
  least as protective, and Microsoft is indemnified.
- 3.a.iii: no use of Microsoft's trademarks.
- 5: no reverse engineering, and no removal of notices.

Accepting this ADR accepts those terms for the Windows bundles. The Linux and macOS bundles do not contain the
library.

**Collation.** Every text column Karu creates on SQL Server is `nvarchar` with `COLLATE Latin1_General_100_BIN2`:
- It compares and sorts by UTF-16 code unit, like .NET `StringComparer.Ordinal` (F5). ADR-0002's ASCII-only folding
  for `contains`/`startsWith` is done with `TRANSLATE`, as on PostgreSQL.
- The database's default collation is not used, because it varies by install and usually ignores case.
- Two differences are accepted and documented:
  - `=` and unique indexes ignore trailing spaces (Q6, F6).
  - Characters above U+FFFF sort before U+E000–U+FFFF, where SQLite sorts them after (F5).
- Mapped tables in existing databases are out of scope here (S4, Q5).

**Writer gate.** The gate is `sp_getapplock @Resource = N'karu_write', @LockMode = N'Exclusive', @LockOwner =
N'Transaction', @LockTimeout = <gate timeout>`.
- It needs no table, and SQL Server releases it at commit, at rollback and when the connection closes (F7).
- It raises no error on timeout, so the provider tests its return code. A negative code rolls back and becomes the
  existing `ApprovalBusyException` (503 `approvalBusy`).
- Platform initialization uses a second resource, `karu_platform_init`, the same way.

**Read snapshot.** Reads use `SNAPSHOT` isolation, which does not wait for open writers (F8).
- The database must allow it. Startup and `karu migrate` read `sys.databases` and refuse with the
  `ALTER DATABASE ... SET ALLOW_SNAPSHOT_ISOLATION ON` statement when it is not allowed.
- The isolation level survives in pooled connections, so the provider sets `READ COMMITTED` again when a read
  transaction ends.
- `READ COMMITTED SNAPSHOT` was rejected: it changes every other session of a database Karu may share with other
  applications.

### Consequences

* Good, because SQL Server runs without changing SQLite or PostgreSQL output, and the exception is one package wide
* Good, because Karu-created tables compare text exactly, as on the other databases
* Good, because the writer gate needs no schema object and cannot outlive its transaction
* Bad, because the Windows bundles carry proprietary terms with an indemnity, which redistributors must accept
* Bad, because databases must allow snapshot isolation, a setting a host may control
* Neutral, because trailing-space equality and the order of characters above U+FFFF differ from SQLite, and are
  documented

### Confirmation

The change `add-sqlserver-provider` implements this decision:
* the licence check passing with the single SNI exception line, and the release smoke test checking the terms file
  in Windows bundles only;
* server tests for BIN2 collation (`sys.columns`), trailing spaces, the writer gate timeout and its release on
  rollback, a snapshot read that does not block, and no isolation leak on a pooled connection;
* `karu migrate` refusing a database without snapshot isolation.

## More Information

* Amended 2026-12-17 with change add-sqlserver-migrations: sql queries on SQL Server run as a second login named by readOnlyConnectionEnv, checked at startup to hold no write permission, in a transaction that is rolled back (plan Q4).
