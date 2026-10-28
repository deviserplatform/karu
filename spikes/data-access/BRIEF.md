# Spike: data-access

## Goal

Prove that YAML-declared queries can be compiled by SqlKata and executed by Dapper on
SQLite, behind a platform-owned query-compiler interface, with untyped entity rows
converted by metamodel field type.

PostgreSQL is out of scope for the MVP and for this spike (decision 2026-10-27). Keep the
dialect behind the interface, but build and test SQLite only.

## ADRs tested

- ADR-0003 SqlKata compiles SQL, Dapper executes it, behind a query-compiler interface (primary)
- ADR-0002 Structured conditions: the `where` grammar (field, operator, value; all, any, not) must compile to SQL
- ADR-0018 Row-level filter hook: the query engine must accept an injected filter
- ADR-0014 .NET 10: all packages must work on net10.0

## Questions to answer

1. Can an interface we own (e.g. `IQueryCompiler`) hide SqlKata completely, so no SqlKata type
   leaks into callers? Would an own translator fit behind it later?
2. Does one query definition produce correct, parameterised SQLite SQL, covering:
   field list, a reference field reached through a join (Order.customer.name),
   nested all/any/not conditions, the fixed operator set (eq, ne, lt, le, gt, ge, in, contains,
   startsWith, isNull), user filters limited to an allow-list, sort, paging and a total count?
3. Are all values bound as parameters, and are unknown fields or operators rejected before SQL
   is built (identifier allow-list from the metamodel)?
4. Can untyped Dapper rows be converted reliably by field type on SQLite: decimal,
   int, bool, string, date/datetime, enum, reference id? Note especially how SQLite stores
   decimal and dates.
5. Does a hand-written `.sql` file with declared parameters run through the same Dapper path?
6. Does Dapper map a typed platform model (an audit entry) cleanly on SQLite?
7. Can a row-level filter hook (a C# delegate that adds a condition) be applied to every query
   without the query definition knowing?
8. Current health of SqlKata: latest version, last commit, open issues, net10.0 compatibility.

## Scope

In: a console app or xUnit project; a hard-coded metamodel for the pilot slice
(Catalogue.Product, Customers.Customer, Orders.Order, Orders.OrderLine); query definitions as
small YAML or C# literals; create-table SQL written by hand for SQLite; seed data.

Out: migration generation and runners (ADR-0006), the YAML loader/validator, HTTP endpoints,
write commands.

## Setup and allowed dependencies

AGENTS.md forbids new packages unless the task says so. This brief allows, inside this spike
only: SqlKata, Dapper, Microsoft.Data.Sqlite, YamlDotNet (if YAML literals are used),
xunit + test SDK. Verify each licence is open source with no paid tier before use; record it.
Do not use FluentAssertions v8+ (commercial licence).

## Done means

- `dotnet test` in spikes/data-access runs green against SQLite (file or in-memory).
- Tests cover each question above with recognisable assertions; the compiled SQL and bound
  parameters for at least three queries are printed and pasted into FINDINGS.md.
- At least one negative test each: unknown field, unknown operator, injection attempt in a
  filter value.
- FINDINGS.md written (format below).

## Time box

3 hours of wall-clock work. At the box, stop building and write FINDINGS.md with what exists.

## Rules

- Work only inside spikes/data-access/. Add a local .gitignore for bin/ and obj/.
- Never edit openspec/, docs/ or anything outside this folder. Do not commit.
- Throwaway code: hard-code freely, no frameworks beyond the list above.

## FINDINGS.md format

Verdict (VALIDATED / PARTIAL / INVALIDATED) per question; What worked; What didn't;
Surprises; ADR impact (for each ADR above: keep, amend or supersede, with the reason and
proposed wording); How to reproduce (exact commands, versions of SDK and packages).
