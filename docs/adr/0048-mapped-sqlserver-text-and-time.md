---
status: proposed
date: 2026-12-18
decision-makers: Karthick
---

# Mapped SQL Server tables: the database's own text comparison, and UTC for date-time types without a time zone

## Context and Problem Statement

ADR-0042 lets Karu map existing tables, and ADR-0047 gives tables Karu creates on SQL Server the binary collation
`Latin1_General_100_BIN2`, so their text compares like SQLite's and PostgreSQL's (ADR-0002). Change
`add-sqlserver-existing-databases` (S4 of `docs/design/karu-sqlserver-plan.md`) maps tables Karu did not create. Two
properties of such tables are the database's choice, not Karu's:
- **Collation.** Existing SQL Server databases often use a case-insensitive collation, such as
  `SQL_Latin1_General_CP1_CI_AS`, and their indexes are built on it.
- **Time zone.** `datetime`, `datetime2` and `smalldatetime` hold no time zone. Karu's `datetime` is an instant in UTC.

Plan decision Q5 and spike findings F6 and F11 settle the direction. This ADR records it.

## Decision Drivers

* An index on a mapped column must stay usable. A `COLLATE` on the column in a predicate turns a seek into a scan.
* Karu never alters a mapped table (ADR-0042).
* SQLite and PostgreSQL output stays byte-identical (plan Q8).
* A stored instant must read back as the same instant, with no shift by the server's or the client's time zone.
* The same rules as PostgreSQL's `timestamp without time zone`, so a mapping reads the same on both servers.

## Considered Options

* **Text comparison on mapped columns:**
  - the database's own collation; Karu adds nothing;
  - `COLLATE Latin1_General_100_BIN2` on every mapped text column in every predicate and `ORDER BY`;
  - refuse mapped text columns whose collation is not binary.
* **Date-time types without a time zone:**
  - UTC wall-clock time, with the physical type declared in the storage file;
  - the server's local time;
  - map them as read-only.

## Decision Outcome

**Text comparison.** Chosen option: "the database's own collation". Karu adds no `COLLATE` to a mapped column, in
compiled queries or in the DDL it writes for mapped test tables. On a mapped SQL Server column, these follow the column's
collation:
- equality;
- `in`;
- ordering;
- unique pre-checks;
- key lookups.

Conditions Karu evaluates in memory (ADR-0002, ADR-0034) compare exactly. `contains` and `startsWith` still fold A–Z
with `TRANSLATE` (ADR-0047). Under a case-insensitive collation they also fold non-ASCII letters, and under an
accent-insensitive one they ignore accents. Trailing spaces never count in SQL Server equality (F6), whatever the
collation. With a binary collation, the results equal PostgreSQL's `COLLATE "C"`, except for the ADR-0047 exceptions
(trailing spaces, and characters above U+FFFF in a sort).

**Where the database and memory can differ** on a mapped SQL Server column with a case- or accent-insensitive collation:
1. A list filter `eq`, `ne` or `in` matches values that differ only in case or accents. The same condition evaluated in
   memory does not match them. Examples are a state-machine guard, a command's `when`, a row filter checked on a single
   write, and a scenario expectation.
2. A unique pre-check refuses a value that differs only in case. An in-memory duplicate check would accept it.
3. Reading a key by `na-east` returns the row stored as `NA-EAST`. The response carries the stored key.
4. Sort order is the collation's linguistic order, not byte order.
5. `'A'` and `'A '` are equal in every collation, and so are two keys that differ only in trailing spaces.

The fix for a table that needs exact comparison is the database's own: a binary collation on the column. Karu does not
check the collation. The runtime README lists these cases.

**Date-time types without a time zone.** Chosen option: "UTC wall-clock time, declared". A datetime field, or a
timestamp soft-delete column, mapped to a `datetime`, `datetime2` or `smalldatetime` column must declare that type in
a storage file with `dialect: sqlserver`, as `type: timestamp` is required on PostgreSQL. The mapped schema check
reports an error when the declaration is missing. Karu writes the UTC time without an offset and binds it as the
column's own type (`DbType.DateTime2` for `datetime2`, F11), so no precision is lost before the column's own rounding.
It reads the value back as UTC. `datetimeoffset` needs no declaration. `timestamp` on SQL Server is `rowversion`, so a
storage file with `dialect: sqlserver` never uses it for a date-time.

### Consequences

* Good, because indexes on mapped columns stay usable and Karu never changes a legacy schema.
* Good, because a mapping reads the same on PostgreSQL and SQL Server: the physical type is declared, and the value is UTC.
* Bad, because a list and an in-memory check can disagree on a case-insensitive column. The disagreement is documented, not
  detected.
* Bad, because rows written by other applications in local time are read as UTC. A database that stores local time
  needs a view or a conversion outside Karu.
* Bad, because a storage file has one `dialect`. A sample that maps the same tables on PostgreSQL and on SQL Server needs
  a second form of its storage file for SQL Server, as the legacy-orders tests do.

### Confirmation

* The SQL Server mapped golden SQL files contain no `COLLATE`.
* Tests on a case-insensitive fixture column pin points 1–3 and 5 above.
* Round-trip tests on `datetime2(3)`, `datetime` and `smalldatetime` columns, and on a timestamp soft delete, pin
  UTC.
* The mapped schema check refuses an undeclared `datetime2` column.

## More Information

* Plan: `docs/design/karu-sqlserver-plan.md`, Q5, Design 4, F6 and F11.
* Change: `openspec/changes/add-sqlserver-existing-databases` (design D4, D5 and D9).
* Related ADRs:
  - ADR-0002 (ASCII-only case folding);
  - ADR-0042 (storage mapping);
  - ADR-0044 (import);
  - ADR-0047 (SQL Server provider).
