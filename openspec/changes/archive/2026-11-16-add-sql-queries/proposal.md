# Proposal: add-sql-queries

## Why

Queries today are fixed: `params` and `sql` are schema errors, and a `{ param }` value is KARU323. Reports that
group, count or join beyond reference paths, and lists narrowed by a value the user types, cannot be built without
changing `src/`. ADR-0003 and ADR-0021 already decide that developers may point a query at a `.sql` file per dialect,
and pilot-model question 7 (developer SQL and the row filter) is the last open point before Phase 4's gate: "a `.sql`
report with a parameter runs on SQLite and PostgreSQL". Phase 4 stage 4.4 builds both.

## What Changes

- **Query parameters (application model).** A query MAY declare `params:`, a map from a camelCase name to
  `{ type: string | int | decimal | bool | date | datetime }` or `{ ref: <Entity> }`, each with optional
  `required: true`. A YAML query uses them in `where` as `{ param: <name> }` (ADR-0002 already reserves the form). Load
  checks (new KARU325): the name is declared, its type fits the field and the operator, a `ref` parameter compares a
  reference field of the same entity with `eq` or `ne`, a parameter is not used in an `in` list, and every declared
  parameter is used. Enum fields take no parameter yet. Conditions outside queries (views, field conditions,
  `availableWhen`, approval `when`, row filters) still refuse `{ param }` with KARU323.
- **Parameters at run time.** `GET /api/query/{feature}/{Query}` and `GET /api/list/{feature}/{Page}` accept
  `p.<name>=<value>` in the data API's text forms. Values are bound as SQL parameters, never written into SQL text. A
  missing required parameter answers 422 `paramRequired`, a value that does not parse 422 `paramInvalid`, an
  undeclared name 400 `unknownParam`, a repeated one 400 `paramRepeated`. An optional parameter left out removes the
  comparisons that use it, as if they were not written, so the query reads as it did before the parameter existed.
- **Developer SQL queries (application model).** A query MAY instead declare `sql: <File>` with `columns`
  (name to a type, or `{ type: decimal, scale }`), `reads: [<Entity>, ...]`, optional `params`, `unfiltered: true` and
  `maxRows` (default 1000, at most 10000). The SQL lives in `<File>.<dialect>.sql` next to the feature file
  (ADR-0021), one file per dialect that `infra/datasources.yaml` declares. Parameters appear in the SQL as `@name`
  and are bound by Dapper (ADR-0003). Each result value is converted by its declared column type. A sql query has no
  `from`, `select`, `where` or `orderBy`, and no paging, sorting, user filters or views: the order is in the SQL.
  Results stop at `maxRows`, and the response says `truncated: true` when rows were left out.
- **Settles pilot-model question 7.** A sql query runs in a read-only database session on both dialects (SQLite:
  read-only connection with `query_only`; PostgreSQL: a `READ ONLY` transaction). It needs an explicit permission
  entry `<Query>: [<roles>]` (deny by default; a missing entry is a load error, KARU823), and it must say
  `unfiltered: true` when it reads an entity that has a `rowFilter` (KARU822), because developer SQL is never
  filtered. Developers add `deleted_at IS NULL` themselves; ADR-0022 and the runtime README say so.
- **Load checks on the `.sql` files (KARU326, KARU327).** Keyword shape (sql keywords only with `sql`, YAML keywords
  only without it); a missing file for a declared dialect; more than one statement; a statement that does not start
  with `select` or `with`; a `@name` that is not declared or a declared parameter the file does not use; a table of an
  entity missing from `reads`, or a platform `karu_` table. File errors are reported at the `.sql` file and line.
- **Startup check (KARU713).** After the migration check, the runtime prepares the active dialect's file of every sql
  query in a read-only session without running it and compares the result column names with `columns`; a mismatch
  (or a statement the database cannot prepare) stops startup with exit 2, naming the YAML file and line and the `.sql`
  file, with a hint when names differ only in case (PostgreSQL folds unquoted aliases).
- **UI (UI model, metadata, renderer).** No new UI keyword. A list page's grid MAY name a sql query: it becomes a
  read-only report page (metadata template `report`) with the declared columns, no record links, no create or record
  actions, no user filters and no views; it is shown only to callers whose roles the query's permission lists. Every
  list or report page whose query has parameters carries `params` in the metadata, and the renderer shows a small
  parameter form above the grid. `karu ui` prints both.
- **Jobs.** A job contract may not list a sql query or a query with a required parameter (KARU710), because job
  queries take no parameters yet.
- **Sample.** `AllProducts` gains an optional `maxPrice` parameter (the Products list shows a Max price field);
  a new sql report `BrandSummary` (products and average price per brand at or above a required `minPrice`) with
  `BrandSummary.sqlite.sql` and `BrandSummary.postgresql.sql`, `reads: [Product, Brand]`, `unfiltered: true` and the
  permission `[Manager]`, shown on the page `BrandSummaryReport` at the end of the Catalogue navigation.
- Not included: enum parameters, list parameters for `in`, parameters on navigation items or views, a `parameters`
  keyword in UI files, parameters for job queries, data providers, sorting or paging of sql results, column types
  checked at startup (names only), a separate database role for developer SQL, and SQL Server files.
- No new package.

## Capabilities

### New Capabilities

- `sql-queries`: developer-written SQL queries: declaration, per-dialect files and their load checks, permission,
  row filters and soft delete, the read-only session, parameter binding, column conversion, the row cap, the startup
  column check and the endpoint answers.

### Modified Capabilities

- `named-queries`: `params` and `sql` become legal query keys; `{ param }` values in a query's `where`; parameters on
  the query and list endpoints, omitted optional parameters, and the same results on every provider.
- `model-loading`: a feature folder may hold the `.sql` files of its sql queries.
- `access-control`: a permission entry may name a sql query; such queries are denied by default and checked on the API.
- `data-api`: the list page endpoint answers for report pages as the sql-queries capability says.
- `ui-overrides`: a grid may name a sql query; its columns are the query's `columns`, without user filters or views.
- `ui-metadata`: `params` on list and report pages, report page content and visibility, the sample's navigation with
  the report, and reports in `karu ui`.
- `web-renderer`: the parameter form, the report template, and the report on the real runtime.
- `metamodel`: query parameters and sql queries in the metamodel.
- `scheduled-jobs`: job contracts may list only queries a job can run without parameters.

## Impact

Relies on ADR-0002 (`{ param }` values in conditions), ADR-0003 (Dapper runs developer `.sql` files, values bound as
parameters), ADR-0018 (developer SQL is not row-filtered; settled: `unfiltered: true` plus an explicit permission),
ADR-0021 (`<Query>.<dialect>.sql`, the validator fails when the active dialect's file is missing) and ADR-0022 (sql
queries add the soft-delete condition themselves); pilot-model question 7.

Models touched: the application model (`params`, `sql`, `columns`, `reads`, `unfiltered`, `maxRows`, permission entries
for sql queries) and the UI model (grids on sql queries, `params` and report pages in metadata, the renderer). No
infrastructure-model keyword; the load check reads the dialects `infra/datasources.yaml` declares, as KARU703 already
does.

Affected code: `schemas/app.schema.json`; `src/Karu.Metamodel` (parameter and sql query types, access);
`src/Karu.Model` (loader, builder, query, sql and access rules, an SQL text scanner, codes); `src/Karu.Data` (parameter
resolution, the sql query service, the startup column check, dialect contracts); `src/Karu.Data.Sqlite`,
`src/Karu.Data.PostgreSql` (read-only sessions, parameter types); `src/Karu.Runtime` (endpoints, startup check);
`src/Karu.Ui` (metadata); `web/` (parameter form, report template, e2e); `samples/backoffice`; docs (ADR-0018, 0021,
0022, runtime README, pilot-model README).
