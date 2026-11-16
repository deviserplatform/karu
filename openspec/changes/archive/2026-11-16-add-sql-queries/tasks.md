# Tasks: add-sql-queries

## Dependency overview

```text
wave 1:  1 Schema, metamodel types, codes, loader and builder hooks
         2 Renderer: parameter form and report template (no backend dependency; contract in design D13)
wave 2:  3 Parameter load rules and builder (after 1)
         4 SQL text scanner and file rules (after 1)
         5 SQL query rules, permissions and builder (after 1)
         6 Parameters in the query engine (after 1)
         7 Read-only sessions, sql execution and the column check (after 1)
wave 3:  8 API endpoints and startup check (after 3, 4, 5, 6, 7)
         9 UI rules, metadata and karu ui (after 3, 5)
wave 4:  10 Sample, sample-based tests, smoke navigation and docs (after 2, 8, 9)
wave 5:  11 Report on the real runtime (after 10)
wave 6:  12 Integration only (after 11)
```

The groups of one wave own disjoint files and test files (design D17). `schemas/app.schema.json` and
`src/Karu.Model/Diagnostics/Codes.cs` are edited by group 1 only. `src/Karu.Model/MetamodelBuilder.cs` by groups 1, 3
and 9 (one per wave); `MetamodelBuilder.SqlQueries.cs` by groups 1 and 5; `Rules/SqlQueryRules.cs` by groups 1 and 5;
`Rules/SqlFileRules.cs` by groups 1 and 4. `src/Karu.Runtime/RuntimeHost.cs`, `ApiEndpoints.cs` and the runtime README
API section by group 8 only. `samples/backoffice` by group 10 only. Group 2 is the only web group of wave 1, group 10
of wave 4 and group 11 of wave 5.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change, plus AGENTS.md. Do not edit
  anything under `openspec/`.
- No new NuGet or npm package. Add to `schemas/app.schema.json` only the keywords of design D2 (group 1).
- Commit as `add-sql-queries: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full suite
  green, not only its own project. PostgreSQL cases must run, not skip.
- Frontend gate, for groups 2, 10 and 11: `cd web && npm ci && npm run build && npx playwright test`.
- `samples/backoffice` stays unchanged until group 10. Earlier groups test on code-built models or their own fixture
  folders.
- A fixture with a sql query must be valid under every rule of design D7 and D8 except the one its test exercises:
  roles declared, a permission entry, correct `reads` and `unfiltered`, a file for each declared dialect with one
  SELECT that uses every parameter. Parallel groups otherwise see each other's errors after the merge.
- A model without `params` or `sql` must load, build, compile and answer exactly as before.
- With warnings as errors, new constructor parameters stay optional and last; new interface members get default bodies.
- Give `dotnet test`, the Playwright run and git merges a timeout of 600 s.

## 1. Schema, metamodel types, codes, loader and builder hooks

Files:
- `schemas/app.schema.json` (design D2).
- `src/Karu.Metamodel/QueryParamDef.cs`, `src/Karu.Metamodel/SqlQueryDef.cs` (new); `ConditionDef.cs` (`ParamRef`);
  `QueryDef.cs` (`Params`, `FindParam`); `FeatureDef.cs` (`SqlQueries`); `AppModel.cs` (`SqlQueries`,
  `FindSqlQuery`); `Access.cs` (`Allows(AppModel, SqlQueryDef, Caller)`) (design D3).
- `src/Karu.Model/Diagnostics/Codes.cs` (KARU325-327, KARU411, KARU713, KARU822, KARU823 with doc comments; KARU323
  and KARU604 doc comments) (design D4).
- `src/Karu.Model/ModelLoader.cs` (`LoadedFeature.SqlFiles`, `LoadedSqlFile`, `.sql` names collected) (design D5).
- `src/Karu.Model/MetamodelBuilder.cs` (skip `sql` queries in `BuildQuery`, `SqlQueries = BuildSqlQueries(...)`),
  `src/Karu.Model/MetamodelBuilder.SqlQueries.cs` (new: `BuildSqlQueries` returning an empty list, `BuildParams`),
  `src/Karu.Model/Rules/SqlQueryRules.cs` (new, KARU326 only), `src/Karu.Model/Rules/SqlFileRules.cs` (new, empty
  `Check`), both registered in `src/Karu.Model/Rules/ModelRules.cs`.
- Tests: new `tests/Karu.Model.Tests/SqlQuerySchemaTests.cs`, `SqlQueryShapeRuleTests.cs`, `SqlFileLoadingTests.cs`;
  new `tests/Karu.Metamodel.Tests/SqlQueryMetamodelTypeTests.cs`; `tests/Karu.Metamodel.Tests/AccessTests.cs` (sql query
  cases); `tests/Karu.Metamodel.Tests/LayerBoundaryTests.cs` only if it lists metamodel types. Fixtures under
  `tests/Karu.Model.Tests/fixtures/sql-shape-*/` with `expected.txt` for failing cases. `fixtures/query-params/` (now
  `limit: 10`) and its InlineData row in `tests/Karu.Model.Tests/ReferenceAndQueryTests.cs` (the allowed-keys message
  of D2), because the schema makes `params` legal. Do not edit `fixtures/query-param-value` (group 3).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests`,
then the backend gate.

- [x] 1.1 Schema per design D2. Verify in `SqlQuerySchemaTests`: the sample report shape of the sql-queries spec
      passes the schema, "Row cap out of range" (`maxRows: 50000`), a column `{ type: decimal, scale: 12 }`, a column
      type `money`, `unfiltered: false`, a param name in PascalCase, and "Unknown query key" through the rewritten
      `query-params` fixture.
- [x] 1.2 Metamodel types. Verify the `SqlQueryDef` constructor refusals (no columns, no reads, no files, `MaxRows`
      0 and 10001, an enum column), the defaults (1000, scale 2), labels ("Max price", "Brand summary"), `QueryDef`
      built with the old constructor has no params, and `Access.Allows` for a sql query (role listed, not listed,
      unrestricted, checks off).
- [x] 1.3 Codes, loader and hooks. Verify every new constant exists with its doc comment; `SqlFileLoadingTests`: a
      feature folder with `Report.sqlite.sql` keeps its text and relative path in `LoadedFeature.SqlFiles` and gives no
      KARU604, `notes.txt` still gives today's KARU604; the KARU326 cases "YAML keyword on a sql query", "sql keyword on
      a YAML query" and a query with neither `from` nor `sql`; and that the sample builds exactly as before.

## 2. Renderer: parameter form and report template

Files:
- `web/src/app/core/metadata.ts` (`params`, `maxRows`, template `report`); new
  `web/src/app/templates/param-form.ts`, `web/src/app/templates/report-template.ts`;
  `web/src/app/templates/list-template.ts` (form, `p.` parameters, required-parameter wait);
  `web/src/app/templates/registry.ts` (`report`) (design D13).
- `web/e2e/fixtures.ts` (mock helpers for params and a report page); new `web/e2e/params.spec.ts`,
  `web/e2e/report.spec.ts`. Do not edit `web/e2e/smoke.spec.ts` or `web/e2e/serve.sh` (groups 10 and 11).

Test: `cd web && npm ci && npm run build && npx playwright test e2e/params.spec.ts e2e/report.spec.ts e2e/views.spec.ts e2e/filters.spec.ts`,
then the frontend gate and the backend gate.

- [x] 2.1 Parameter form. Verify "Apply a parameter" (exact `p.maxPrice=250&page=1` with the view and filters still
      sent), "Empty value not sent", "Server error on a parameter", a ref parameter with `lookup` sending the picked id,
      a bool parameter's blank/Yes/No, and a datetime sent as UTC ISO, in both viewport projects.
- [x] 2.2 Required parameters. Verify "Report waits for its parameter" (no request recorded) and "Invalid number not
      sent" with the D9 message, and that a page without `params` sends exactly today's requests.
- [x] 2.3 Report template. Verify "Report rows" (no links, buttons or sort controls), "Truncated report", "Empty
      report", decimals shown from their string with the column scale, and that an unknown template still shows
      `UnknownTemplate`.

## 3. Parameter load rules and builder

Files:
- `src/Karu.Model/Rules/QueryRules.cs` (`ParamSymbol`, the resolver in `ReadCondition`, KARU325 checks, default text),
  `src/Karu.Model/Rules/ApprovalRules.cs` (explicit "approval conditions take no parameters"),
  `src/Karu.Model/Rules/JobRules.cs` (sql queries and required parameters, KARU710),
  `src/Karu.Model/MetamodelBuilder.cs` (`BuildQuery`: `Params`, `ParamRef` in `where`) (design D6).
- Fixtures: `tests/Karu.Model.Tests/fixtures/query-param-value/` (now the undeclared-parameter case, `expected.txt`
  KARU325), new `fixtures/query-param-*/` for the other failing cases.
- Tests: `tests/Karu.Model.Tests/ReferenceAndQueryTests.cs` (the `query-param-value` InlineData row); new
  `tests/Karu.Model.Tests/QueryParamRuleTests.cs`, `QueryParamMetamodelTests.cs`, `JobQueryParamRuleTests.cs`;
  `tests/Karu.Model.Tests/ApprovalRuleTests.cs` only if it asserts the default text.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests --filter "FullyQualifiedName~QueryParam|FullyQualifiedName~ReferenceAndQuery|FullyQualifiedName~Job|FullyQualifiedName~Approval|FullyQualifiedName~View|FullyQualifiedName~FieldCondition|FullyQualifiedName~CommandRule"`,
then the backend gate.

- [x] 3.1 Declarations. Verify "Reference parameter", "Reference parameter on another entity", "Both type and ref",
      "Unused parameter", an unknown `ref` with did-you-mean, "Parameters not supported yet", and the same declaration
      checks on a sql query's `params`.
- [x] 3.2 Use in `where`. Verify "Parameter value" (in-list), "Undeclared parameter", "Parameter of the wrong type",
      "Enum field", `contains` with an int parameter refused, `lt` with a bool parameter refused, and "Parameters
      elsewhere still refused" for a view, a field condition, `availableWhen` and an approval `when` (each with its text).
- [x] 3.3 Builder and jobs. Verify "Parameter in a condition" on a fixture (a `ParamRef`, the parameter's synthetic
      field and ref target), "Sql query listed" and "Query with a required parameter" for job contracts, and that a job
      listing a query with only optional parameters loads.

## 4. SQL text scanner and file rules

Files:
- `src/Karu.Model/Sql/SqlText.cs` (new), `src/Karu.Model/Rules/SqlFileRules.cs` (design D7).
- Tests: new `tests/Karu.Model.Tests/SqlTextTests.cs`, `SqlFileRuleTests.cs`; fixtures
  `tests/Karu.Model.Tests/fixtures/sql-file-*/` (each with roles, devIdentity, a permission entry, correct `reads` and
  `unfiltered`, both dialects declared unless the case needs one) with `expected.txt` for failing cases.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests --filter "FullyQualifiedName~SqlText|FullyQualifiedName~SqlFile|FullyQualifiedName~ModelLoader"`,
then the backend gate.

- [x] 4.1 Scanner. Verify statements, first words, `@name` tokens and identifiers with lines for: "Semicolon inside
      text", a `/* ; */` block comment, `''` and `""` escapes, a dollar-quoted body holding `;` and `@x`, `@@` and `@>`
      skipped, a trailing `;`, CRLF line endings, and quoted `"catalogue_product"` vs unquoted `CATALOGUE_PRODUCT`.
- [x] 4.2 File rules. Verify "PostgreSQL file missing", "Only the declared dialects", "Second statement", "Write
      statement", "Undeclared parameter" (file and line, did-you-mean), "Unused parameter", "Table not declared",
      "Platform table", an unused `reads` entity warning, and that every file error's location is the `.sql` file and
      line in `karu validate` output.
- [x] 4.3 Stray files. Verify "Orphan file" and "SQL file of an unknown dialect" (KARU604 warnings), and "SQL files of
      the feature" (no warning).

## 5. SQL query rules, permissions and builder

Files:
- `src/Karu.Model/Rules/SqlQueryRules.cs` (columns, reads, unfiltered, params, KARU823),
  `src/Karu.Model/Rules/AccessRules.cs` (KARU810 accepts a sql query list entry; block form and `System` refused),
  `src/Karu.Model/MetamodelBuilder.SqlQueries.cs` (build `SqlQueryDef`, params through `BuildParams`) (design D8). Do
  not edit `QueryRules.cs` (group 3 checks every query's `params` declarations).
- Tests: new `tests/Karu.Model.Tests/SqlQueryRuleTests.cs`, `SqlPermissionRuleTests.cs`, `SqlQueryBuilderTests.cs`;
  fixtures `tests/Karu.Model.Tests/fixtures/sql-query-*/` (valid `.sql` files) with `expected.txt` for failing cases.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests --filter "FullyQualifiedName~SqlQuery|FullyQualifiedName~SqlPermission|FullyQualifiedName~AccessRule"`,
then the backend gate.

- [x] 5.1 Columns, reads and unfiltered. Verify "Sample report loads" (on a fixture copy of the report), a column
      named `id`, a PascalCase column, a `reads` item naming a query (KARU905), a qualified cross-feature read,
      "Filtered entity without unfiltered" (needs a row filter contract in the fixture; use an extension-free fixture
      whose contract the rules accept at validate time, as `RowFilterRuleTests` does) and "Unneeded unfiltered".
- [x] 5.2 Permission. Verify "Missing entry", "Model without roles", "Entry for a sql query" (both shapes), "Entry
      for a YAML query" (today's text unchanged), "System on a sql query" and an undeclared role (KARU811).
- [x] 5.3 Builder. Verify "Sample report in the metamodel" on the fixture (both dialect texts, scale 2, qualified
      reads, roles, `MaxRows` 1000 and an explicit `maxRows: 50`), and that `FindQuery` does not return a sql query.

## 6. Parameters in the query engine

Files:
- `src/Karu.Data/Query/ListRequest.cs` (`Params`), `src/Karu.Data/Query/QueryParams.cs` (new, parsing and
  messages), `src/Karu.Data/Query/ParamPruning.cs` (new), `src/Karu.Data/Query/QueryResolver.cs` (`NamedQuery`:
  parse, prune, `ParamRef` values, FK comparison for ref) (design D9).
- Tests: new `tests/Karu.Data.Tests/QueryParamsTests.cs`, `ParamPruningTests.cs`, `QueryParamResolverTests.cs`;
  new `tests/Karu.Data.Sqlite.Tests/ParamQueryTests.cs`, `ParamGoldenSqlTests.cs` and the same two files in
  `tests/Karu.Data.PostgreSql.Tests/` (code-built models, as `ViewQueryTests` does).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~Param|FullyQualifiedName~QueryResolver" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Param|FullyQualifiedName~GoldenSql" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Param|FullyQualifiedName~GoldenSql"`,
then the backend gate.

- [x] 6.1 Parsing. Verify each type's accepted and refused forms with the D9 messages, an empty value as absent,
      `unknownParam` (with and without declared parameters), `paramRepeated`, shape errors returned alone, and a
      datetime with an offset converted to UTC.
- [x] 6.2 Pruning. Verify "Inside any", "Inside not", a nested `all` left empty, a whole `where` removed, and a
      required parameter never pruned.
- [x] 6.3 Resolution on both providers. Verify "Parameter narrows the list" (code-built), "Decimal boundary",
      "Wildcards in a text parameter", a date and a datetime boundary, a ref parameter `eq` and `ne`, parameters with a
      view, user filters and a row filter (the row filter still last), a decimal threshold beyond the compared field's
      scale (accepted without rounding; decided during apply), and the parameter value present in
      `CompiledQuery` parameters, never in the SQL text.
- [x] 6.4 Golden SQL. Verify the omitted-parameter query compiles to exactly the no-`where` SQL on the SQLite,
      PostgreSQL and SQL Server compilers, and that existing golden files are unchanged.

## 7. Read-only sessions, sql execution and the column check

Files:
- `src/Karu.Data/Dialect/Contracts.cs` (`OpenReadOnlySession`, `IValueConverter.ParameterType`, default bodies),
  `src/Karu.Data/Dialect/ReadOnlySession.cs` (new); `src/Karu.Data/Query/SqlQueries/SqlQueryService.cs`,
  `SqlValues.cs`, `SqlColumnCheck.cs`, `SqlQueryFailedException.cs` (new) (design D10).
- `src/Karu.Data.Sqlite/SqliteConnectionFactory.cs`, `SqliteProvider.cs`, `SqliteValueConverter.cs`;
  `src/Karu.Data.PostgreSql/PostgreSqlConnectionFactory.cs`, `PostgreSqlProvider.cs`, `PostgreSqlValueConverter.cs`.
- Tests: new `tests/Karu.Data.Tests/SqlValuesTests.cs`; new `ReadOnlySessionTests.cs`, `SqlQueryServiceTests.cs`,
  `SqlColumnCheckTests.cs` in both `tests/Karu.Data.Sqlite.Tests/` and `tests/Karu.Data.PostgreSql.Tests/`
  (code-built `SqlQueryDef`s with inline file texts).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~SqlValues" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~ReadOnlySession|FullyQualifiedName~SqlQuery|FullyQualifiedName~SqlColumn" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~ReadOnlySession|FullyQualifiedName~SqlQuery|FullyQualifiedName~SqlColumn"`,
then the backend gate.

- [x] 7.1 Sessions. Verify "Write refused on SQLite" (INSERT, UPDATE, `CREATE TEMP TABLE`, `PRAGMA query_only = OFF`
      followed by an insert in a second command, ATTACH of another file) and "Data-modifying CTE refused on PostgreSQL"
      (plus `SET TRANSACTION READ WRITE` refused and `nextval` refused), with the data unchanged each time, and the
      session rolled back after success and failure.
- [x] 7.2 Execution. Verify "Date and decimal parameters", "Optional parameter left out" (PostgreSQL typed NULL),
      "Truncated result", a decimal parameter beyond the synthetic field's scale (accepted without rounding; decided
      during apply), `Prepare` returning the file text unchanged with the values as parameters, "Text where a
      number is declared", and a database error becoming `SqlQueryFailedException` with the query name.
- [x] 7.3 Conversion. Verify `SqlValuesTests`: COUNT as long to int, AVG as double and numeric to decimal with scale,
      SUM of int as numeric on PostgreSQL, 0/1 to bool, SQLite date text to `DateOnly`, a value outside int range
      refused, and null kept.
- [x] 7.4 Column check. First prove SchemaOnly does not execute (the D10 slow statements, under 2 s each); then verify
      a match, "Column renamed in the file" (missing and undeclared names), "Folded alias on PostgreSQL" (hint), an
      unnamed SQLite expression column (hint), and a syntax error reported with the PostgreSQL file line.

## 8. API endpoints and startup check

Files:
- `src/Karu.Runtime/ApiEndpoints.cs` (`p.` parameters, sql queries on `/api/query` and `/api/list`, 403/400/422/500
  shapes), `src/Karu.Runtime/RuntimeHost.cs` (`SqlQueryService` registration, `SqlColumnCheck` after the migration
  check, exit 2), `src/Karu.Model/SqlQueryPositions.cs` (new) (design D11).
- `src/Karu.Runtime/README.md`: section "Query parameters and sql queries" (API part of design D15).
- Fixture: `tests/Karu.Runtime.Tests/fixtures/sql-report/` (copy of `fixtures/catalogue-access` with its migrations
  for both dialects, a YAML query with an optional and a required parameter, a list page on it, a sql query with
  both dialect files, a report page, roles and a permission entry; add the UI file the pages need).
- Tests: new `tests/Karu.Runtime.Tests/QueryParamApiTests.cs`, `SqlQueryApiTests.cs`, `SqlStartupTests.cs`,
  `PostgresSqlQueryApiTests.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~QueryParam|FullyQualifiedName~SqlQuery|FullyQualifiedName~SqlStartup|FullyQualifiedName~Api"`,
then the backend gate.

- [x] 8.1 YAML query parameters. Verify on the fixture "Missing required parameter", "Invalid value", "Undeclared
      parameter in the request", "Permission checked first", a 400 sort error together with a missing required
      parameter answering 400 only, and both endpoints passing `p.` values.
- [x] 8.2 Sql queries. Verify "Sales refused" and "Read on the entities is not enough" (403 before parameters), "Role
      without entity read", "Sort refused" and each other `notSupported` parameter, rows as `{ items, truncated }` with
      the declared keys only, "Value bound, not inlined", and `sqlQueryFailed` with value-free diagnostics and provider
      codes when parameters are supplied, the original database message only without supplied parameters, and no
      database detail in the body, on SQLite and PostgreSQL (safe-log policy decided during apply).
- [x] 8.3 Startup. Verify "Column renamed in the file" (exit 2, KARU713 at the `columns` line, the `.sql` file
      named), "Folded alias on PostgreSQL", "Not run at startup", a model without sql queries starting as before, and
      the README section matching the implemented codes and messages.

## 9. UI rules, metadata and karu ui

Files:
- `src/Karu.Model/Rules/UiRules.cs` (grids on sql queries: KARU402 against `columns`, KARU411),
  `src/Karu.Model/MetamodelBuilder.cs` (`BuildFeatureUi` default columns of a sql grid) (design D12).
- `src/Karu.Ui/UiMetadata.cs` (`Params`, `MaxRows`), `src/Karu.Ui/EffectiveUi.cs` (`params` on list pages,
  `ReportPage`, `Visible` for reports).
- Fixtures: `tests/Karu.Model.Tests/fixtures/report-*/` (valid sql queries per the shared rule);
  `tests/Karu.Cli.Tests/fixtures/ui/catalogue-report/` (a model with a parameterised list page and a report page).
- Tests: new `tests/Karu.Model.Tests/ReportGridRuleTests.cs`; new `tests/Karu.Ui.Tests/ParamUiTests.cs`,
  `ReportUiTests.cs`; new `tests/Karu.Cli.Tests/ReportUiCommandTests.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests --filter "FullyQualifiedName~ReportGrid|FullyQualifiedName~UiRule|FullyQualifiedName~UiLoading" && dotnet test tests/Karu.Ui.Tests && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~Ui"`,
then the backend gate.

- [x] 9.1 Rules. Verify "Report page loads", "Column a sql query does not declare", "User filters on a report",
      "Views on a report", "Entity list page on a sql query", and the default columns of a report grid without
      `columns`.
- [x] 9.2 Metadata. Verify "Product list parameter" and "Reference parameter lookup" (code-built, lookup only with
      read on the target), "No parameters", "Sample report page" and "Report hidden from Sales" on code-built models,
      a navigation group holding only a hidden report dropped, and the start route unchanged.
- [x] 9.3 `karu ui`. Verify "Print the report" and "Print for Sales" on the Cli fixture, and that the output equals
      `EffectiveUi.Compute` for the same caller.

## 10. Sample, sample-based tests, smoke navigation and docs

Files:
- `samples/backoffice/features/catalogue/catalogue.app.yaml`, `catalogue.ui.yaml`, new
  `BrandSummary.sqlite.sql` and `BrandSummary.postgresql.sql` (design D14).
- Sample-based assertions the change breaks (grep `AllProducts`, `CategoryList`, `Categories`, `navigation` and
  `Where` in `tests/` and `web/e2e` first; expected: `tests/Karu.Model.Tests/PilotModelTests.cs` (queries, `Where`
  null → `ParamRef`, navigation), `tests/Karu.Runtime.Tests/SampleUiTests.cs` (navigation),
  `web/e2e/smoke.spec.ts` (Manager navigation lists, lines asserting `navLinks`)).
- New tests: `tests/Karu.Runtime.Tests/SampleReportApiTests.cs` ("Report rows", "Average price", "Sample excludes
  deleted rows", "Sales refused", "Parameter narrows the list" and "Sample list without the parameter", on SQLite and
  PostgreSQL).
- Docs (design D15): `src/Karu.Runtime/README.md` ("Writing sql queries"); `docs/adr/0018-cross-cutting-scope.md`,
  `docs/adr/0021-database-dialect-provider.md`, `docs/adr/0022-soft-delete.md` (More Information amendments);
  `docs/design/pilot-model/README.md` (Queries row, question 7, build order step 8);
  `docs/design/pilot-model/features/orders/orders.app.yaml`, `orders.ui.yaml` (comments for `SalesByBrand`).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Sample"`,
then the backend gate and the frontend gate.

- [x] 10.1 Sample. Verify `karu validate samples/backoffice` exits 0 with no warnings, "Pilot model loads", "SQL files
      of the feature", "Pilot navigation" (metamodel and metadata), and `karu migrations add samples/backoffice
      check-no-change` reports no change and writes nothing.
- [x] 10.2 Sample API. Verify the `SampleReportApiTests` cases on SQLite and PostgreSQL, and that the runtime starts on
      both data sources with the column check passing.
- [x] 10.3 Smoke navigation. Update only the navigation assertions that list Manager items in `web/e2e/smoke.spec.ts`
      (add `Brand summary report` after `Categories`); verify the frontend gate passes in both viewport projects.
- [x] 10.4 Docs. Verify each amendment states what is built and what stays open (D1 and Open Questions of the
      design), the README section's SQL is the sample's, and its soft-delete guidance matches "Soft delete written by
      the developer".

## 11. Report on the real runtime

Files:
- New `web/e2e/reports.spec.ts` (against the runtime started by `web/e2e/serve.sh`, using the smoke helpers for
  sign-in and record creation); `web/e2e/serve.sh` only if the report needs something it does not start (say so).

Test: `cd web && npm ci && npm run build && npx playwright test e2e/reports.spec.ts`, then the frontend gate and the
backend gate.

- [x] 11.1 Verify "Manager runs the report" (rows narrowed to the test's own brand), "Sales does not see the report"
      and "Max price on the Products list" (narrowed by the test's SKU prefix) in both viewport projects, on the shared
      smoke database.

## 12. Integration

- [x] 12.1 Run `openspec validate add-sql-queries --strict`, the backend gate with `KARU_TEST_POSTGRES` set (no
      PostgreSQL test skipped) and the frontend gate on the merged branch. Verify all pass.
- [x] 12.2 By hand, the Phase 4 gate for this stage: start the sample on SQLite and on PostgreSQL
      (`--datasource postgres`), run the report with Min price from the browser as manager.dev and see it refused for
      sales.dev; rename a column alias in a `.sql` file and see startup stop with KARU713; put a `DELETE` statement in a
      `.sql` file and see `karu validate` fail with KARU327. Record the commands and results in the group report.
- [x] 12.3 Walk the review focus of the phase-4 plan: parameter values reaching SQL text; writes or multiple
      statements through the read-only session on either dialect; a sql query skipping the row filter without
      `unfiltered: true`; sql queries readable without an explicit permission; date and decimal parameter conversion
      on both dialects; signed Int64 thresholds without stored Int32 narrowing; nonzero submillisecond datetime
      refusal with 422; the row cap; the parameter form accepting what the server refuses; reference-target error
      wording from targetLabel metadata (boundary decisions approved during apply). Verify each by a named test
      or a recorded manual check.
