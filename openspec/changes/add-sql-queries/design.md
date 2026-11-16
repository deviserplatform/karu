# Design: add-sql-queries

## Context

See proposal.md for the why. What exists today:

- **Queries.** `schemas/app.schema.json` `queries` allows `from`, `select`, `where`, `orderBy` (required `from`,
  `select`, `additionalProperties: false`), so `params` and `sql` are KARU201 (fixture
  `tests/Karu.Model.Tests/fixtures/query-params`, asserted in `ReferenceAndQueryTests` with "Allowed keys: from,
  select, where, orderBy"). The ADR-0002 condition definitions already accept `{ param: name }` as a value
  (`definitions/param`, copied verbatim into `ui.schema.json`, pinned by `SchemaDefinitionsTests`).
  `QueryRules.ReadCondition` refuses every `{ param }` with KARU323 (`QueryParamNotSupported`) and a caller-given text
  (`QueryParamText` default, "conditions take no parameters" in `CommandRules`, `ViewParamText` in `UiRules`); approval
  `when` uses the default text. Fixture `query-param-value` expects KARU323 at 15:45.
- **Metamodel.** `QueryDef(Name, Feature, From, Select, Where, OrderBy)` in `src/Karu.Metamodel/QueryDef.cs`;
  `CondCompare(Path, Op, Value)` with typed literal values; `FeatureDef.Queries`, `AppModel.Queries`/`FindQuery`.
  `MetamodelBuilder.BuildQuery` reads `from`/`select` unconditionally; `BuildFeatureUi` defaults grid columns from the
  query's `Select`, and `Views` reads the query's `From`. `Access` decides entities and commands only.
- **Query engine.** `QueryResolver.NamedQuery(model, query, ListRequest, values, rowFilter)` resolves `where`, the view
  and user filters into `RAll([live, All(...), rowFilter])`, converting values with `IValueConverter.ToDb`; `UserFilters`
  compares a reference field's FK column with an id for `eq`. `ListRequest(Page, Size, Sort, Dir)` with `Filters`,
  `AllowedFilters`, `View`. `RecordService.Query` runs it through `IQueryCompiler` and `RecordReader`.
- **API.** `ApiEndpoints`: `/api/query/{feature}/{query}` and `/api/list/{feature}/{page}` look up the YAML query, check
  read on its source entity (403), then answer 400 for any `QueryError`. Errors are `{ errors: [{ field, code,
  message }] }`.
- **Dialects.** `IDialectProvider` (`Connections.Open()`, `Values`, `BeginReadTransaction`, ...). SQLite: new
  connection per unit of work, `ForeignKeys=true`, `Pooling=false`; decimals stored as REAL, dates and date-times as
  fixed-width text, bools as 0/1, Dapper type handlers for `DateTime`/`Guid`. PostgreSQL: one `NpgsqlDataSource`,
  native `numeric`, `date`, `timestamptz`, `boolean`; datetimes bound as `DateTimeOffset`, dates as `DateOnly`;
  unquoted aliases fold to lower case; text columns are `COLLATE "C"`.
- **Loader.** `ModelLoader` reads `<name>.app.yaml` and `<name>.ui.yaml` in a feature folder and warns KARU604 for any
  other file. `Diagnostic(File, Line, Col, ...)` can point into any file.
- **Startup.** `RuntimeHost.Build`: model and extensions (exit 2), data source selection, identity and connector
  settings (exit 2), `MigrationStatus.Check` (exit 3), platform initialization (exit 3), then services and endpoints.
- **UI.** `EffectiveUi.QueryList` builds a list page from a YAML query (entity, create action, detail page, filters,
  views, record actions); `Visible` treats a page without `entity` as always visible. `UiPage` has no `params`. The
  renderer's `list-template.ts` builds `HttpParams` (view, sort, page, size, `f`); templates are picked by name in
  `registry.ts`, unknown names fall back to `UnknownTemplate`.
- **Jobs.** `JobRules` accepts any query name in a job contract; `PlatformJobContext.Query` runs it with a
  `ListRequest` of page and size only.
- **Codes.** Free: KARU325-329, KARU411+, KARU713+, KARU822+.

## Goals / Non-Goals

**Goals:** typed query parameters end to end (YAML, engine, API, metadata, form); developer SQL that cannot write,
cannot silently skip a row filter, cannot be read without an explicit role, and cannot drift from its declared columns
unnoticed; the same results on SQLite and PostgreSQL; the sample report as the Phase 4 gate.

**Non-Goals:** enum and list parameters; parameters on views, navigation items or job queries; a `parameters` key in
UI files (the form shows every parameter of the query); sorting, paging, filtering or counting sql results; checking
column types at startup; SQL parsing beyond the lexical checks of D7; a separate database login for developer SQL;
SQL Server.

## Decisions

### D1. Choices made for this change (please review)

The prompt settled pilot question 7 and the overall shape. These details were left open; each is decided here with
the alternatives rejected:

1. **An optional parameter left out removes its comparisons** (named-queries "Omitted optional parameters"): the
   comparison is dropped from its `all`/`any`, empty `all`/`any`/`not` nodes are dropped in turn, an empty `where` means
   none. Rejected: comparing with NULL (always false under ADR-0002, which makes optional parameters useless) and a
   required `default` (more YAML, still no "show all"). Consequence: the sample's `AllProducts` compiles to today's SQL
   when `maxPrice` is absent, so no golden file changes.
2. **Parameter types** are `string`, `int`, `decimal`, `bool`, `date`, `datetime` and `ref`. Enum fields take no
   parameter (KARU325 suggests a view or user filter); a parameter is never the list of `in`. Rejected: `type: enum`
   with `values` (a second place for enum values) and list parameters (repeated `p.` values) until a real case.
3. **Wire form** `p.<name>=<value>` on `/api/query` and `/api/list`, in the data API's text forms; an empty value is
   absent. Errors: 400 `unknownParam`, 400 `paramRepeated` (request shape, checked first, returned alone), then 422
   `paramRequired` and `paramInvalid` (all of them at once). Every error's `field` is the request key `p.<name>`.
   Rejected: bare names (collide with `page`, `size`, `sort`, `dir`, `view`, `f`) and a JSON body on GET.
4. **SQL files for every declared dialect are checked at load** (KARU327), not only the active one at startup:
   `karu validate` has no active data source, and a missing PostgreSQL file would otherwise surface only in
   production. The startup check (KARU713) covers the active dialect's columns. Rejected: startup-only checks.
5. **Lexical checks instead of a SQL parser** (D7): one statement, first word `select`/`with`, `@name` usage, and
   entity tables named in the text against `reads`. The read-only session is the real guard against writes; the table
   check makes `reads` (and so `unfiltered`) honest without parsing SQL. Platform `karu_` tables are refused. Rejected:
   trusting `reads` as a bare declaration (a report could read Product, skip `unfiltered` and bypass the review point
   of question 7), and a SQL parser package (AGENTS.md).
6. **A model without roles may not declare sql queries** (KARU823). Access checks off would make developer SQL open to
   anyone; requiring roles keeps "deny by default" true for every sql query. Rejected: allowing them with checks off.
7. **Response shape** of a sql query: `{ items, truncated }`, rows keyed by column name in `columns` order, no `id`,
   no `_actions`, no `total`/`page`/`size`. `page`, `size`, `sort`, `dir`, `f` and `view` are 400 `notSupported`.
   `maxRows` default 1000, 1 to 10000; the service reads `maxRows + 1` rows to set `truncated`, without rewriting the
   SQL. Rejected: wrapping the SQL in `SELECT * FROM (...) LIMIT` (changes the developer's statement, and ORDER BY in a
   subquery is not guaranteed to survive).
8. **Report pages** use metadata template `report` (a new renderer template); YAML pages keep `list`. No new UI
   keyword: a page is a report because its grid names a sql query. Rejected: `template: report` in UI files (a
   keyword this change does not need) and a `report: true` flag on list pages (every list feature would need a guard).
9. **Startup column check**: names compared as a set with exact spelling (order free), prepared with
   `CommandBehavior.SchemaOnly` and every parameter bound as a typed NULL, inside the read-only session; failure is
   exit 2 (a model error found against the database). Column types are not compared: SQLite has no declared result
   types. Rejected: executing the query at startup.
10. **`reads` feeds KARU905 only**, not the feature-cycle check KARU906: a query has no code that another feature calls.
11. **Jobs** may list YAML queries with optional parameters only (run without them); sql queries and queries with a
    required parameter are KARU710 until the job SDK takes parameters.
12. **Sample** (D14): `AllProducts` gets the optional `maxPrice`; the report `BrandSummary` reads Product and Brand.
    Prices in tests avoid half-cent averages (D16).

### D2. Schema (group 1)

`schemas/app.schema.json`, `queries.additionalProperties`:

- Remove `required: [from, select]` (KARU326 checks the shape in C#, D8; NJsonSchema `if/then` messages would not
  read well). Keep `additionalProperties: false`, so the allowed-keys list becomes: from, select, where, orderBy,
  params, sql, columns, reads, unfiltered, maxRows.
- `params`: object, `propertyNames` pattern `^[a-z][A-Za-z0-9]*$`, values `#/definitions/queryParam`:
  `{ type: enum [string, int, decimal, bool, date, datetime], ref: <name pattern of from>, required: boolean }`,
  `additionalProperties: false`, `minProperties: 1`. Exactly-one-of `type`/`ref` is KARU325 (D6).
- `sql`: string, pattern `^[A-Z][A-Za-z0-9]*$`.
- `columns`: object, `minProperties: 1`, `propertyNames` camelCase, values `#/definitions/sqlColumn`: type
  `["string", "object"]` with `enum`-like `pattern` `^(string|int|decimal|bool|date|datetime)$` for strings and, for
  objects, `{ type: { enum: [decimal] }, scale: { type: integer, minimum: 0, maximum: 10 } }`, `required: [type]`,
  `additionalProperties: false` (the "name or small object" form, no oneOf).
- `reads`: array, `minItems: 1`, `uniqueItems`, items with the `from` pattern.
- `unfiltered`: `{ const: true }` (writing `false` is meaningless; the message says "use true or leave it out").
- `maxRows`: integer, `minimum: 1`, `maximum: 10000`.
- New definitions live in `app.schema.json` only (`SchemaKeywordTests` pins the file set). Nothing is added to
  `ui.schema.json`.

### D3. Metamodel (group 1)

- `QueryParamDef(string Name, FieldDef Field, bool Required)` (new `src/Karu.Metamodel/QueryParamDef.cs`): `Field` is
  a synthetic field carrying the type (and `Target` for `ref`), column `Naming` of the name, label
  `<feature>.queries.<Query>.params.<name>` with text `Naming.LabelText(name)` ("Max price").
- `ParamRef(string Name)` (in `ConditionDef.cs`): a `CondCompare.Value` that names a parameter. Code-built conditions
  never contain one unless a test builds it.
- `QueryDef` gains `Params` (init, default empty) and `FindParam(name)`; the constructor is unchanged.
- `SqlColumnDef(string Name, FieldDef Field)` and `SqlQueryDef(string Name, string Feature, string File,
  IReadOnlyList<QueryParamDef> Params, IReadOnlyList<SqlColumnDef> Columns, IReadOnlyList<string> Reads,
  bool Unfiltered, int MaxRows, IReadOnlyList<string> Roles, IReadOnlyDictionary<string, SqlFileDef> Files)` with
  `SqlFileDef(string Path, string Text)` (path relative to the model root) in new `src/Karu.Metamodel/SqlQueryDef.cs`;
  `DefaultMaxRows = 1000`, `MaxMaxRows = 10000`, `DefaultScale = 2`; `QualifiedName`, `Label` (text
  `Naming.LabelText(Name)`, key `<feature>.queries.<Query>`). The constructor refuses an empty `Columns`, `Reads` or
  `Files`, a `MaxRows` out of range and a column field of type Ref, Enum, Value or Id.
- `FeatureDef.SqlQueries` (init, default empty); `AppModel.SqlQueries` and `FindSqlQuery(feature, name)`.
- `Access.Allows(AppModel, SqlQueryDef, Caller)`: `!model.AccessChecks || caller.IsUnrestricted ||
  caller.HasAnyRole(query.Roles)` (models with roles are the only ones that can declare sql queries, D1.6).
- The layer boundary test stays: the new types hold no UI or infrastructure type. Dialect names are plain strings
  (as `DialectLimits` already are).

### D4. Diagnostics (group 1 adds every constant with its doc comment)

| Code | Name | Meaning |
| --- | --- | --- |
| KARU323 | QueryParamNotSupported | doc changed: `{ param }` where conditions take no parameters (views, field conditions, `availableWhen`, approval `when`) |
| KARU325 | QueryParam | parameter declaration and use in a YAML query's `where` (D6) |
| KARU326 | SqlQueryShape | keyword shape of a query: YAML keys on a sql query, sql keys on a YAML query, neither `from`/`select` nor `sql` |
| KARU327 | SqlFile | a `.sql` file problem: missing for a declared dialect, more than one statement, not `select`/`with`, undeclared or unused `@name`, a table not in `reads`, a platform table (D7) |
| KARU411 | UiReportGrid | `userFilters` or `views` on a report, or `<Entity>List` on a sql query |
| KARU713 | SqlColumns | startup only: the active dialect's statement cannot be prepared or its result columns differ from `columns` |
| KARU822 | SqlUnfiltered | a read entity with a row filter and no `unfiltered: true`, or `unfiltered: true` with no such entity |
| KARU823 | SqlPermission | a sql query without a permission entry, with `System`, or in a model without roles |

KARU604 (stray file) gains two `.sql` messages (D5). KARU710 and KARU905 keep their codes with new messages (D8, D6).
Messages are pinned in the specs; the wording of the others follows the existing style ("query 'X' ...; did you mean
'Y'?").

### D5. Loader and `.sql` files (group 1)

- `LoadedFeature.SqlFiles`: `IReadOnlyDictionary<string, LoadedSqlFile>` keyed by file name
  (`BrandSummary.sqlite.sql`), `LoadedSqlFile(string Path, string Text)` with `Path` relative to the root
  (`features/catalogue/BrandSummary.sqlite.sql`), read as UTF-8 with `\r\n` normalised to `\n` for line counting.
- In `ModelLoader`, a file matching `^[A-Z][A-Za-z0-9]*\.[a-z]+\.sql$` is collected instead of warned about. Whether
  it is used is decided later by `SqlFileRules` (group 4): a dialect that `infra/datasources.yaml` does not declare,
  and a base name no sql query names, are KARU604 warnings at the file (`Diagnostic.FileWarning`). Other names keep
  today's KARU604 text.
- `MetamodelBuilder`: queries with a `sql` key are skipped by `BuildQuery` and handed to `BuildSqlQueries` in a new
  partial file `MetamodelBuilder.SqlQueries.cs`, which group 1 creates returning an empty list; `FeatureDef` is built
  with `SqlQueries = BuildSqlQueries(...)`. The same partial file holds `BuildParams(feature, query, YMap? params,
  entities)` (synthetic fields, `ReferenceTarget` from the entity table), which groups 3 and 5 call. `QueryRules.Check`
  already skips a query without `from`.
- Fixture `tests/Karu.Model.Tests/fixtures/query-params` becomes the KARU201 case for `limit: 10` (message lists the
  ten keys of D2) in group 1, because the schema change makes its `params` legal.
- `ModelRules` registers `SqlQueryRules.Check` (group 1 implements KARU326 only) and `SqlFileRules.Check` (group 1
  creates it empty).

### D6. Parameter load rules and builder (group 3)

- `QueryRules.Check` reads `params` of every query (YAML and sql) into a `ParamSymbol(Name, Type?, RefTarget?, Required, Node)`
  table, reports KARU325 for "both or neither of type and ref" and an unresolved `ref` (did-you-mean, via
  `ReferenceRules.Resolve`; a child entity is KARU318 as for other references), and passes a resolver to
  `ReadCondition`.
- `ReadCondition` gains an optional `Func<YScalar, ParamSymbol?>? param` (null keeps today's KARU323 behaviour with
  the caller's text). The default `paramText` becomes "conditions here take no parameters"; `ApprovalRules` passes
  "approval conditions take no parameters". With a resolver, `Compare` checks, in order: the name is declared
  (KARU325, did-you-mean over declared names); the value is not the list of `in` (KARU325 "a parameter holds one
  value"); the path's terminal is not an enum (KARU325 with the view/user-filter hint); type fit — `string`↔string,
  `int`↔int and id, `decimal`↔decimal, `bool`↔bool, `date`↔date, `datetime`↔datetime, `ref X`↔reference field to X
  with `eq`/`ne` only; and the existing operator checks (`contains`/`startsWith` on text only, no `lt`..`ge` on bool).
  It returns `CondCompare(path, op, new ParamRef(name))` and marks the parameter used.
- After the `where`, an unused declared parameter is KARU325 at its key.
- `MetamodelBuilder.BuildQuery` sets `Params` with `BuildParams` (D5) and passes the same resolver (no diagnostics) so
  `where` holds `ParamRef`s.
- `JobRules`: a listed query whose YAML body has `sql` is KARU710 "a job cannot run sql queries yet"; one with a
  `required: true` parameter is KARU710 naming the parameter.
- Fixture `query-param-value` becomes the undeclared-parameter case (KARU325 at `minPrice`, same line and column).

### D7. SQL text scanner and file rules (group 4)

`src/Karu.Model/Sql/SqlText.cs` (new) scans a file once into tokens with 1-based lines: it skips `-- ...` and
`/* ... */` comments, `'...'` strings (with `''`), `"..."` quoted identifiers (with `""`, kept as identifier tokens),
`$tag$...$tag$` dollar quotes, and `[...]` is not special. It yields: the statements split at `;` outside those (an
empty trailing statement after the last `;` ignored), the first word of each, every `@name` (an `@` followed by a
letter and identifier characters, not preceded by an identifier character or `@`, so `@@` and `@>` are skipped), and
every identifier token (unquoted lower-cased; quoted as written) with its line. No loops or branching in YAML: the
scanner is C# in Karu.Model.

`src/Karu.Model/Rules/SqlFileRules.cs`, for each sql query and each dialect declared in `infra/datasources.yaml`:

1. File `<File>.<dialect>.sql` exists in the feature's `SqlFiles`, else KARU327 at the `sql` value naming
   `features/<f>/<File>.<dialect>.sql` and the data source(s) with that dialect.
2. One statement (else KARU327 at the line of the second statement's first token); first word `select` or `with`,
   case-insensitive (else KARU327 at that word's line).
3. `@name` tokens: each is a declared parameter (else KARU327 at its line, did-you-mean); each declared parameter
   appears (else KARU327 at the parameter key naming the file).
4. Identifier tokens equal (case-insensitively for unquoted, exactly for quoted) to an application table name: its
   entity must be in `reads` (resolved with `ReferenceRules.Resolve`, unqualified names in the query's feature), else
   KARU327 at the line naming the table and entity; a token starting `karu_` is KARU327 "platform tables". An entity in
   `reads` whose table no file names is a KARU327 warning at the `reads` item.
5. KARU604 warnings for unused `.sql` files (D5).

Stated limits: the scanner does not know SQL grammar, so a table reached through a database view or function, or a
column alias equal to a table name, is not distinguished; quoted identifiers with different case on PostgreSQL are
different names.

### D8. SQL query rules, permission and builder (group 5)

`src/Karu.Model/Rules/SqlQueryRules.cs` (KARU326 from group 1) adds:

- `columns`: camelCase names (KARU305), not `id` (KARU304).
- `reads`: each item resolves to an entity (KARU905, with the ContractRules wording "names no entity"); written
  `<Feature>.<Entity>` for another feature; child entities allowed.
- `unfiltered` (KARU822): for each `reads` entity with `rowFilter`, `unfiltered: true` is required (error at that
  item naming the row filter); `unfiltered: true` with no such entity is KARU822 at `unfiltered`.
- `params`: declarations are checked by `QueryRules` for every query (D6, group 3); their use in files by D7.
- Permission (KARU823): roles declared → an entry `<Query>: [roles]` must exist; no roles → KARU823 at the query.
  `AccessRules` (KARU810) accepts a list entry naming a sql query, refuses a `{ read, ... }` block for it ("a sql query
  takes a role list"), refuses `System` in it (KARU823 at `System`: "System runs no sql queries"), and keeps refusing
  YAML queries with today's text ("a query is read with the read list of its source entity").
- `MetamodelBuilder.SqlQueries.cs` builds `SqlQueryDef` from validated YAML: `File`, params (`BuildParams`), columns (decimal scale
  default 2), qualified `Reads`, `Unfiltered`, `MaxRows` (default 1000), `Roles` from the permission entry, and
  `Files` for every declared dialect from `LoadedFeature.SqlFiles`.

### D9. Parameters in the query engine (group 6)

- `ListRequest.Params`: `IReadOnlyDictionary<string, IReadOnlyList<string>>` of raw `p.<name>` values (key without
  `p.`), default empty.
- New `src/Karu.Data/Query/QueryParams.cs`: `Parse(string queryName, IReadOnlyList<QueryParamDef> defs, raw)` →
  `(IReadOnlyDictionary<string, object> Values, IReadOnlyList<QueryError> Errors)`. Shape errors first (`unknownParam`
  listing the declared names or "The query has no parameters.", `paramRepeated`); if any, only those. Then values:
  empty is absent; `string` as is; `int` `^-?[0-9]+$` to long; `decimal` `^-?[0-9]+(\.[0-9]+)?$` invariant to decimal;
  `bool` `true|false`; `date` `yyyy-MM-dd` (years 0001–9999); `datetime` ISO 8601 with `Z` or an offset, to UTC `DateTime`; `ref` a
  positive whole number (`ApiEndpoints.ParseId` rule) to long. Messages: `<Label> is required.`, `<Label> needs a
  whole number.`, `<Label> needs a number such as 12.50.`, `<Label> needs true or false.`, `<Label> needs a date such
  as 2026-01-31.`, `<Label> needs a date and time such as 2026-01-31T09:30:00Z.`, `<Label> needs the id of a
  <target label lower-cased>.`; `unknownParam`: `Unknown parameter '<name>' of query <Q>. Parameters: a, b.`;
  `paramRepeated`: `Give p.<name> once; this request gives it <n> times.` Codes and fields as D1.3. Shared by group 8
  for sql queries. Decided during apply: integer query thresholds retain the full signed Int64 range on both
  providers and both YAML/SQL paths, without a stored Int32 field narrowing them. Datetime parameters must resolve
  to a UTC instant in years 0001–9999 with millisecond precision: reject nonzero submillisecond ticks with the same
  422 `paramInvalid` datetime message; extra fractional zero digits remain valid. Do not round or truncate input.
- `QueryResolver.NamedQuery`: parse params; `paramRequired`/`paramInvalid` errors are returned only when the request
  has no other error (paging, sort, filters, view, `unknownParam`, `paramRepeated`), so a response is all-400 or
  all-422. Then prune `query.Where`
  with the supplied names (new `ParamPruning.Prune(ConditionDef?, IReadOnlySet<string>)`: D1.1 rules), then resolve:
  a `ParamRef` value becomes the typed value converted with `values.ToQueryParameter(terminal field, value)`; `contains` and
  `startsWith` escape it with `LikePattern` like literals; `eq`/`ne` on a reference field compare its FK column with
  the id (as `UserFilters` does). No parameter value ever reaches SQL text: values go into `RCompare.Value`, which the
  compiler binds.
- Golden SQL: a query whose only condition uses an omitted parameter compiles to exactly the SQL of the query without
  `where` on both dialect compilers (new golden test file, no edits to existing golden files).

### D10. Read-only sessions, execution and the startup column check (group 7)

- `src/Karu.Data/Dialect/Contracts.cs`: `IDialectProvider.OpenReadOnlySession()` (default throws
  `NotSupportedException`) returning `ReadOnlySession(DbConnection Connection, DbTransaction Transaction)` (new
  `ReadOnlySession.cs`, `IDisposable`: rolls back, then disposes); `IValueConverter.ParameterType(FieldType)` →
  `System.Data.DbType` (default throws). `IValueConverter.ToQueryParameter(FieldDef, object?)` defaults to `ToDb`;
  both built-in providers override decimal binding to retain the parsed value without storage precision/scale checks
  (SQLite REAL/double, PostgreSQL numeric/decimal). PostgreSQL also binds integer query thresholds as Int64, without
  its stored Int32 check (decided during apply). Stored writes and literal conditions still use `ToDb` unchanged.
  Decided during apply: the user chose to support accepted decimal parameter precision on both query paths, rather
  than reject it with 422; a query threshold is not a value being written to the compared column or synthetic field.
- SQLite (`SqliteConnectionFactory.OpenReadOnly`, `SqliteProvider`): a new connection with `Mode=ReadOnly`,
  `ForeignKeys=true`, `Pooling=false`, then `PRAGMA query_only = ON`, then `BeginTransaction(deferred: true)`.
  Parameter types: String→String, Int/Ref/Id→Int64, Decimal→Double, Bool→Int64, Date→String, DateTime→String.
- PostgreSQL (`PostgreSqlConnectionFactory`, `PostgreSqlProvider`): a pooled connection, `BeginTransaction()`, then
  `SET TRANSACTION READ ONLY` as its first statement. Parameter types: String→String, Int/Ref/Id→Int64,
  Decimal→Decimal, Bool→Boolean, Date→Date, DateTime→DateTimeOffset.
- New `src/Karu.Data/Query/SqlQueries/SqlQueryService.cs` (constructor: `IDialectProvider`):
  - `Prepare(SqlQueryDef, IReadOnlyDictionary<string, object> values)` → `CompiledSql`: the active dialect's file text
    unchanged, and one parameter per declared parameter, `provider.Values.ToQueryParameter(param.Field, value)` or null.
  - `Run(SqlQueryDef, values)` → `SqlQueryResult(IReadOnlyList<SqlRow> Items, bool Truncated)`: opens the read-only
    session, binds each parameter with `DynamicParameters.Add(name, value, ParameterType(type))` (typed NULLs for
    PostgreSQL), executes with Dapper `ExecuteReader` (command timeout 30 s), maps reader columns by exact name, reads
    up to `MaxRows + 1` rows and converts each value with `SqlValues`. Any `DbException` or conversion failure throws
    `SqlQueryFailedException(query, column?, inner)`; the session is always rolled back.
  - `SqlValues.Convert(SqlColumnDef, object? raw, IValueConverter)`: null stays null; int from any integral value or a
    decimal/double without fraction within `int` range; decimal from integral, double (rounded to the column scale,
    midpoint away from zero) or decimal; bool from bool or 0/1; string from string; date and datetime through the
    provider's `FromDb` (SQLite text, PostgreSQL `DateOnly`/`DateTime`). Anything else fails naming the column.
- New `src/Karu.Data/Query/SqlQueries/SqlColumnCheck.cs`: `Check(IDialectProvider, AppModel)` →
  `IReadOnlyList<SqlColumnProblem(SqlQueryDef Query, string File, int? Line, string Message)>`. For each sql query it
  opens a read-only session, prepares the active file with every parameter a typed NULL, runs `ExecuteReader(
  CommandBehavior.SchemaOnly)`, and compares `GetName(i)` with the declared names: missing and undeclared names; a
  name that matches only case-insensitively gets the hint `PostgreSQL folds unquoted names to lower case; write AS
  "<name>"` on PostgreSQL and `write AS <name>` otherwise; an unnamed SQLite expression column (`COUNT(p.id)`) gets
  `add AS <column>`. A database error is a problem with the database's message; for PostgreSQL `PostgresException`
  with `Position`, the line in the file is computed from it. The first task proves SchemaOnly does not execute: SQLite
  `WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c WHERE x < 100000000) SELECT count(*) AS n FROM c`
  and PostgreSQL `SELECT 1 AS n FROM pg_sleep(10)` each check in under 2 s; if SQLite's SchemaOnly turns out to step,
  fall back to `sqlite3_prepare` through `SqliteCommand.Prepare()` and the reader's schema without `Read()`, and report
  it.

### D11. API and startup (group 8)

- `ApiEndpoints`:
  - `/api/query/{feature}/{query}`: a YAML query as today plus `Params` from every `p.`-prefixed key; a sql query
    (`model.FindSqlQuery`) → `Access.Allows` (403 `forbidden`, message `Your roles do not allow running <Label>.`) →
    400 `notSupported` for any of `page`, `size`, `sort`, `dir`, `f`, `view` present (message `<name> does not apply
    to a sql query: <Q> orders its rows in its SQL and returns at most <maxRows> rows.`, field the parameter) →
    `QueryParams.Parse` (400 then 422) → `SqlQueryService.Run` → `{ items, truncated }` with values formatted by
    `RecordJson.Format(column.Field, value)`.
  - `/api/list/{feature}/{page}`: a grid on a YAML query as today plus `Params`; a grid on a sql query as above.
  - Status for YAML query errors: any error with code `paramRequired` or `paramInvalid` and no other → 422; else 400.
  - `SqlQueryFailedException` → 500 `{ field: null, code: "sqlQueryFailed", message: "Query <Q> failed." }`, logged
    as `Sql query {Query} failed{ at column}: {Error}` with no parameter values. Decided during apply: the user chose
    safe logs over retaining database text for parameterized failures. If any `p.` key is supplied, log a value-free
    database diagnostic with its SQLSTATE (exactly five uppercase letters/digits), or numeric provider error code;
    never log the original exception message or exception object. Without supplied parameters the original database
    message is retained. Conversion failures always use a value-free diagnostic. Query and result-column names
    remain in the log context. This prevents raw, normalized and transformed input from leaking through diagnostics.
- `RuntimeHost`: registers `SqlQueryService` as a singleton over the active provider; after `MigrationStatus.Check`
  and before platform initialization it runs `SqlColumnCheck.Check` when the model has sql queries; problems become
  `RuntimeStartupException(2, ...)` lines in diagnostic format, positioned with new
  `src/Karu.Model/SqlQueryPositions.cs` (`ColumnsAt(loaded, feature, query)` → file, line, column of `columns`), plus
  the `.sql` file and line when known.
- `src/Karu.Runtime/README.md`: section "Query parameters and sql queries" (the `p.` parameters and their errors, the
  `{ items, truncated }` shape, `notSupported`, `sqlQueryFailed`, the KARU713 startup stop).

### D12. UI rules, metadata and `karu ui` (group 9)

- `UiRules.CheckGrid`: resolve the grid's query; if its YAML body has `sql`, check columns against `columns` keys
  (KARU402, listing them), and report KARU411 for `userFilters`, `views` and a page named `<Entity>List`
  (any entity of the feature). The symbol table also records sql queries (they are `queries:` keys already).
- `MetamodelBuilder.BuildFeatureUi`: a grid on a sql query defaults its columns to the query's column names; `Views`
  is never called for it (refused by the rules).
- `UiMetadata.UiPage` gains `Params` (`IReadOnlyList<UiField>?`) and `MaxRows` (`int?`). `UiField` is reused for
  parameters: `field` the name, `label`, `type` (`ref` for references), `required: true` or absent, `lookup` for `ref`
  when the caller may read the target. Decided during apply: reference query parameters also carry optional
  `targetLabel` (`UiLabel`) from the resolved target entity, even without lookup permission; non-reference parameters
  omit it. The renderer uses its text for the D9 invalid-reference message, not the parameter's own label.
- `EffectiveUi`: `QueryList` adds `Params` when the YAML query has any. New `ReportPage` for a grid on a sql query:
  template `report`, the declared page's route and title, `DataEndpoint /api/list/<feature>/<Page>`, `Query`,
  `MaxRows`, `Params`, `Columns` (label key `<feature>.queries.<Query>.columns.<column>`, text from the name, `type`,
  `scale` for decimals, no `sortable`); no entity, actions, detail page, filters, views or record actions. `Visible`:
  a report page is visible when `Access.Allows(model, sqlQuery, caller)`.
- `karu ui` needs no code change (it serializes `EffectiveUi`); tests prove it prints both.

### D13. Renderer (group 2; contract for groups 8 and 9)

- `core/metadata.ts`: `PageMeta.params?: FieldMeta[]`, `PageMeta.maxRows?: number`; template name `report`. A page
  without `params` behaves exactly as today.
- New `templates/param-form.ts` (`<karu-param-form [params] [errors] (apply)>`): one control per parameter — text;
  whole number (`inputmode=numeric`); decimal as text; bool as a select with blank, Yes, No; `date`; `datetime-local`
  sent as UTC ISO (`toISOString()`); `ref` with `lookup` as `karu-lookup` (sends the id), without `lookup` as a whole
  number field. Required parameters marked with `*`. Apply validates formats with the D9 rules and messages and emits
  `Record<string, string>` of filled values; server errors whose `field` is `p.<name>` are shown at that control.
  Decided during apply: validate Int64/ref/decimal range without JavaScript Number precision loss; inspect datetime
  fractional digits before JavaScript Date can discard submillisecond precision, and reject UTC year overflow.
  Reference errors use `targetLabel.text` when supplied; old metadata without it retains the label-based fallback.
- `templates/list-template.ts`: shows the form when `params` exist; applied values are sent as `p.<name>` with the
  view, filters, sort and paging; Apply returns to page 1; changing the page or view clears them, like filters. While a
  required parameter has no value, no request is made (the `httpResource` request is `undefined`) and the page shows
  `Fill in the required parameters to see rows.`
- New `templates/report-template.ts` registered as `report` in `registry.ts`: title, parameter form, CDK table on md
  and up and cards below (as the list template), cells through `displayValue`, no sort, pager, links or actions;
  `Showing the first <n> rows.` when `truncated`; `No rows.` when empty; errors listed above the grid as in the list.
- Tests against mocked metadata and endpoints in `web/e2e/fixtures.ts` (new helpers `reportPage`, `withParams`); new
  `web/e2e/params.spec.ts` and `web/e2e/report.spec.ts`; both viewport projects.

### D14. Sample (group 10)

`samples/backoffice/features/catalogue/catalogue.app.yaml`:

```yaml
queries:
  AllProducts:
    from: Product
    select: [sku, name, brand.name, category.name, price, status]
    params: { maxPrice: { type: decimal } }
    where: { field: price, op: le, value: { param: maxPrice } }
    orderBy: [name]
  # ActiveProducts unchanged
  # Developer SQL (ADR-0021): BrandSummary.sqlite.sql and BrandSummary.postgresql.sql next to this file. Not
  # row-filtered (unfiltered: true) and not soft-delete filtered: the files exclude deleted rows themselves (ADR-0022).
  BrandSummary:
    sql: BrandSummary
    params:  { minPrice: { type: decimal, required: true } }
    columns: { brand: string, products: int, averagePrice: { type: decimal, scale: 2 } }
    reads: [Product, Brand]
    unfiltered: true
permissions:
  BrandSummary: [Manager]
```

`BrandSummary.sqlite.sql` and `BrandSummary.postgresql.sql` (identical text today; both dialects quote the camelCase
alias):

```sql
-- Products and average price per brand, counting products priced at least the minPrice parameter.
-- Developer SQL is not filtered by the platform: soft-deleted rows are excluded here (ADR-0022).
SELECT b."name" AS "brand",
       COUNT(p."id") AS "products",
       AVG(p."price") AS "averagePrice"
FROM "catalogue_brand" AS b
JOIN "catalogue_product" AS p ON p."brand_id" = b."id"
WHERE b."deleted_at" IS NULL
  AND p."deleted_at" IS NULL
  AND p."price" >= @minPrice
GROUP BY b."id", b."name"
ORDER BY b."name", b."id"
```

`catalogue.ui.yaml`: page `BrandSummaryReport: { template: list, grid: { query: BrandSummary, columns: [brand,
products, averagePrice] } }` and the navigation item `BrandSummaryReport` last in the Catalogue group (Managers see
it; Sales, Warehouse and Support do not; the start route stays `catalogue/product`). No entity changes, so no
migration and an unchanged snapshot.

### D15. Docs (groups 8 and 10)

Group 8: the runtime README API section (D11). Group 10: the runtime README section "Writing sql queries" (files per
dialect, one SELECT, `@name` parameters bound by Dapper, quote camelCase aliases on PostgreSQL, add `deleted_at IS
NULL` for every table, `reads` and `unfiltered`, the Manager-only permission, `maxRows`, the startup check, REAL
averages on SQLite); ADR-0018 More Information (question 7 settled: developer SQL stays unfiltered, needs
`unfiltered: true` when it reads a filtered entity and an explicit permission); ADR-0021 (open point on `.sql` and row
filters settled; files checked for every declared dialect at load, columns at startup; read-only sessions); ADR-0022
(how sql queries exclude soft-deleted rows, with the sample); `docs/design/pilot-model/README.md` (Queries row: `params`
and `sql` built; question 7 resolved; the pilot's `parameters:` grid key not built, the form shows the query's
parameters); `docs/design/pilot-model/features/orders/orders.app.yaml` and `orders.ui.yaml` comments for `SalesByBrand`
(`reads`, `unfiltered` and the dropped `parameters` key).

### D16. Parity hazards (same results on SQLite and PostgreSQL)

| Hazard | Where | Fix | Test (group) |
| --- | --- | --- | --- |
| Decimal parameters bind as REAL on SQLite, numeric on PostgreSQL | params in YAML and sql queries | `ToDb` per provider, typed parameters | "Decimal boundary" (6), "Date and decimal parameters" (7) |
| Date and date-time parameters compare as text on SQLite | both | `ToDb` gives SQLite's fixed-width UTC text, PostgreSQL `DateOnly`/`DateTimeOffset` | "Date and decimal parameters" (7), a datetime boundary case (6) |
| Untyped NULL parameters fail on PostgreSQL | omitted optional sql parameters | `DbType` from `ParameterType` | "Optional parameter left out" (7) |
| Unquoted aliases fold to lower case on PostgreSQL | sql result names | exact-name startup check with a case hint; sample quotes aliases | "Folded alias on PostgreSQL" (7, 8) |
| Result numeric types differ (`COUNT` bigint, `AVG` numeric vs double, `SUM(int)` bigint vs numeric) | sql columns | `SqlValues` normalises by declared type | `SqlValuesTests` (7), "Average price" (10) |
| REAL averages can round differently at half cents | sql decimals on SQLite | stated limit (ADR-0003 REAL note); tests avoid half-cent averages | documented (10) |
| LIKE case and wildcards | `contains` params | `LikePattern` escaping, PostgreSQL `translate()` folding | "Wildcards in a text parameter" (6) |
| NULL order and collation in developer ORDER BY | sql queries | developer's SQL; text columns are `COLLATE "C"` on PostgreSQL so ordering by a column equals SQLite's BINARY | README note (10) |

### D17. Waves and file ownership

See tasks.md for the waves. `src/Karu.Model/Diagnostics/Codes.cs` and `schemas/app.schema.json` are edited by group 1
only. `src/Karu.Model/MetamodelBuilder.cs` by group 1 (wave 1), group 3 (wave 2) and group 9 (wave 3);
`MetamodelBuilder.SqlQueries.cs` by groups 1 and 5. `src/Karu.Model/Rules/SqlQueryRules.cs` by groups 1 and 5,
`SqlFileRules.cs` by groups 1 and 4, `QueryRules.cs` by group 3 only, `AccessRules.cs` by group 5 only, `UiRules.cs` by
group 9 only. `src/Karu.Runtime/RuntimeHost.cs` and `ApiEndpoints.cs` by group 8 only. `samples/backoffice` by group
10 only; earlier groups test on code-built models or their own fixture folders. `web/` by group 2 (wave 1), group 10
(smoke nav assertions) and group 11 (real-runtime report spec), one web group per wave.

## Risks / Trade-offs

- [Developer SQL reads more than it declares through views or functions] → the lexical table check cannot see them;
  stated limit; review focus; `karu_` tables are refused by name.
- [Expensive or locking reads] → read-only sessions stop writes, not cost; 30 s command timeout; `maxRows` caps rows
  returned, not rows scanned. SQLite readers in rollback-journal mode can delay writers while they run.
- [PostgreSQL functions with side effects outside the database (e.g. `pg_terminate_backend`, `dblink`)] → read-only
  transactions do not stop them; deployments should run Karu with a least-privilege database role (README note); a
  separate read-only login is an open question.
- [Prepared-statement check differs from real execution] → names only; a type mismatch surfaces at run time as 500
  `sqlQueryFailed` naming the column.
- [Optional-parameter pruning surprises] → documented with the `any`/`not` scenarios; required parameters for
  conditions that must hold.
- [Large UI groups] → the renderer is one group in wave 1 against mocks; the real-runtime spec is a late separate group.

## Migration Plan

No schema or platform-table change. The sample changes only `catalogue.app.yaml`, `catalogue.ui.yaml` and two new
`.sql` files; existing databases keep working. Models that used neither keyword load exactly as before, apart from
the KARU201 allowed-keys list for queries and the new `.sql` file handling of KARU604. Rollback: revert the change.

## Open Questions

- A separate read-only database login (connection string) for developer SQL on PostgreSQL, instead of the shared
  pool with `READ ONLY` transactions.
  Recommended: defer. This change documents running Karu with a least-privilege role (D15). Later, an optional
  `readOnlyConnectionEnv` on a postgresql data source that sql queries use when set (an infrastructure-model change).
- Enum parameters, list parameters for `in`, parameters in navigation items and views, and parameters for job queries.
  Recommended: defer each until a pilot feature needs it. Enum parameters come first, taking the compared field's
  values rather than a second value list; job parameters come with a `Query(name, params)` job SDK call (KARU710
  refuses them until then).
- Whether `karu validate --datasource <name>` should also run the KARU713 column check against a database.
  Recommended: yes, as an optional Phase 5 (CLI and CI) follow-up reusing `SqlColumnCheck`; plain `karu validate`
  keeps needing no database.
- Known limits: half-cent `AVG`/`SUM` rounding on SQLite REAL, tables reached through database views or functions,
  and column names (not types) checked at startup.
  Recommended: accept and document them here. Settle SQLite money storage (REAL or scaled INTEGER, ADR-0003) before
  the first money report used for accounting; type mismatches already fail at run time as `sqlQueryFailed` naming the
  column.
- Whether SQLite's `CommandBehavior.SchemaOnly` executes the statement.
  Recommended: group 7 proves it first (task 7.4) and uses the D10 fallback if needed; the spec holds either way.
