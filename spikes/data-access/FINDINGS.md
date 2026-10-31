# Findings: data-access spike

Spike for ADR-0003 (main), ADR-0002, ADR-0018 and ADR-0014. SQLite only. PostgreSQL is out of scope (decision 2026-10-27).
Throwaway code lives in `src/Karu.DataAccess` (about 1,000 lines) and `tests/Karu.DataAccess.Tests` (67 xUnit tests). Nothing is committed.

## Verdicts

| # | Question | Verdict |
|---|----------|---------|
| 1 | Can a platform-owned `IQueryCompiler` hide SqlKata completely, and could an own translator fit behind it? | **VALIDATED** |
| 2 | Does one definition produce correct, parameterised SQLite SQL for the full feature list? | **VALIDATED** |
| 3 | Are all values parameters, and are unknown fields and operators rejected before SQL is built? | **VALIDATED** |
| 4 | Can untyped Dapper rows be converted reliably by field type on SQLite? | **PARTIAL**: works, but only under storage conventions the platform must own (decimal and date details below) |
| 5 | Does a hand-written `.sql` file with declared parameters run through the same Dapper path? | **VALIDATED** |
| 6 | Does Dapper map a typed platform model (audit entry) cleanly on SQLite? | **PARTIAL**: only with 2 type handlers (Guid, UTC DateTime); without them it fails or silently loses `DateTimeKind` |
| 7 | Can a row-level filter hook be applied to every query without the definition knowing? | **VALIDATED** |
| 8 | Current health of SqlKata | **PARTIAL**: works on net10.0, but no release for 20+ months while commits continue; maintenance risk confirmed |

Test run: `Passed!  - Failed: 0, Passed: 67, Skipped: 0, Total: 67` (net10.0, SDK 10.0.403). Each question has its own test class; see "Test map".

## How it is built

```
QueryDefinition (YAML) + QueryRequest (user filters, sort, page, params, RequestContext)
        │
        ▼
QueryResolver            platform-owned, dialect-free. Uses the metamodel as the allow-list for every identifier;
        │                checks operators against the fixed set and user filters against userFilters; converts values
        │                to their storage form; collects LEFT JOINs for reference paths; ANDs in the row-filter hook
        ▼
ResolvedQuery            platform record: tables, aliases, columns, RCondition tree, sort, limit/offset
        │
        ▼
IQueryCompiler           SqlKataQueryCompiler (internal)  |  HandWrittenSqliteCompiler (internal, 77 lines)
        │
        ▼
CompiledQuery            data SQL + count SQL + parameter dictionary (platform types only)
        │
        ▼
SqlExecutor (Dapper)     one path for compiled SQL, .sql files and typed platform models
        │
        ▼
SqliteValueConverter     untyped DapperRow → CLR values by FieldType
```

## What worked

**Q1: the seam.** `IQueryCompiler.Compile(ResolvedQuery) → CompiledQuery` uses only platform types. SqlKata is referenced in a single internal file.
- The library references SqlKata with `PrivateAssets="compile"`. The SqlKata DLL is deployed, but consumers cannot compile against it, so a leak becomes a compiler error, not a review finding.
- `SeamTests.No_public_signature_…` reflects over every exported type and member and finds no SqlKata type. `Callers_cannot_even_compile_against_SqlKata` shows the test assembly has no reference to it.
- `HandWrittenSqliteCompiler` (77 lines, with quoting, joins, all/any/not, LIKE ESCAPE, IN, NULL, paging and count) implements the same interface. On the 3 YAML queries, with user filters and paging, it returns identical rows and totals to SqlKata. The exit path in ADR-0003 is real and cheap for one dialect.
- Validation and identifier resolution happen *before* the seam, in `QueryResolver`. A replacement compiler inherits all safety guarantees; it only renders SQL.

**Q2: compilation.** The tests cover each item on the brief's list: field list; `customer.name` through a join; a two-level path `order.customer.name`, which gives chained joins; nested `all/any/not`; all 10 operators (19 theory cases against seed data); allow-listed user filters; definition sort, user sort and a forced `id` tie-break for stable paging; `LIMIT/OFFSET`; and a separate `COUNT(*)` query. SqlKata's `AsCount()` drops ORDER BY and LIMIT as expected. The YAML loader also accepts the design plan's shorthand `where: { status: [Submitted] }` (list → `in`, scalar → `eq`) and `{ param: minTotal }` values.

**Q3: safety.** Identifiers reach SQL only from `EntityDef`, which also regex-checks table and column names at build time. Every value goes through `SqliteValueConverter.ToDb` (strict parsing by field type) and is bound as a parameter. LIMIT and OFFSET are parameters too. Negative tests:
- unknown field
- unknown field inside a reference path
- path through a non-reference field
- unknown operator (`like`); operator names are case-sensitive (`EQ`)
- a field not in the allow-list, even though it exists (`customer.email`)
- identifier injection in a filter field name and in a definition field
- sort on a field the query does not expose
- 5 wrongly typed values, including `"1 OR 1=1"` for an int and `"2026-10-05 OR 1=1"` for a date
- `contains` on a non-string field
- undeclared or missing parameter
- page size over the cap
- SQL injection in an `eq` value and a `contains` value: no rows returned, table intact, the payload appears only in the parameter bag
- LIKE wildcards in user input are escaped, so `contains "%"` matches only the row that literally contains `%`

`No_literal_value_ever_appears_in_compiled_sql` asserts that no filter literal appears in the SQL text.

**Q5: `.sql` files.** `CustomerRevenue` declares `parameters` and `columns` in YAML and points to `sql/customer_revenue.sql`. At load, the platform checks that every `@name` in the SQL is declared and every declared parameter is used (comments and string literals are stripped first). At run time it rejects missing, unknown and mistyped arguments, converts arguments with the same converter, runs them through `SqlExecutor` (Dapper), and checks that the result columns exactly match the declaration before converting by declared type.

**Q6: typed platform model.** `AuditEntry` (long, DateTime, string, enum, nullable string, Guid, bool) round-trips with `conn.Query<AuditEntry>` once 2 type handlers are registered. Without handlers, Dapper maps enum ← TEXT and bool ← INTEGER unaided.

**Q7: row-level filter hook.** `delegate Condition? RowFilter(EntityDef, RequestContext)`, registered on the engine.
- The hook's condition is ANDed at the top level, after the definition's `where` and the user filters. It goes into both the data query and the count query.
- It can add a join the definition never had: `OpenOrders` with `fields: [number, status]` gets `LEFT JOIN customers` for `customer.region`.
- User filters cannot widen it.
- It can return `null` (Manager role), which means no restriction.
- It is trusted, so it is not limited by the user-filter allow-list, but it is still validated against the metamodel (an unknown `tenantId` is rejected).

**Q8 / ADR-0014.** All packages restore and run on net10.0 with 0 build warnings. SqlKata 4.0.1 ships only a `net8.0` asset, which runs fine on net10.0.

## What didn't work, or only works with care

**Decimals on SQLite** (`ConversionTests.Decimal_storage_pitfalls_on_sqlite`, real output):
- Microsoft.Data.Sqlite binds `System.Decimal` as **TEXT**. In a TEXT column, `as_text > 50` returned **1 row; the correct answer is 3** (`'9.99' > '50'` lexicographically).
- A NUMERIC column plus a decimal parameter works, because the column's affinity converts the parameter. Against an expression, which has no affinity, it fails silently: `SUM(..) >= @x` returned **0 rows with a decimal parameter and 1 row with a double**. This breaks `HAVING` in hand-written SQL. **The converter therefore binds decimals as REAL (double).**
- NUMERIC stores `150.00` as INTEGER and `99.99` as REAL, so the same column gives Dapper `long` or `double`. The converter accepts both.
- REAL arithmetic is binary: in SQL, `0.10 + 0.20 = 0.3` is false. Integer cents are exact.
- `1234567890123456.78` came back as `1234567890123456.8` (Double). Beyond about 15–16 significant digits, REAL storage is lossy.
- Surprise: the C# cast `(decimal)double` keeps only 15 significant digits, so `12345678901234.56d` became `12345678901234.6m`. The converter now goes via `double.ToString("R")`, which round-trips exactly.

**Dates on SQLite** (`ConversionTests.Date_text_comparison_pitfalls_on_sqlite`, real output). SQLite has no date type. Microsoft.Data.Sqlite writes:

```
dt    = 2026-10-05 16:45:00.25        (DateTime, 'F' format: variable width)
dtUtc = 2026-10-05 16:45:00           (DateTimeKind.Utc is silently lost)
dto   = 2026-10-05 16:45:00+01:00     (offset kept: text order ≠ instant order)
d     = 2026-10-05                    (DateOnly)
g     = 3F2504E0-4F89-11D3-9A0C-0305E82C3301 (Guid → upper-case TEXT)
```

- `'2026-10-05T09:00:00' > '2026-10-05 23:00:00'` is **true** (a `T` separator sorts after a space).
- `datetime('2026-10-05 09:00:00') = '2026-10-05 09:00:00.000'` is **false** (SQLite's own functions drop the fraction).
- The spike's convention: Date is `yyyy-MM-dd`; DateTime is fixed-width UTC `yyyy-MM-dd HH:mm:ss.fff`, which the converter always produces for parameters. With that, text comparison equals time comparison, and the `orderedAt ge/gt` operator tests pass. Rows written by other tools in another format would compare wrongly.

**Dapper and the typed model, without type handlers** (first test run, real output):
- `Error parsing column 7 (CorrelationId=… - String) ---- Invalid cast from 'System.String' to 'System.Guid'`.
- With only a Guid handler: `At` parses but has `Kind = Unspecified`. `Assert.Equal(at, e.At)` still passed, because `DateTime` equality ignores Kind; only an explicit Kind assertion caught it.
- Registering a `TypeHandler<DateTime>` fixes this (Dapper 2.1.89 honours it on read). Type handlers are process-global static state, so the platform must register them once at startup and never per test.

**Semantics that SQL and the browser will disagree on** (`SemanticsTests`):
- `ne` and `not` exclude NULL rows (SQL three-valued logic): `note ne 'rush'` returns 2 rows. A JavaScript evaluation (`null !== 'rush'`) would return 7. ADR-0002 promises the same conditions in SQL and in the browser, so the grammar must define null semantics.
- SQLite `LIKE` is case-insensitive for ASCII only: `contains "acme"` matches "Acme GmbH", but `startsWith "ålesund"` does not match "Ålesund AS". The spike passes `caseSensitive: true` to SqlKata to stop it wrapping columns in `LOWER(...)`, which would defeat indexes and also lower-cases only ASCII on SQLite.

## Surprises

- SqlKata's NuGet package `SqlKata` contains an assembly named **`SqlKata.Core.dll`**, not `SqlKata.dll`.
- **SqlKata health** (GitHub API and NuGet, checked 2026-10-27):
  - Latest release is v4.0.1, published 2025-02-01. There has been no release since, more than 20 months.
  - The repo is active and not archived: 32 commits since v4.0.1 (2025-09: 10, 2026-04: 3, 2026-10: 18). The last commit, 2026-10-20, merges PR #787 "Refactor compiler".
  - About 133 open issues and 46 open PRs; 3.4k stars; MIT.
  - Issue #773 asks to bring back netstandard2.0. Nothing is reported for net9/net10.
  - Reading: the code is alive, but there is no release cadence. An unreleased compiler refactor makes the next release a regression risk.
- SqlKata rendered `like` in lower case, with `ESCAPE '\'` when given `escapeCharacter`. `WhereLike` passes our pre-escaped pattern through unchanged.
- SqlKata binds `Limit` as `Int32` and `Offset` as `Int64`. This is harmless.
- `PrivateAssets="compile"` is a cheap and strong way to enforce "no SqlKata type leaks": the compiler rejects any leak.
- YamlDotNet's untyped deserialisation returns every scalar as a string. Typing by metamodel field type is therefore necessary, not optional, and the strict converter handles it.
- Writing the own SQLite translator took less effort than expected (77 lines). The hard parts (validation, joins, value conversion, LIKE escaping) all sit in the platform-owned resolver anyway.

## Compiled SQL and bound parameters (real output from `compiled-sql.txt`)

SqlKata 4.0.1 `SqliteCompiler` output, pasted verbatim. The SQL is one line except for joins; the parameter type shows how Microsoft.Data.Sqlite stores the value.

### 1. OpenOrders (the design plan's shorthand `where: { status: [Submitted] }`)
```sql
SELECT "t0"."number" AS "number", "j_customer"."name" AS "customer_name", "t0"."status" AS "status", "t0"."total" AS "total" FROM "orders" AS "t0" 
LEFT JOIN "customers" AS "j_customer" ON "t0"."customer_id" = "j_customer"."id" WHERE "t0"."status" IN (@p0) ORDER BY "t0"."number", "t0"."id"
  -- params: @p0='Submitted' (TEXT)
SELECT COUNT(*) AS "count" FROM "orders" AS "t0" 
LEFT JOIN "customers" AS "j_customer" ON "t0"."customer_id" = "j_customer"."id" WHERE "t0"."status" IN (@p0)
  -- params: @p0='Submitted' (TEXT)
```

### 2. OrderReview: all/any/not + declared param + user filter `priority le 2` + page 2 of size 2 + count
```sql
SELECT "t0"."id" AS "id", "t0"."number" AS "number", "t0"."customer_id" AS "customer", "j_customer"."name" AS "customer_name", "j_customer"."vip" AS "customer_vip", "t0"."status" AS "status", "t0"."total" AS "total", "t0"."ordered_at" AS "orderedAt", "t0"."delivery_date" AS "deliveryDate", "t0"."priority" AS "priority", "t0"."note" AS "note" FROM "orders" AS "t0" 
LEFT JOIN "customers" AS "j_customer" ON "t0"."customer_id" = "j_customer"."id" WHERE (("t0"."status" IN (@p0, @p1) AND ("t0"."total" >= @p2 OR "j_customer"."name" like @p3 ESCAPE '\') AND NOT ("t0"."number" like @p4 ESCAPE '\')) AND "t0"."priority" <= @p5) ORDER BY "t0"."total" DESC, "t0"."id" LIMIT @p6 OFFSET @p7
  -- params: @p0='Submitted' (TEXT), @p1='Approved' (TEXT), @p2=100 (REAL), @p3='O'%' (TEXT), @p4='%TEST%' (TEXT), @p5=2 (INTEGER), @p6=2 (Int32), @p7=2 (INTEGER)
SELECT COUNT(*) AS "count" FROM "orders" AS "t0" 
LEFT JOIN "customers" AS "j_customer" ON "t0"."customer_id" = "j_customer"."id" WHERE (("t0"."status" IN (@p0, @p1) AND ("t0"."total" >= @p2 OR "j_customer"."name" like @p3 ESCAPE '\') AND NOT ("t0"."number" like @p4 ESCAPE '\')) AND "t0"."priority" <= @p5)
  -- params: @p0='Submitted' (TEXT), @p1='Approved' (TEXT), @p2=100 (REAL), @p3='O'%' (TEXT), @p4='%TEST%' (TEXT), @p5=2 (INTEGER)
```

### 3. LinesWithCustomer: two-level path OrderLine → Order → Customer, user filters
```sql
SELECT "t0"."id" AS "id", "j_order"."number" AS "order_number", "j_order_customer"."name" AS "order_customer_name", "j_product"."name" AS "product_name", "j_product"."active" AS "product_active", "j_product"."launched_on" AS "product_launchedOn", "t0"."quantity" AS "quantity", "t0"."unit_price" AS "unitPrice" FROM "order_lines" AS "t0" 
LEFT JOIN "orders" AS "j_order" ON "t0"."order_id" = "j_order"."id"
LEFT JOIN "customers" AS "j_order_customer" ON "j_order"."customer_id" = "j_order_customer"."id"
LEFT JOIN "products" AS "j_product" ON "t0"."product_id" = "j_product"."id" WHERE ("j_order_customer"."name" = @p0 AND "j_product"."active" = @p1) ORDER BY "t0"."id"
  -- params: @p0='Ålesund AS' (TEXT), @p1=1 (INTEGER)
```

### 4. Row-level filter hook (region = US) on a definition with no join
```sql
SELECT "t0"."number" AS "number", "t0"."status" AS "status" FROM "orders" AS "t0" 
LEFT JOIN "customers" AS "j_customer" ON "t0"."customer_id" = "j_customer"."id" WHERE ("t0"."status" IN (@p0) AND "j_customer"."region" = @p1) ORDER BY "t0"."number", "t0"."id"
  -- params: @p0='Submitted' (TEXT), @p1='US' (TEXT)
```

### 5. Injection attempt: the payload is data, not SQL
```sql
... WHERE (("t0"."status" IN (@p0, @p1) AND ("t0"."total" >= @p2 OR "j_customer"."name" like @p3 ESCAPE '\') AND NOT ("t0"."number" like @p4 ESCAPE '\')) AND "t0"."number" = @p5 AND "j_customer"."name" like @p6 ESCAPE '\') ORDER BY "t0"."total" DESC, "t0"."id"
  -- params: @p0='Submitted' (TEXT), @p1='Approved' (TEXT), @p2=100 (REAL), @p3='O'%' (TEXT), @p4='%TEST%' (TEXT), @p5='x'; DROP TABLE orders; --' (TEXT), @p6='%' OR 1=1 --%' (TEXT)
```
Result: 0 rows; `SELECT COUNT(*) FROM orders` is still 8.

### 6. CustomerRevenue (.sql file, same Dapper path)
```sql
SELECT c.id AS customerId, c.name AS name, SUM(o.total) AS revenue, COUNT(*) AS orderCount,
       MAX(o.ordered_at) AS lastOrderAt, MAX(c.vip) AS vip
FROM orders o JOIN customers c ON c.id = o.customer_id
WHERE o.ordered_at >= @since AND o.status <> 'Draft'
GROUP BY c.id, c.name
HAVING SUM(o.total) >= @minRevenue
ORDER BY revenue DESC, c.id
  -- params: @since='2026-10-01 00:00:00.000' (TEXT), @minRevenue=140 (REAL)
```
Rows (asserted): customer 3 = 1200, 1 = 650, 2 = 380.50, 4 = 145.09 (decimal), orderCount as int, vip as bool, lastOrderAt as UTC DateTime.

## ADR impact

**ADR-0003 (SqlKata + Dapper behind a query-compiler interface): KEEP, amend.** The decision holds and every part of it was demonstrated. Amend so the evidence and the newly found obligations are recorded:
- Consequences, replace the risk bullet with: *"Bad, because SqlKata's latest release is v4.0.1 (2025-02-01); the repository is active (commits through October 2026, an unreleased compiler refactor) but has no release cadence, about 130 open issues and only a net8.0 build. The Phase 0 spike showed an own SQLite translator behind the same interface is about 80 lines, so the exit is cheap for one dialect."*
- Add to Decision Outcome: *"The query-compiler interface takes a validated, dialect-free resolved query (identifiers resolved from the metamodel, values already converted to storage form) and returns SQL plus a parameter dictionary. No SqlKata type crosses it; the library references SqlKata with `PrivateAssets="compile"`. Validation, joins for reference paths, LIKE escaping and the row-level filter happen before the interface, so a replacement compiler inherits them."*
- Add to Consequences: *"Bad, because the platform owns per-dialect storage conventions. On SQLite: decimals bind as REAL (System.Decimal binds as TEXT and breaks comparisons with expressions), date-times are stored as fixed-width UTC text `yyyy-MM-dd HH:mm:ss.fff`, dates as `yyyy-MM-dd`, booleans as 0/1, and Dapper needs Guid and UTC DateTime type handlers registered once at startup."*
- More Information, replace "Phase 0 spike: SqlKata and Dapper on SQLite and PostgreSQL behind the interface" with: *"Phase 0 spike (SQLite only; PostgreSQL out of MVP scope per decision 2026-10-27): spikes/data-access/FINDINGS.md."*
- Open point for the decision-maker: money precision. REAL is exact enough for ≤15 significant digits but does inexact arithmetic in SQL (`SUM`). If exact SQL aggregation of money matters, store decimals as scaled INTEGER (scale per field in the metamodel). That changes hand-written `.sql` files and should be decided in Phase 1, before the first migration script.

**ADR-0002 (structured conditions): KEEP, amend.** The grammar (field, operator, value; all, any, not; 10 operators) compiled to SQL without a gap, including the plan's shorthand. But "runs in SQL and in the browser" is only true once semantics are pinned down. Proposed addition to Decision Outcome:
*"The operator set is fixed: eq, ne, lt, le, gt, ge, in, contains, startsWith, isNull. Operator names are case-sensitive. Values are typed by the field's metamodel type; `null` is not a valid value (use isNull). Comparisons with a missing value are false, so `ne` and `not` never match null fields, in SQL and in the browser alike. `contains` and `startsWith` are case-insensitive for ASCII letters only, and wildcards in values are literal. A list value is shorthand for `in`, a scalar for `eq`."*
Add to Consequences: *"Bad, because the browser evaluator must reproduce SQL's null and case rules; shared test cases must cover both."*

**ADR-0018 (row-level filter hook): KEEP, amend wording.** The hook works as designed and needed no change to the query engine's shape. Proposed addition: *"The row-level filter hook is a C# delegate `(entity, request context) → condition or none`, expressed in the ADR-0002 grammar. The engine ANDs it at the top level of every query and its count, after the definition and user filters, so neither can widen it. It may use any field of the entity, including reference paths (the engine adds the joins), but is validated against the metamodel. It applies to compiled queries only; developer-written `.sql` queries are not filtered and must be reviewed or restricted by permission."*
That last sentence is a new consequence found here: a `.sql` file bypasses the hook. Decide in Phase 1 whether `.sql` queries are allowed on filtered entities.

**ADR-0014 (.NET 10 LTS): KEEP, no change.** SDK 10.0.403 with net10.0 builds with 0 warnings and runs all 67 tests. SqlKata ships only a net8.0 asset, which is forward-compatible. Optional note for More Information: *"Phase 0 data-access spike: SqlKata 4.0.1 (net8.0 asset), Dapper 2.1.89, Microsoft.Data.Sqlite 10.0.14 and YamlDotNet 18.1.0 run on net10.0."*

## Packages and licences (verified from nuspec on nuget.org, 2026-10-27)

| Package | Version | Licence | Paid tier? | Notes |
|---|---|---|---|---|
| SqlKata | 4.0.1 | MIT | No | assembly `SqlKata.Core`; `net8.0` asset only; published 2025-02-01 |
| Dapper | 2.1.89 | Apache-2.0 | No | has a `net10.0` asset. "Dapper Plus" is a separate commercial ZZZ Projects product, not used |
| Microsoft.Data.Sqlite | 10.0.14 | MIT | No | latest stable 10.x; pulls Microsoft.Data.Sqlite.Core 10.0.14 (MIT) |
| SQLitePCLRaw.* (transitive) | 2.1.13 | Apache-2.0 | No | bundle_e_sqlite3, core, provider, lib |
| YamlDotNet | 18.1.0 | MIT | No | |
| xunit | 2.9.3 | Apache-2.0 | No | |
| xunit.runner.visualstudio | 3.1.5 | Apache-2.0 | No | |
| Microsoft.NET.Test.Sdk | 18.11.0 | MIT | No | pulls Microsoft.CodeCoverage (MIT) |

No FluentAssertions; plain xUnit `Assert` only.

## Test map

| Question | Test class (count) |
|---|---|
| Q1 seam, own translator | `SeamTests` (6, including 3 SqlKata-vs-own result comparisons) |
| Q2 compilation | `CompilationTests` (22, including 19 operator cases) |
| Q3 safety, negatives | `SafetyTests` (20) |
| Q4 conversion, storage | `ConversionTests` (6) |
| Q5 .sql files | `SqlFileTests` (5) |
| Q6 typed model | `AuditTests` (1) |
| Q7 row-level filter hook | `RowFilterTests` (4) |
| ADR-0002 semantics | `SemanticsTests` (3) |
| Q8 / ADR-0014 | `SeamTests.Runs_on_net10_with_the_pinned_packages` |

## How to reproduce

Environment: WSL Linux, .NET SDK 10.0.403 (`~/.dotnet`), target `net10.0`. No database server needed: in-memory SQLite, with a fresh database per test built from `sql/schema.sqlite.sql` and `sql/seed.sqlite.sql`.

```bash
cd spikes/data-access
export PATH=$HOME/.dotnet:$PATH
dotnet test                                            # → Passed! - Failed: 0, Passed: 67, Skipped: 0, Total: 67
dotnet test --logger "console;verbosity=detailed"      # also prints the compiled SQL and probe output
cat tests/Karu.DataAccess.Tests/bin/Debug/net10.0/compiled-sql.txt   # SQL + params pasted above (appended per run)
```

Layout:
- `src/Karu.DataAccess/`: metamodel (`PilotModel`), condition AST, `QueryResolver`, `IQueryCompiler` with 2 implementations, `SqliteValueConverter`, `QueryEngine` (row filters, Dapper execution), `SqlFileQueries`, `YamlQueryLoader`, `AuditStore` and Dapper type handlers.
- `tests/Karu.DataAccess.Tests/model/orders.queries.yaml`: query definitions.
- `tests/Karu.DataAccess.Tests/sql/`: hand-written schema, seed data and `customer_revenue.sql`.

Out of scope and not built, as the brief says: migration generation and runners, the real YAML loader and validator, HTTP, write commands, PostgreSQL.

## Time box

Well inside the 3-hour box. The work started at 23:47 CET, and FINDINGS.md was written after the last green run.
