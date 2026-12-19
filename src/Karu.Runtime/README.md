# Karu.Runtime

ASP.NET Core host. Endpoints:

- `GET /api/metadata`: the effective UI, the computed defaults merged with the features' `<feature>.ui.yaml`
  overrides (ADR-0007; a declared page has `isDefault: false`), computed for the caller's roles (pages, navigation,
  create actions and `recordActions` it may use). The body is serialised once per sorted role set and cached, so callers
  with the same roles get the same bytes; without roles there is one body.
  Approvals add two computed defaults (no UI YAML keyword): the platform page `karu.MyApprovals` (template
  `approvals`, route `approvals`, no `entity`, data from `/api/approvals/pending`) with a navigation group `Approvals`
  after every feature group, for a caller who holds the role of some approval role step, when any step uses a resolver,
  or for an unrestricted caller; and an `approvals` block (definitions with step labels, the Approve/Reject decisions
  with an optional `comment` input of at most 2000 characters, status labels and column labels) on every detail page
  whose entity has an approval definition, for every reader of that page. The start route stays the first feature
  item. The sample also declares a notification rule, so every caller gets the page `karu.MyNotifications` (before
  `karu.MyApprovals`, no navigation item) and the `notifications` block (see Notifications below).
  `karu ui samples/backoffice --user manager.dev` prints the same body as the runtime for that user apart from
  `modelCommit` (`karu.MyNotifications` then `karu.MyApprovals` as the last pages, the group `Approvals` last,
  `ProductDetail` with `approvals`); `--user warehouse.dev` has the approvals block and `karu.MyNotifications` as its
  last page but no `Approvals` group, and
  `karu ui samples/backoffice catalogue` prints the feature's detail blocks without the platform pages and group;
  `karu ui samples/backoffice customers` prints `CustomerList`, `CustomerCreate` and `CustomerDetail` (value fields and
  the `addresses` collection, no page for the child entity). A Manager's navigation is `Catalogue`, `Customers`,
  `Approvals`; `warehouse.dev` and `finance.dev` cannot read customers and see no `Customers` group.
- `GET|POST /api/data/{feature}/{Entity}`: list (`page`, `size`, `sort`, `dir`) and create. A reference is listed as
  `{ "id", "display" }` and posted as the referenced record's integer id. A state field (one with a state machine) is
  not in a create or update body (422 `readOnly`, "<Label> changes only through commands."); a new record starts at
  its `default`.
- `GET|PUT|DELETE /api/data/{feature}/{Entity}/{id}`: read, update and delete one live record. `GET` returns 200 with
  the record in the shape of a list item. `PUT` takes every declared field except state fields, with the create rules
  (a field left out becomes null, `required` still applies; a body `id` or `deletedAt` is a 422), keeps the stored
  state and returns 200 with the stored record; while the entity's `readonlyWhen` holds (or an explicit `kind: update`
  command's `availableWhen` does not) it is 409 `notAvailable`. `DELETE` soft-deletes and returns 204 with no body; it
  is 409 `notAvailable` when an explicit `kind: delete` command's `availableWhen` is false, and 409 `referenced` (one
  error per referencing entity, "Brand Lumina is used by 2 Products.") while live records of any entity reference it.
  An id that is not a positive whole number, or has no live record (never created or soft-deleted), is 404
  `{"errors":[{"field":null,"code":"notFound","message":"catalogue/Product 7 was not found."}]}`, and nothing is
  written. Field errors are 422, a body that is not JSON is 400 (`malformedJson`).
- `POST /api/command/{feature}/{Command}/{id}`: runs a custom command (a `transition` and/or `sets`) on one live
  record. `feature` is the folder name. The body is a JSON object of the command's `input` values; an empty body
  counts as `{}`. 200 with the stored record; 404 for an unknown command (also a `kind` command, which runs as its
  standard action) or record (`Product 999 was not found.`); 409 `notAvailable` when the state is not a `from` state
  or `availableWhen` is false (`Publish product is not available for Product 7 in state Active.`); 422 for input
  errors (`required`, `unknownField`, `maxLength`, ...); 400 for a body that is not JSON.
- `GET /api/query/{feature}/{Query}`: a named query (`page`, `size`, `sort` limited to the selected paths, `dir`),
  `{ items, total, page, size }` with path keys such as `brand.name`. It ignores `f`.
- `GET /api/list/{feature}/{Page}`: the grid query of a list page declared in `<feature>.ui.yaml`, answered like the
  query endpoint, plus repeated user filters `f=<path>:<op>:<value>` (split at the first two colons, ANDed with the
  query's `where`). The path must be one of the page's `userFilters` and the op one its type offers; a reference takes
  an id, `isNull` takes `true`/`false`. Invalid filters are 400 with field `f` and code `filterSyntax`,
  `filterNotAllowed`, `filterOp` or `filterValue`. A page without a declared grid (a computed page such as
  `BrandList`) is 404 `Unknown list page 'catalogue/BrandList'.` One `view=<View>` names a view the page declares
  (`views:` in the UI file); its condition is ANDed with the query's `where` and the `f` filters, after the live-record
  rule, so a view only narrows (paging, sort and totals as without it). An empty `view=` is no view. A view needs no
  permission of its own: the 404 page check and the 403 read check come first, then the view. A repeated `view` is 400
  `{"field":"view","code":"viewRepeated","message":"Give at most one view; this request names 2."}`; an undeclared one
  is 400 `unknownView`, `Unknown view 'Drafts' of list page 'catalogue/ProductList'. Views: DraftProducts,
  ActiveProducts, DiscontinuedProducts.` or `List page 'catalogue/BrandList' declares no views.` No query runs on
  either error. See [Views](#views).
- `GET /api/lookup/{feature}/{Entity}`: live records as `{ items: [{ id, display }], total }` for pickers (`q`, `size`).
- `GET|POST|DELETE /api/session`: the development session (see [Development identity](#development-identity)).
- Optional static web root with SPA fallback.

Every `/api/` response carries `X-Karu-Model-Commit`. A model that declares `roles` in `app.yaml` runs with access
checks on: every `/api/` request other than `/api/session` without a signed-in user is 401
`{"errors":[{"field":null,"code":"unauthenticated","message":"Sign in to use this application."}]}`, including
`/api/metadata`. A model without roles runs with access checks off and logs the warning
`the model declares no roles: access checks are off` at startup.

Permissions (access checks on): every endpoint first resolves its entity, query, page or command (404 when unknown),
then checks the caller's roles before it parses the id or body or touches a record, so a caller without permission
gets 403 and cannot probe which ids exist. List, read, query, list page and lookup need `read` on the entity (the
query's or page's source entity, the lookup's target), create `create`, update `update`, delete `delete`, and a
command its own permission list. A refusal is 403
`{"errors":[{"field":null,"code":"forbidden","message":"Your roles do not allow update on Product."}]}` (the action is
read, create, update, delete or the command label, e.g. `Publish product`).

Per-record actions: every record and row of `/api/data` lists, `/api/list` rows, the record `GET`, the `POST` and `PUT`
responses and the command response ends with `"_actions"`, the actions the caller may run on it now: `update`,
`delete`, then the entity's command names in declaration order, each listed only when the roles, the `from` states,
`availableWhen` and (for `update`) `readonlyWhen` allow it. `delete` is listed without the reference check, which runs
on the delete itself. `/api/query` rows and lookup items have no `_actions`. Without roles every standard action is
listed (`["update","delete"]` plus the available commands).

Options (argument, else environment): `--model`/`KARU_MODEL` (required), `--datasource`/`KARU_DATASOURCE` (a name
from `infra/datasources.yaml`, default `default`), `--database`/`KARU_DATABASE` (SQLite file override; refused for a
postgresql data source), `--web-root`/`KARU_WEB_ROOT`, `--identity`/`KARU_IDENTITY` (`dev` or `oidc`, see [Which identity runs](#which-identity-runs)), `--urls`; `KARU_MODEL_COMMIT` overrides the Git lookup.
Exit codes: 2 = bad options, model errors, data source selection errors (unknown name, unset connection variable,
`--database` on postgresql), `infra/identity.yaml` declaring `devIdentity` outside Development, an identity choice the model does not allow, or a provider setting without a value, 3 = migration status problems, including a data source that cannot be reached (run
`karu migrate` / `karu migrations add`). The startup log names the data source and its dialect.

## Query parameters and sql queries

Both `GET /api/query/{feature}/{Query}` and `GET /api/list/{feature}/{Page}` accept query parameters as
`p.<name>=<value>`, for example `?p.maxPrice=250.00`. Names are case-sensitive and must be declared in the query's
`params`. Values are bound as database parameters, never interpolated into SQL. An empty value counts as absent.
For a YAML query, omitting an optional parameter removes the comparisons using it; for a sql query, an omitted
optional parameter is bound as a typed NULL, which the developer's SQL must handle.

Parameter forms are strings as supplied, signed whole numbers (`-12`), decimals without grouping or exponents
(`12.50`), `true` or `false`, dates (`2026-01-31`), date-times with a zone (`2026-01-31T09:30:00Z` or an offset,
converted to UTC), and positive whole-number reference ids. Ranges: whole numbers and reference ids are signed
Int64 (ids at least 1), whether or not the compared field is a narrower stored int; decimals must fit .NET `decimal`;
a date-time is converted to UTC first and must lie within years 0001 to 9999 and carry no non-zero digit past the
millisecond (`.0010000` is accepted, `.0005` is refused with `paramInvalid`; the database stores milliseconds). The page
metadata of a `ref` parameter carries `targetLabel` (`{key, text}` of the target entity) so the form can word the
invalid-id message as the server does, even when the caller may not read the target and gets no `lookup`. Errors have the normal `{ errors: [...] }` envelope
with `field: "p.<name>"`:

| Status | Code | Message example |
| --- | --- | --- |
| 400 | `unknownParam` | `Unknown parameter 'minPrice' of query AllProducts. Parameters: maxPrice.` |
| 400 | `paramRepeated` | `Give p.maxPrice once; this request gives it 2 times.` |
| 422 | `paramRequired` | `Min price is required.` |
| 422 | `paramInvalid` | `Max price needs a number such as 12.50.` |

An undeclared name on a query with no parameters says `The query has no parameters.` instead of listing names.
Unknown or repeated parameters are reported without value errors. For YAML queries, sort, paging, filter and other
400 errors take precedence over missing or invalid values: an answer is 422 only when every error is
`paramRequired` or `paramInvalid`. The existing entity-read permission check comes before parameter validation.

A developer sql query uses the same two endpoints (the list endpoint requires a declared page with a grid on the
query). It checks the query's explicit permission, not read permission on the entities in `reads`; refusal is
403 `forbidden`, `Your roles do not allow running <Label>.`, before checking request parameters. A successful
response contains only `items` and `truncated`, with only the declared column names in each row, for example:

```json
{"items":[{"brand":"Lumina","products":2,"averagePrice":"150.01"}],"truncated":false}
```

The file determines row order; `maxRows` caps the result (default 1000), and `truncated` is true if more rows existed.
There is no total, pager or `_actions`. Any presence of `page`, `size`, `sort`, `dir`, `f` or `view`, even an empty
value, returns 400 `notSupported` at that parameter before parameter-value validation. The message is
`<name> does not apply to a sql query: <Feature>.<Query> orders its rows in its SQL and returns at most <maxRows> rows.`

A database or result-conversion failure returns 500
`{"errors":[{"field":null,"code":"sqlQueryFailed","message":"Query <Feature>.<Query> failed."}]}`.
The runtime logs the query and failing result column when known. If any `p.` key is supplied, a database failure
uses a value-free diagnostic with its SQLSTATE or numeric provider error code, not the original message or exception
object: database text can echo normalized or transformed input. Without supplied parameters, the original database
message is retained. Conversion failures always use a value-free diagnostic. Database details are not sent in the
response.

At startup, after migration status is checked and before platform initialization, every sql query's active-dialect
file is prepared in a read-only session without executing it. Missing or undeclared result column names, including
case differences, or an error preparing the statement stop startup with exit 2 and KARU713 positioned at the YAML
query's `columns` key. The diagnostic names the `.sql` file and its line when the provider supplies one. Quote
camelCase aliases on PostgreSQL (`AS "averagePrice"`) to avoid lower-case folding. Models without sql queries keep
their existing startup path.

## Writing sql queries

A sql query is developer-written SQL for a report the YAML queries cannot express (grouping, counting, joins beyond
reference paths). The sample's `BrandSummary` is the model to copy: `samples/backoffice/features/catalogue/`.

```yaml
# catalogue.app.yaml
queries:
  BrandSummary:
    sql: BrandSummary
    params:  { minPrice: { type: decimal, required: true } }
    columns: { brand: string, products: int, averagePrice: { type: decimal, scale: 2 } }
    reads: [Product, Brand]
    unfiltered: true
permissions:
  BrandSummary: [Manager]
```

```yaml
# catalogue.ui.yaml: the report page, last in the Catalogue navigation group
pages:
  BrandSummaryReport:
    template: list
    grid: { query: BrandSummary, columns: [brand, products, averagePrice] }
```

`BrandSummary.sqlite.sql` and `BrandSummary.postgresql.sql` (identical text today) sit next to the feature file:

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

Rules, in the order a developer meets them:

- **One file per dialect.** `<File>.<dialect>.sql` for every dialect `infra/datasources.yaml` declares (`sqlite`,
  `postgresql`); a missing file is KARU327 at load. Each file holds exactly one statement that starts with `SELECT` or
  `WITH`; the model loader checks every declared dialect's file, not only the one you run.
- **Parameters are `@name`.** Each declared `params` entry must appear in the file and each `@name` must be declared.
  Dapper binds them as database parameters; nothing is written into the SQL text. An optional parameter left out is
  bound as a typed NULL, so write `(@maxPrice IS NULL OR p."price" <= @maxPrice)` for it. `minPrice` above is required, so
  the API answers 422 `paramRequired` without running the SQL.
- **Quote camelCase aliases.** PostgreSQL folds an unquoted alias to lower case (`AS averagePrice` returns
  `averageprice`), which fails the column check. Write `AS "averagePrice"` in both dialects; quoted names are exact on
  SQLite too.
- **Soft delete is yours.** The platform never rewrites a sql query (ADR-0022). Add `"deleted_at" IS NULL` for every
  soft-deletable table you read, as the sample does for `catalogue_brand` and `catalogue_product`; without it deleted
  rows are counted. Row filters are not applied either (ADR-0018): `unfiltered: true` is required when `reads` names an
  entity with a `rowFilter` (Product has `ProductsForRole`), and it is an error on a query that reads none.
- **`reads` lists every entity table the SQL names** (qualified as `<Feature>.<Entity>` across features). Platform
  `karu_` tables are refused by name. This is a lexical check: tables reached through database views or functions
  are not seen.
- **Permission.** A sql query is deny by default: `permissions` needs `<Query>: [<roles>]` (KARU823 without it), and the
  roles must be declared in `app.yaml` (`infra/identity.yaml` assigns them to dev users). The sample's
  `BrandSummary: [Manager]` means Sales, Warehouse and Support get 403 `forbidden` and do not see the report in the
  navigation. Permissions on the entities in `reads` are not consulted.
- **`columns`** names the result columns in order and their types (`string`, `int`, `decimal` with optional `scale`,
  default 2, `bool`, `date`, `datetime`). Each value is converted by its declared type, so SQLite's REAL and
  PostgreSQL's numeric both come out as `"150.01"`. **`maxRows`** (default 1000, at most 10000) caps the rows returned
  and sets `truncated: true`; it does not limit rows scanned. Order rows in the SQL (`ORDER BY b."name", b."id"`); text
  columns are `COLLATE "C"` on PostgreSQL, so ordering by a column matches SQLite's byte order. There is no paging,
  sorting, user filter or view.
- **Startup check.** After the migration check the runtime prepares the active dialect's file without running it and
  compares the result column names with `columns` (names only, not types). A difference stops startup with exit 2,
  KARU713, naming the `columns` key and the `.sql` file. A wrong type shows at run time as 500 `sqlQueryFailed`; the
  failing column is named in the log, not in the response.
- **Read-only.** The SQL runs in a read-only session: a SQLite read-only connection with `query_only`, a PostgreSQL
  `READ ONLY` transaction on a second data source with `default_transaction_read_only=on`. A write fails the run with
  `sqlQueryFailed`. A read-only transaction does not stop functions with effects outside the database (`dblink`,
  `pg_terminate_backend`): run Karu on PostgreSQL with a least-privilege database role.
- **SQLite averages are REAL.** `AVG` and `SUM` of a decimal column on SQLite are floating point (ADR-0003), so an
  average that lands on a half cent can round differently from PostgreSQL. The sample's 150.01 does not.

The YAML list `AllProducts` of the same sample shows the other half: `params: { maxPrice: { type: decimal } }` with
`where: { field: price, op: le, value: { param: maxPrice } }`; `?p.maxPrice=250` narrows the Products list and leaving it
out lists every live product the caller may read. The API is under "Query parameters and sql queries" above.

## Recreate the development database (change add-references-and-queries)

The sample's migrations were regenerated as `0001_create_catalogue.sql` (Brand, Category, Product with references
and `deleted_at`). A database built from the walking skeleton's `0001_create_product.sql` is refused at startup and
by `karu migrate`. Delete it and migrate again:

```bash
export PATH=$HOME/.dotnet:$PATH
rm -f samples/backoffice/data/backoffice.db
dotnet run --project src/Karu.Cli -- migrate samples/backoffice
```

## Hand verification

Run against a temp copy so the repository stays clean. The sample declares roles and `infra/identity.yaml`
(change add-commands-and-state-machines), so it runs in Development and every call but `/api/session` needs a signed-in
dev user (here `manager.dev`, kept in a cookie jar). Product bodies carry no `status`: a new product is Draft and
starts the sample's `ProductApproval` (change add-approvals-engine). `PublishProduct` is `[System]`: nobody runs it
directly; it runs only after ManagerReview and then FinanceReview approve, through the browser or approval API.
Sign in manager.dev and finance.dev with `POST /api/session` before creating products: only persisted users
are assigned. Manager approval leaves Draft with Finance pending; Finance approval publishes. Missing eligible
users refuse creation or step activation with `approvalUnavailable` and roll back that transaction.

```bash
export PATH=$HOME/.dotnet:$PATH
T=$(mktemp -d) && cp -r samples/backoffice $T/backoffice && rm -rf $T/backoffice/data
dotnet run --project src/Karu.Cli -- migrate $T/backoffice
dotnet run --project src/Karu.Runtime -- --model $T/backoffice --environment Development --urls http://localhost:5180   # separate terminal

curl -si -c $T/jar -X POST localhost:5180/api/session -H 'content-type: application/json' -d '{"user":"manager.dev"}'
curl -si -c $T/finance -X POST localhost:5180/api/session -H 'content-type: application/json' -d '{"user":"finance.dev"}'
curl -si -b $T/jar localhost:5180/api/metadata
curl -si -b $T/jar -X POST localhost:5180/api/data/catalogue/Brand -H 'content-type: application/json' -d '{"name":"Lumina"}'
curl -si -b $T/jar -X POST localhost:5180/api/data/catalogue/Category -H 'content-type: application/json' -d '{"name":"Televisions"}'
curl -si -b $T/jar -X POST localhost:5180/api/data/catalogue/Product -H 'content-type: application/json' \
  -d '{"sku":"TV-55-OLED","name":"55\" OLED TV","brand":1,"category":1,"price":"1299.00","warrantyMonths":24}'
curl -si -b $T/jar -X POST localhost:5180/api/command/catalogue/PublishProduct/1   # 403: [System] only
curl -si -b $T/jar localhost:5180/api/approvals/pending
curl -si -b $T/jar -X POST localhost:5180/api/approvals/1/decision -H 'content-type: application/json' \
  -d '{"decision":"Approved","comment":"Ready"}'
curl -si -b $T/jar localhost:5180/api/data/catalogue/Product/1   # still Draft
curl -si -b $T/finance localhost:5180/api/approvals/pending
# On this empty copy Finance's assignment is 2; use the actual assignmentId returned by pending in your app.
curl -si -b $T/finance -X POST localhost:5180/api/approvals/2/decision -H 'content-type: application/json' \
  -d '{"decision":"Approved","comment":"Finance ready"}'
curl -si -b $T/jar localhost:5180/api/approvals/record/catalogue/Product/1
curl -si -b $T/jar localhost:5180/api/data/catalogue/Product/1
curl -si -b $T/jar 'localhost:5180/api/data/catalogue/Product?sort=brand'
curl -si -b $T/jar localhost:5180/api/query/catalogue/ActiveProducts
curl -si -b $T/jar 'localhost:5180/api/lookup/catalogue/Brand?q=lum'
curl -si -b $T/jar localhost:5180/api/nope        # 404 with { "errors": [...] }
curl -si localhost:5180/api/data/catalogue/Product   # no cookie: 401 unauthenticated
```

Expected: the sign-in is 200 with `"user":{"name":"manager.dev","roles":["Manager","Sales"]}`; metadata 200 with
`modelCommit`; Brand and Category POST 201 with id 1; Product POST 201 with `"brand":{"id":1,"display":"Lumina"}`,
`"price":"1299.00"`, `"status":"Draft"` and `"_actions":["update"]`; the direct PublishProduct 403; the pending list
one item with `"assignmentId":1`, `"definition":"Catalogue.ProductApproval"`, `"recordId":1`,
`"stepName":"ManagerReview"` and `"display":"55\" OLED TV"`; the decision 200
`{"assignmentId":1,"requestId":1,"status":"Pending"}`, with Product still Draft and FinanceReview Active.
Finance sees its own pending assignment; its decision returns Approved and completes publication.
The record approvals API then returns one Approved request whose
`ManagerReview` and `FinanceReview` steps are Approved; manager.dev retains comment Ready and finance.dev
retains Finance ready, each with `canDecide:false`;
the product read `"status":"Active"`; the list holds that product; the query returns
`{"items":[{"id":1,"sku":"TV-55-OLED",...,"brand.name":"Lumina",...}],"total":1,"page":1,"size":20}`; the lookup
returns `{"items":[{"id":1,"display":"Lumina"}],"total":1}`; `/api/nope` is 404 with the error body; the call
without a cookie is 401. Every response carries `X-Karu-Model-Commit` (`unknown` for a copy outside Git).

In the browser (`cd web && npm run build`, then run the runtime with `--web-root $PWD/web/dist/karu-web/browser` (an absolute path: `dotnet run` resolves relative paths against the project folder), or
`npx playwright test e2e/smoke.spec.ts e2e/sample-two-step.spec.ts` which does this through `e2e/serve.sh`):
first sign in as finance.dev once to persist its eligibility, then sign in as `manager.dev`, create a
product, open **My approvals** in the `Approvals` navigation group, follow the row's record link, and choose
**Approve** (or **Reject**) on your own assignment in the product's **Approvals** list; the dialog takes an optional
comment of at most 2000 characters. Manager approval leaves Draft. Sign in as finance.dev, open My approvals,
and approve FinanceReview to publish; Finance can read the Active product but has no Product write permission.
Either review can reject, leaving Draft and retaining its comment in the list and audit. `warehouse.dev` sees the Approvals list of a product but no My approvals item and no decision buttons.

Rejecting instead (`{"decision":"Rejected","comment":"Not ready"}`) runs the `[System]` `RejectPublication`, whose
handler changes nothing: the product stays Draft and the comment is kept in the approval audit
(`karu_approval_audit`). There is no resubmit: an ordinary edit of a rejected Draft product does not start a new run.
A stuck run (approver gone, role revoked, or deployed under another model commit, which makes decisions 409
`modelChanged`) is cancelled by soft-deleting the product as `admin.dev`; neither completion command runs.

### Customers: children and value objects (change add-children-and-value-objects)

The sample's `customers` feature (no UI file) is an aggregate: `Customer` has a value field `billing` (the `Address`
value object, stored as `billing_*` columns) and a child collection `addresses` of `CustomerAddress` rows, each with
its own `address`. The children travel inside the customer's body: `POST` and `PUT` take the whole `addresses` array
(items without `id` are inserted, items with `id` updated, omitted ones soft-deleted, a `PUT` without the key leaves
them alone), and a read returns them ordered by id before `_readOnly` and `_actions`. List rows carry no collection.
`BlockCustomer` (Manager) moves a customer to Blocked and sets `blockReason`; while Blocked, `readonlyWhen` makes the
collection read-only: the record carries `"_readOnly":["addresses"]` and a `PUT` with a changed `addresses` array is
409 `notAvailable`, while an unchanged array or no key saves. Deleting needs Admin and soft-deletes the customer and
its live addresses with one `deleted_at`. Start the runtime on a temp copy as in
[Hand verification](#hand-verification) (`karu migrate` applies 0001 to 0005), then:

```bash
J='content-type: application/json'
curl -si -c $T/jar -X POST localhost:5180/api/session -H "$J" -d '{"user":"manager.dev"}'
curl -si -b $T/jar -X POST localhost:5180/api/data/customers/Customer -H "$J" \
  -d '{"number":"C-1001","name":"Acme","email":"acme@example.test","billing":{"line1":"1 Main St","city":"Berlin","postalCode":"10115","country":"DE"},"addresses":[{"label":"Home","address":{"line1":"2 Side St","city":"Hamburg","postalCode":"20095","country":"DE"},"preferred":true},{"label":"Office","address":{"line1":"3 Dock Rd","city":"Bremen","postalCode":"28195","country":"DE"}}]}'
curl -si -b $T/jar localhost:5180/api/data/customers/Customer/1
curl -si -b $T/jar -X POST localhost:5180/api/command/customers/BlockCustomer/1 -H "$J" -d '{"reason":"Fraud check"}'
curl -si -b $T/jar -X PUT localhost:5180/api/data/customers/Customer/1 -H "$J" \
  -d '{"number":"C-1001","name":"Acme","email":"acme@example.test","billing":{"line1":"1 Main St","city":"Berlin","postalCode":"10115","country":"DE"},"addresses":[]}'
curl -si -b $T/jar localhost:5180/api/data/customers/Customer
curl -si -b $T/jar -X DELETE localhost:5180/api/data/customers/Customer/1
curl -si -c $T/jar2 -X POST localhost:5180/api/session -H "$J" -d '{"user":"admin.dev"}'
curl -si -b $T/jar2 -X DELETE localhost:5180/api/data/customers/Customer/1
curl -si -b $T/jar2 localhost:5180/api/data/customers/Customer/1
```

Expected: the create is 201 with `"billing":{"line1":"1 Main St","line2":null,"city":"Berlin",...}`, `"status":"Active"`,
`"segment":"Consumer"`, `"taxNumber":null` and two `addresses` with ids 1 and 2; the read is the same body with `"_actions":["update","BlockCustomer"]`;
the block is 200 with `"status":"Blocked"`, `"blockReason":"Fraud check"`, `"_readOnly":["addresses"]` and
`"_actions":["update","UnblockCustomer"]`; the `PUT` removing the addresses is 409
`{"errors":[{"field":"addresses","code":"notAvailable","message":"Addresses of Customer Acme cannot be changed now."}]}`;
the list holds the customer without `addresses`; the Manager's delete is 403 `forbidden` (Delete is `[Admin]`); the Admin's
delete is 204 and the read after it 404. In the browser the customer form shows the billing address as one group of
fields and the addresses as a grid (cards on a phone); after Block the grid turns read-only and the other fields stay
editable (`npx playwright test e2e/smoke.spec.ts -g customer`).

Field conditions on the sample (change add-conditions-audit-row-filter): `Customer.taxNumber` is `requiredWhen: { segment: Business }`.
With the same session and body, add `"segment":"Business"` to the create: it is 422
`{"errors":[{"field":"taxNumber","code":"required","message":"Tax number is required."}]}` and nothing is stored; with
`"taxNumber":"DE123456789"` it is 201 and the body carries `"taxNumber":"DE123456789"`. `Product.price` is
`readonlyWhen: { status: Active }`: a `PUT` of a Draft product with a new price is 200, and the same `PUT` of an Active
product is 409 `notAvailable` at `price` ("Price of Product ... cannot be changed now."), while `RepriceProduct` still
changes the price. The sample's row filter `ProductsForRole` hides Draft products from everyone but a Manager: a Sales user
(`sales.dev`) gets 404 for a Draft product by id and an empty `/api/data/catalogue/Product` list, `manager.dev` sees it.

### Records by id and list pages

Use a model with a UI file, for example the test fixture `tests/Karu.Runtime.Tests/fixtures/catalogue-ui` (the sample
plus `features/catalogue/catalogue.ui.yaml`, whose `ProductList` runs query `AllProducts` with
`userFilters: [sku, name, brand, category, status]`, and no roles or state machine, so no cookie and `status` is a plain
field). Copy, migrate and start it as above (`cp -r tests/Karu.Runtime.Tests/fixtures/catalogue-ui $T/backoffice`),
create Lumina, Televisions and TV-55-OLED with the POSTs above without `-b $T/jar` and with `"status":"Active"` in the
product body, then:

```bash
curl -si localhost:5180/api/data/catalogue/Product/1
curl -si -X PUT localhost:5180/api/data/catalogue/Product/1 -H 'content-type: application/json' \
  -d '{"sku":"TV-55-OLED","name":"55\" OLED TV","brand":1,"category":1,"price":"1199.00","warrantyMonths":24,"status":"Active"}'
curl -si -X PUT localhost:5180/api/data/catalogue/Product/1 -H 'content-type: application/json' \
  -d '{"sku":"TV-55-OLED","brand":1,"category":1,"price":"1199.00","warrantyMonths":24,"status":"Active"}'
curl -si localhost:5180/api/data/catalogue/Product/999
curl -si 'localhost:5180/api/list/catalogue/ProductList?f=sku:startsWith:tv&f=status:eq:Active'
curl -si 'localhost:5180/api/list/catalogue/ProductList?f=brand:eq:1'
curl -si 'localhost:5180/api/list/catalogue/ProductList?f=price:lt:100'
curl -si localhost:5180/api/list/catalogue/BrandList
```

Expected: the read is 200 with `"id":1`, `"price":"1299.00"` and `"brand":{"id":1,"display":"Lumina"}`; the first PUT
is 200 with `"price":"1199.00"`; the PUT without `name` is 422 with `{"field":"name","code":"required",...}`; product
999 is 404 with message `catalogue/Product 999 was not found.`; both filtered lists return
`{"items":[{"id":1,"sku":"TV-55-OLED",...,"brand.name":"Lumina",...,"price":"1199.00","status":"Active"}],"total":1,"page":1,"size":20}`;
`price:lt:100` is 400 with code `filterNotAllowed` and message
`Filter 'price' is not allowed; allowed filters: sku, name, brand, category, status.`; `BrandList` is 404 with
`Unknown list page 'catalogue/BrandList'.`

## Development identity

### Which identity runs

`infra/identity.yaml` may declare `devIdentity`, a `provider` (OpenID Connect), or both. One identity runs, chosen by
`--identity dev|oidc`, else `KARU_IDENTITY`; without a choice the runtime runs `dev` when `devIdentity` is declared, else
`oidc` when a `provider` is, else none (access checks off for a model without roles). Only the running identity's
endpoints and schemes exist. When `oidc` runs, `authority`, `clientId` and `clientSecret` are resolved at startup like
connector settings (configuration keys; the environment; in Development the user secrets store `karu-<model name>` for
secrets) and the provider's values are not read when `dev` runs. Exit 2 with these lines on stdout/stderr:

| Case | Message |
| --- | --- |
| unknown value | `--identity takes dev or oidc, not 'saml'.` |
| `oidc` without a `provider` | `--identity oidc needs a provider in infra/identity.yaml.` |
| `dev` without `devIdentity` | `--identity dev needs devIdentity in infra/identity.yaml.` |
| `dev` outside Development | `--identity dev runs in Development only.` |
| `devIdentity` declared outside Development | the `infra/identity.yaml declares devIdentity, ...` line below |
| a model with roles, outside Development, without a `provider` | `The model declares roles, so outside Development infra/identity.yaml must declare a provider.` |
| a provider setting without a value | KARU709 at the lookup in `infra/identity.yaml`, e.g. `provider needs 'clientSecret' from the environment variable KARU_OIDC_CLIENT_SECRET, which is not set; set it in the environment, or in Development run dotnet user-secrets set KARU_OIDC_CLIENT_SECRET <value> --id karu-backoffice.` or `provider needs 'authority' from the configuration key Identity:Authority, which has no value; set it in configuration, e.g. the environment variable Identity__Authority.` (never a value) |
| `claimMapping` without a matching class | KARU934 at `claimMapping`, e.g. `No class MapGroups deriving from IdentityAdapter is in the extension projects.` |

The provider's sign-in (`/auth/sign-in`, the session cookie) is described in "Sign-in with an OpenID Connect provider" below.

### Platform initialization and persisted approvers

After the existing application-migration and environment gates pass, the runtime automatically applies its versioned
platform migrations and synchronizes entity/approval registries in the same locked initialization transaction. This
does not apply application migrations: run `karu migrate` separately after model changes. Registry history is retained;
registry `renamedFrom` hints preserve registry identity only and never rename an application table. A registry collision
or failed platform initialization aborts startup with exit 3 and rolls back the initialization transaction.

Development users are persisted only by a successful `POST /api/session`. The store uses subject `dev:<exact-name>`,
sets display name to the configured name, leaves email null, preserves ID/first-seen time on later sign-ins, refreshes
last-seen time, and replaces the user's stored roles (`karu_user_role`) with the roles configured for that user, in one
transaction before the cookie is issued. `GET /api/session`, user enumeration, logout, and approval/list reads do not provision identities. Users
must sign in at least once before they can be assigned as approvers. Cookies issued before platform identity storage was
introduced must sign in again; they are not implicitly provisioned. If persistence fails, sign-in returns an error and
does not issue a cookie. Everything that looks users up by role (approval assignment, escalation, notification recipients,
deciding an approval) reads the roles stored at the user's latest sign-in; ordinary permissions of a dev user still read
`infra/identity.yaml` on every request. **After editing `infra/identity.yaml`, sign in again** (one `POST /api/session` per
dev user): a dev cookie set without signing in no longer gives approval rights.

`infra/identity.yaml` declares `devIdentity.users`, each with a `name` and its `roles`. It is for development only:
the runtime refuses to start with exit 2 unless the environment is Development, printing
`infra/identity.yaml declares devIdentity, which is for development only; start the runtime with --environment
Development (or ASPNETCORE_ENVIRONMENT=Development)`. A signed-in dev user is the cookie `karu_dev_user` (its value is
the user name; HttpOnly, SameSite=Strict, Path=/), read by authentication scheme `KaruDev`. The cookie is not signed:
anyone can pick any dev user, which is the point of a development identity.

- `GET /api/session`: `{ "accessChecks", "identity": "dev" | "oidc" | null, "user": { "name", "roles" } | null, "devUsers": [{ "name", "roles" }] }`;
  `devUsers` is empty unless the dev identity runs. A model without roles gives `{"accessChecks":false,"identity":null,"user":null,"devUsers":[]}`.
- `POST /api/session` with `{ "user": "<name>" }`: sets the cookie and returns the same shape. An unknown name is 422
  `{"errors":[{"field":"user","code":"unknownUser",...}]}`; 404 `notFound` when the dev identity does not run (no `devIdentity`, or `--identity oidc`), with no cookie.
- `DELETE /api/session`: clears the cookie, 204.

Run the test fixture `tests/Karu.Runtime.Tests/fixtures/catalogue-access` (the catalogue with the pilot roles,
permissions and six dev users) in Development and sign in with curl, keeping the cookie in a jar:

```bash
export PATH=$HOME/.dotnet:$PATH
T=$(mktemp -d) && cp -r tests/Karu.Runtime.Tests/fixtures/catalogue-access $T/backoffice
dotnet run --project src/Karu.Cli -- migrate $T/backoffice
dotnet run --project src/Karu.Runtime -- --model $T/backoffice --environment Development --urls http://localhost:5180   # separate terminal

curl -si localhost:5180/api/data/catalogue/Product                     # 401 unauthenticated
curl -si localhost:5180/api/session
curl -si -c $T/jar -X POST localhost:5180/api/session -H 'content-type: application/json' -d '{"user":"manager.dev"}'
curl -si -b $T/jar localhost:5180/api/session
curl -si -b $T/jar localhost:5180/api/data/catalogue/Product
curl -si -X POST localhost:5180/api/session -H 'content-type: application/json' -d '{"user":"boss.dev"}'
curl -si -b $T/jar -c $T/jar -X DELETE localhost:5180/api/session
curl -si -b $T/jar localhost:5180/api/data/catalogue/Product           # 401 again
```

Expected: the first list is 401 with `{"errors":[{"field":null,"code":"unauthenticated","message":"Sign in to use this
application."}]}`; the session is `{"accessChecks":true,"user":null,"devUsers":[{"name":"sales.dev","roles":["Sales"]},...]}`;
the sign-in is 200 with `"user":{"name":"manager.dev","roles":["Manager","Sales"]}` and
`Set-Cookie: karu_dev_user=manager.dev; path=/; samesite=strict; httponly`; the session with the jar gives the same
user; the list with the jar is 200; `boss.dev` is 422 with code `unknownUser` on `user`; the sign-out is 204 and
expires the cookie, after which the list is 401. Started without `--environment Development` the runtime prints the
refusal above and exits 2.

### My pending approvals

`GET /api/approvals/pending?page=1&size=25` lists only the configured, authenticated,
persisted user's eligible Pending assignments on Active steps of Pending requests.
Sign in successfully with `POST /api/session` first: an old cookie alone is not
provisioned by listing. Anonymous/unconfigured/unpersisted identities get 401
`unauthenticated`, even when ordinary role checks are off and even if paging is bad.

The response has exactly `items`, `total`, `page`, `size`. Every item has exactly:

```json
{"assignmentId":12,"requestId":8,"definition":"Catalogue.ReviewBrand","entity":"Catalogue.Brand","recordId":5,"recordKey":"5","stepName":"Review","requestedAt":"2026-01-02T03:04:05.123Z","modelCommit":"starting-commit","display":"Acme"}
```

Pending items carry `recordId` and, right after it, `recordKey` (the canonical key text). `recordId` is the key in its
JSON form: a number for an integer key (`"recordId":7,"recordKey":"7"`), a string for a uuid or string key
(`"recordId":"EU/WEST","recordKey":"EU/WEST"`); the key text when the entity is gone. Record approvals take the
escaped key in the path (`/api/approvals/record/sales/Depot/EU%2FWEST`).

`display` is the target record's display text (its `name`, else its first string
field, else its id), read in the same snapshot after the page is selected, so totals
and paging are unaffected. No other assignees, their comments or other business
record contents are returned. Items
are ordered by requested time ascending, then assignment ID ascending, including
stable timestamp ties. Page defaults to 1, size to 25, maximum size 100. Total uses
the same ownership/status/current eligibility/live/read filters before pagination;
a page beyond the end is empty while retaining total. Only `page` and `size` are
accepted. Malformed paging returns 400 `invalidPaging` on its field with `Page must
be a positive integer.` or `Size must be an integer between 1 and 100.` Unknown
keys return 400 `unknownParameter` with `Unknown approval query parameter '<name>'.`

Role eligibility uses the active step's stored source/role plus current configured
membership, not caller-supplied roles or the current approval declaration. Resolver
assignments remain frozen selections, not newly interpreted role steps. Later
sign-ins do not enlarge snapshots. Missing/deleted/unreadable targets are excluded.
Removed/changed definitions do not hide eligible history; names come from current
registry identity. Requests from another model commit remain visible with their
starting `modelCommit`; listing never executes old code or attempts completion.

Counts and items are compiled through the neutral SqlKata seam inside one consistent
read snapshot (SQLite deferred transaction, PostgreSQL repeatable read), without
acquiring the approval writer gate or provisioning users. The renderer's My approvals
page (template `approvals`) reads this endpoint. Platform-only completion commands remain
absent from ordinary metadata and per-record actions.

### Approvals on a record

`GET /api/approvals/record/{feature}/{entity}/{id}` returns every approval run on one
live record, newest first (requested time, then request ID, descending), each with
its steps by number and their assignments by ID. It lists runs of every definition
registered for the entity type, including definitions since removed from the model;
`definition` is the current registry name. Names are `karu_user.display_name`.
Nulls are written explicitly; Waiting and Skipped steps have `assignments: []`. The
list is unpaged and the request never writes anything.

```json
{"items":[{"requestId":8,"definition":"Catalogue.ProductApproval","status":"Pending","requestedAt":"2026-11-08T10:00:00.123Z","completedAt":null,"requestedBy":"manager.dev","modelCommit":"3f9c...",
  "steps":[{"stepNo":1,"stepName":"ManagerReview","status":"Active","rule":"any","activatedAt":"2026-11-08T10:00:00.123Z","completedAt":null,
    "assignments":[{"assignmentId":12,"approver":"manager.dev","status":"Pending","comment":null,"decidedAt":null,"canDecide":true}]},
    {"stepNo":2,"stepName":"FinanceReview","status":"Waiting","rule":"any","activatedAt":null,"completedAt":null,"assignments":[]}]}]}
```

Any signed-in reader of the record sees every run, approver, status and comment.
`canDecide` is true exactly when `GET /api/approvals/pending` would list that
assignment for the caller: their own Pending assignment on an Active step of a
Pending request, with the step's stored role among their current configured roles
(or a resolver step). A different starting model commit does not clear it; the
decision then answers 409 `modelChanged`.

Errors, in this order: an unknown feature/entity 404 as `GET /api/data` answers; no
configured, persisted, signed-in identity 401 `unauthenticated` (even with role
checks off; with them on the access gate answers first); no read permission 403
`forbidden` with the data API's message; any query parameter 400
`unknownParameter`; an invalid id or a missing or soft-deleted record 404 with the
data API's record-not-found body. Storage failures are 500 `approvalFailed`.

```bash
curl -s -c jar -H 'Content-Type: application/json' -d '{"user":"manager.dev"}' localhost:5000/api/session
curl -s -b jar localhost:5000/api/approvals/record/catalogue/Product/7
```

### Deciding an approval

`POST /api/approvals/{assignmentId}/decision` with exactly
`{"decision":"Approved"|"Rejected","comment":"..."}`. `comment` is optional and
defaults to the empty string; it is kept byte-for-byte (whitespace included) and may
hold at most 2000 UTF-16 code units. On success the response is 200, sent only after
the decision, step/request progression, the System completion command, its emitted
event subscribers and the approval audit have committed together:

```json
{"assignmentId":12,"requestId":8,"status":"Approved"}
```

`status` is the request status after progression: `Pending` (more approvals needed),
`Approved` or `Rejected`. There is no idempotency token: repeating a settled decision
is 409 `approvalNotPending`, never a second completion. The deciding user needs
ownership, current eligibility (the step's stored role for role steps, a still
configured identity for resolver steps) and read permission on the target, but no
permission on the `[System]` completion command, which stays unrunnable over
`/api/command` for every caller.

Error precedence, each step answered before the next is looked at:

1. 401 `unauthenticated`: no configured, persisted, signed-in identity.
2. 404 `notFound` `Approval assignment was not found.`: invalid, missing and other
   users' assignment IDs give the identical body, before the body is read.
3. 403 `forbidden` `You may not decide this approval.`: owned, but the role was
   revoked or the target is no longer readable.
4. Body: 400 `malformedJson`; 422 `unknownField` on the key (`Unknown approval
   decision field '<name>'.`); 422 `invalidDecision` on `decision` (also when it is
   missing or the body is not an object); 422 `invalidComment` on `comment` (null,
   non-string or longer than 2000).
5. Inside the writer gate: 409 `approvalNotPending` when the assignment, step or
   request has settled or the target left its trigger state or was deleted; 409
   `modelChanged` when the request started under a different model commit (it stays
   Pending; cancel it by an ordinary permitted state exit or delete).
6. Business work: 422 `approvalUnavailable` when a next step lacks eligible signed-in
   approvers, then the completion command's own validation (422), availability (409),
   rule/handler (422) and subscriber (422 `subscriber`) refusals and 500
   `extensionFailed` in their ordinary envelopes.
7. 503 `approvalBusy` after five seconds waiting for the writer gate; 500
   `approvalFailed` `Approval work failed; nothing was committed.` for storage or
   audit failures after rollback.

Every failure rolls back the whole attempt and leaves the assignment Pending, so the
same decision can be retried. Refusals are logged as warnings with method, path and
trace identifier only; `approvalFailed` and `extensionFailed` log the internal cause
server-side. Response bodies never carry SQL, connection strings or extension
exception text.

```bash
curl -s -c jar -H 'Content-Type: application/json' -d '{"user":"manager.dev"}' localhost:5000/api/session
curl -s -b jar localhost:5000/api/approvals/pending
curl -s -b jar -H 'Content-Type: application/json' -d '{"decision":"Rejected","comment":"Not ready"}' \
  localhost:5000/api/approvals/12/decision
```

### Approval lifecycle and model upgrades

For a model declaring approvals, creating into a default trigger state or genuinely
entering that state starts its matching definitions in declaration order. The hooks
run inside the same root write transaction, before emitted events, including writes
from subscribers and System completion commands. Eligible approvers must already
have signed in. A new request also requires a persisted initiating user; an old dev
cookie alone does not provision one. A failed activation or all-skipped completion
rolls back the triggering record write and all platform/subscriber/audit effects.

Unchanged-state updates do not retrigger approvals. Startup does not backfill
existing records already in a trigger state. There is no automatic resubmit policy;
a genuinely fresh entry can start a new run after the prior run has settled.
Leaving a request's stored trigger state or soft-deleting its record cancels its
Pending work without executing either terminal command. Settled decisions and
Approved/Skipped steps remain history. Completion stages its own request terminal
before moving the record, preventing self-cancellation; other Pending definitions
on that record still cancel on their trigger exits.

After deploying a different model commit, old requests are not completed using new
code. They retain their starting commit and remain subject to the decision service's
modelChanged guard. Cancellation still works through an otherwise permitted normal
exit/delete operation, even if the current approval declaration was removed,
changed or renamed: it uses stored trigger snapshots and stable registry identity,
not old model code. Registry renames do not perform business-table DDL; deploy a
compatible business schema separately. Cancellation never broadens the caller's
ordinary command/delete permissions and never invents a persisted System user.

Every runtime write acquires the same provider writer gate before actor/target reads,
with a five-second acquisition bound. Concurrent decisions and exit/delete writes
serialize; nested effects reuse that transaction and gate. No extension or pipeline
work is automatically retried. Root record/command routes use the same approval
failure contract: 422 approvalUnavailable, 503 approvalBusy, and 500 approvalFailed
with `Approval work failed; nothing was committed.` after storage/audit rollback.
Normal completion input errors remain 422, unavailable commands 409, missing records
404, subscriber refusals 422 and extension failures 500 extensionFailed, with their
ordinary error envelopes. Internal SQL/connection causes are logged, not returned.

The lifecycle itself adds no renderer behavior beyond My approvals, the record Approvals list and the decision
dialog. The shared sample uses them for
ProductApproval (see Hand verification); the independent approval API fixtures
exercise failure cases without changing the generic no-approvals command examples
below.

### Notifications

Every notification is addressed to one persisted user. The API below is private: it
authenticates like My pending approvals (a signed-in caller whose subject is configured
and persisted; otherwise 401 `unauthenticated`, `Sign in to use this application.`, even
with role checks off) and every query filters by the caller's own user id. The checks run
in the order 401, then 400, then 404. The bell and the My notifications page of the
renderer (template `notifications`) use these routes; metadata of a model with a
notification rule carries the page `karu.MyNotifications` (after the feature pages, before
`karu.MyApprovals`, no navigation item) and the top-level block
`"notifications": {"page":"karu.MyNotifications","unreadEndpoint":"/api/notifications/unread","readAllEndpoint":"/api/notifications/read-all"}`
for every caller. A model without rules has neither, and its metadata is unchanged.

| Route | Answer |
|---|---|
| `GET /api/notifications?page=1&size=25` | 200 `{items,total,unread,page,size}`, newest (highest id) first; `total` and `unread` count all of the caller's notifications, not the page |
| `GET /api/notifications/unread` | 200 `{"count":3}` |
| `POST /api/notifications/{id}/read` | 200 `{"id":12,"readAt":"2026-11-11T10:05:00.456Z"}`; repeating keeps the first `readAt` |
| `POST /api/notifications/read-all` | 200 `{"marked":3}` (only the caller's unread rows; 0 when none) |

```json
{"items":[{"id":12,"definition":"Catalogue.ProductAwaitsApproval","message":{"key":"catalogue.notifications.productAwaitsApproval","text":"Product NT-1 (Lamp) awaits your approval"},"createdAt":"2026-11-11T10:00:00.123Z","readAt":null,"record":{"entity":"Catalogue.Product","id":7,"detailPage":"ProductDetail"}}],"total":1,"unread":1,"page":1,"size":25}
```

`record` is `null` for a notification without a link. `detailPage` is `<Entity>Detail` when the
With a string or uuid key `record.id` is the key as a JSON string (`"id":"EU/WEST"`), as in the data API; when the
entity is no longer in the model it is the stored key text (a string) and `detailPage` is `null`.
entity is in the model and the caller's current roles may read it, else `null` (the
entity or the rule may be gone from the model: the stored names are still listed). Times
are UTC with milliseconds.

Errors use the usual `{"errors":[{"field","code","message"}]}` envelope:

| Status | Code | Field | Message |
|---|---|---|---|
| 401 | `unauthenticated` | null | `Sign in to use this application.` |
| 400 | `unknownParameter` | the key | `Unknown notification query parameter '<name>'.` (the list accepts only `page` and `size`; `unread` accepts none) |
| 400 | `invalidPaging` | `page` / `size` | `Page must be a positive integer.` / `Size must be an integer between 1 and 100.` |
| 404 | `notFound` | null | `Notification was not found.` (an unknown, malformed or another user's id: identical bodies) |

What a text may reveal: `message.text` is the text rendered when the notification was
created, from the rule's template and the record's values at that moment (decimals with
their scale, ISO dates, `true`/`false`, enum values), and is never rendered again: a later
edit of the template, or of the record, does not change it. It is shown to the recipient
only, but it is stored on the platform tables and, with `LogChannel`, written to the log, so
a rule's template must not name a field the recipient may not see. `message.key` is the
translation key of the template (the renderer shows the stored `text`; no localisation yet).

Marking read is a platform write in its own short transaction, outside the root write
gate (it touches no model record, is not audited in `karu_audit_entry`, and never waits
on a running approval or save). It needs a signed-in persisted user but no role.

On the sample: `ProductAwaitsApproval` (`catalogue.app.yaml`) tells the approvers of the first step when a product
enters Draft, and `infra/notifications.yaml` binds `inApp` and `log` with both as defaults. By hand, start the runtime
on a temp copy as in the walkthrough above (Development, which `devIdentity` needs anyway), sign `admin.dev` in once
(`POST /api/session`; a user who never signed in has no row to notify), then as `manager.dev` create a product.
`GET /api/notifications` as `manager.dev` and as `admin.dev` each lists `Product <sku> (<name>) awaits your approval`
with `record.detailPage` `ProductDetail`; as `sales.dev` (not a Manager) the list stays empty and the runtime log has one
`Karu.Notifications` line per Manager (`... to dev:manager.dev: ...`). A product created before a Manager's first
sign-in leaves no notification for that Manager.

#### Delivery after commit

Each notification has one delivery row per default channel (`infra/notifications.yaml`). The
in-app delivery is `Sent` when it is written; every other one starts `Pending` and is sent by a
background worker **after** the business transaction has committed, so an adapter never delays
a response and its failure never changes one (a write that answered 201 stays 201 and only the
delivery records the error; a write that rolled back has no deliveries, so nothing is sent).
The worker exists when the model declares a rule or the binding has a channel beyond the
in-app one. It runs once at start (Pending rows survive a restart and are picked up), after
every committed write that may have created deliveries, and at least every 5 s, and it stops
with the host.

- **Send.** A due row (`Pending`, `next_attempt_at` reached) is claimed with a guarded UPDATE in
  its own short transaction (so of two workers exactly one sends), sent outside any transaction
  with a 30 s timeout, and then marked in another short transaction. Delivery writes use plain
  transactions, not the root write gate.
- **Retries.** A failed send (the adapter answers failed, throws or times out) is retried after
  **30 s, 2 min, 10 min and 1 h**; the error is stored in `last_error`. After the **5th**
  failed attempt the delivery is `Failed` and is never sent again. A delivery whose channel is
  no longer in the binding is `Failed` at once with `Channel '<name>' is not bound in
  infra/notifications.yaml.`
- **Lease and at-least-once.** A claim leases the row for **5 min**. If the runtime stops
  between the send and the stored result, the row is sent again once the lease ends, so
  delivery is **at-least-once**: an adapter may see the same `NotificationId` twice and should
  tolerate it. A `Sent` or `Failed` row is never sent again.
- **Log channel.** `adapter: LogChannel` writes one Information entry per delivery, category
  `Karu.Notifications`: `Notification <id> <definition> to <subject>: <text>`. It runs in
  Development only: any other environment refuses to start (exit 2, `LogChannel writes message
  texts to the log and runs only in Development; remove it from infra/notifications.yaml.`),
  because the text carries record values.

### Commands, deletes and per-record actions

The test fixture `tests/Karu.Runtime.Tests/fixtures/catalogue-commands` is `catalogue-access` plus the Product lifecycle
(Draft → Active → Discontinued with `PublishProduct` and `DiscontinueProduct`), `readonlyWhen: { status: Discontinued }`,
Product fields `note`, `discontinuedAt` and `discontinuedBy` (set by `DiscontinueProduct` from `$input.reason`, `$now` and
`$user`), `ArchiveProduct` and `CheckNote` (role Support, with `availableWhen`), `DeleteProduct` (`kind: delete`,
`availableWhen: { field: status, op: ne, value: Active }`), `delete: [Admin]` on every entity, and action hints. It
ships no migrations: generate them on the copy. A request names its dev user with the cookie directly:

```bash
export PATH=$HOME/.dotnet:$PATH
T=$(mktemp -d) && cp -r tests/Karu.Runtime.Tests/fixtures/catalogue-commands $T/backoffice
dotnet run --project src/Karu.Cli -- migrations add $T/backoffice
dotnet run --project src/Karu.Cli -- migrate $T/backoffice
dotnet run --project src/Karu.Runtime -- --model $T/backoffice --environment Development --urls http://localhost:5180   # separate terminal

J='content-type: application/json'; M='-b karu_dev_user=manager.dev'; A='-b karu_dev_user=admin.dev'
curl -si $M -X POST localhost:5180/api/data/catalogue/Brand -H "$J" -d '{"name":"Lumina"}'
curl -si $M -X POST localhost:5180/api/data/catalogue/Category -H "$J" -d '{"name":"Televisions"}'
curl -si $M -X POST localhost:5180/api/data/catalogue/Product -H "$J" \
  -d '{"sku":"TV-55-OLED","name":"55\" OLED TV","brand":1,"category":1,"price":"1299.00","warrantyMonths":24}'
curl -si -b karu_dev_user=sales.dev -X POST localhost:5180/api/command/catalogue/PublishProduct/1
curl -si $M -X POST localhost:5180/api/command/catalogue/PublishProduct/1
curl -si $M -X POST localhost:5180/api/command/catalogue/PublishProduct/1
curl -si $M -X POST localhost:5180/api/command/catalogue/DiscontinueProduct/1 -H "$J" -d '{}'
curl -si $M -X POST localhost:5180/api/command/catalogue/DiscontinueProduct/1 -H "$J" -d '{"reason":"Customer called"}'
curl -si $M -X PUT localhost:5180/api/data/catalogue/Product/1 -H "$J" \
  -d '{"sku":"TV-55-OLED","name":"55\" OLED TV","brand":1,"category":1,"price":"1199.00","warrantyMonths":24}'
curl -si $A localhost:5180/api/list/catalogue/ProductList
curl -si $A -X DELETE localhost:5180/api/data/catalogue/Brand/1
curl -si -b karu_dev_user=warehouse.dev localhost:5180/api/lookup/catalogue/Brand
curl -si $A -X DELETE localhost:5180/api/data/catalogue/Product/1
curl -si $A -X DELETE localhost:5180/api/data/catalogue/Brand/1
curl -si $A -X DELETE localhost:5180/api/data/catalogue/Product/1
```

Expected: Brand and Category 201 with `"_actions":["update"]` (manager.dev may not delete); the product 201 with
`"status":"Draft"`, `"note":null,...` and `"_actions":["update","PublishProduct"]`; sales.dev's publish 403
`Your roles do not allow Publish product on Product.`; the first publish 200 with `"status":"Active"` and
`"_actions":["update","DiscontinueProduct"]`; the second 409 `notAvailable`
`Publish product is not available for Product 1 in state Active.`; the discontinue with `{}` 422
`{"field":"reason","code":"required","message":"Reason is required."}`; with a reason 200 with
`"status":"Discontinued","note":"Customer called","discontinuedAt":"<UTC, ms>Z","discontinuedBy":"manager.dev"` and
`"_actions":[]`; the PUT 409 `notAvailable` `Update is not available for Product 1.`; admin.dev's list row ends with
`"_actions":["delete"]`; deleting brand 1 is 409 `referenced` `Brand Lumina is used by 1 Products.`; warehouse.dev's
brand lookup 403 `Your roles do not allow read on Brand.`; deleting product 1 is 204, after which brand 1 deletes with
204 and a second product delete is 404 `catalogue/Product 1 was not found.` Every response carries
`X-Karu-Model-Commit`.

### Views

The test fixture `tests/Karu.Runtime.Tests/fixtures/catalogue-views` is `catalogue-access` plus the views
`DraftProducts`, `ActiveProducts` and `DiscontinuedProducts` on `ProductList` (`{ where: { status: Draft } }`, ...), a
declared `BrandList` without views and `BrandSearch` with the views `Ale` and `Quoted`. `status` is a plain field there.
Copy, migrate and start it as for `catalogue-access`, then:

```bash
J='content-type: application/json'; M='-b karu_dev_user=manager.dev'
curl -si $M -X POST localhost:5180/api/data/catalogue/Brand -H "$J" -d '{"name":"Lumina"}'
curl -si $M -X POST localhost:5180/api/data/catalogue/Category -H "$J" -d '{"name":"Televisions"}'
for p in 'TV-55-OLED OLED 55 Active' 'TV-65-OLED OLED 65 Draft' 'SB-200 Soundbar 200 Draft'; do set -- $p
  curl -s $M -X POST localhost:5180/api/data/catalogue/Product -H "$J" \
    -d "{\"sku\":\"$1\",\"name\":\"$2 $3\",\"brand\":1,\"category\":1,\"price\":\"1.00\",\"warrantyMonths\":24,\"status\":\"$4\"}"; done
curl -si $M 'localhost:5180/api/list/catalogue/ProductList?view=DraftProducts'
curl -si $M 'localhost:5180/api/list/catalogue/ProductList?view=DraftProducts&f=sku:startsWith:tv'
curl -si $M 'localhost:5180/api/list/catalogue/ProductList?view=Drafts'
curl -si $M 'localhost:5180/api/list/catalogue/ProductList?view=DraftProducts&view=ActiveProducts'
curl -si $M 'localhost:5180/api/list/catalogue/BrandList?view=DraftProducts'
curl -si -b karu_dev_user=finance.dev 'localhost:5180/api/list/catalogue/ProductList?view=Bogus'
```

Expected: the draft view is 200 with `TV-65-OLED` then `SB-200` (the query's order on name), each row ending with
`"_actions":["update"]`, and `"total":2`; with the filter only `TV-65-OLED` and `"total":1`; `Drafts` is 400
`unknownView` `Unknown view 'Drafts' of list page 'catalogue/ProductList'. Views: DraftProducts, ActiveProducts,
DiscontinuedProducts.`; two views are 400 `viewRepeated` `Give at most one view; this request names 2.`; `BrandList` is
400 `unknownView` `List page 'catalogue/BrandList' declares no views.`; finance.dev is 403 `forbidden`
`Your roles do not allow read on Product.`, not 400. Every response carries `X-Karu-Model-Commit`.

### Row filters (change add-conditions-audit-row-filter)

An entity may declare `rowFilter: <Contract>` for a `{ kind: rowFilter, entity: <Entity> }` contract. The C# class receives
the entity, the caller's user name and roles and returns a condition (or none for no restriction). The engine ANDs that
condition into every read of the entity for that caller; no request parameter can widen it.

- **Reads** (filtered): `GET /api/data/{feature}/{entity}` and `.../{id}` (a hidden record is 404 with the body of a
  missing one), `GET /api/list/{feature}/{page}` (the `view` and user filters narrow further, never wider),
  `GET /api/query/{feature}/{query}` (filter of the query's source entity) and `GET /api/lookup/{feature}/{entity}`.
  `total` counts the same records. Reference display joins and the `_actions` / `_readOnly` hints are not filtered.
- **Order**: permission check (403), then visibility (404), then the rest of the request. In SQL the filter is the last
  top-level `AND` after `deletedAt IS NULL` and the query's `where`; reference paths in it add their joins.
- **Writes**: `PUT`, `DELETE` and `POST /api/command/...` on a record the caller's filter hides answer 404 as for a missing
  record, after the permission check, before anything is written (no row, no audit entry). `POST /api/data/...` is not
  filtered, and neither is the read-back of a create or update (the caller just wrote the record).
- **Not filtered**: approval decisions and completions, subscriber writes, reference checks, uniqueness, referenced-by and
  availability checks, and the services' overloads without a caller (`RecordService.List/Get/Query/Lookup(...)` without
  `Caller`), which are for platform code and tests.
- **Failures**: a filter that throws, returns a condition naming an unknown or computed-not-stored field, an operator or
  value that does not fit the field, or a model with a filter but no extension invoker, fails the request with
  `500 extensionFailed` naming the contract. Nothing is returned unfiltered. The filter runs once per request, never
  cached. With access checks off (no `roles`) the caller is unrestricted: the filter still runs, with no user and no roles.
- **Providers**: SQLite and PostgreSQL return the same records, totals and 404s.

### Extensions (change add-extension-sdk)

At startup the runtime loads the model's extension projects (`extensions/<P>/<P>.csproj`, built output
`bin/Debug|Release/net10.0/<P>.dll`; Karu never builds them) and matches them to the contracts, like `karu validate`.
Any error (for example KARU912 not built, KARU915 a contract without implementation) refuses the start with exit 2,
every diagnostic and ``model has errors; fix them (see `karu validate`) before starting the runtime``. A KARU913 warning
(a build older than its sources) is logged and the runtime starts. A model without `contracts` and `extensions/` starts
exactly as before. The test fixture `tests/Karu.Runtime.Tests/fixtures/extensions` has Product with the stored
calculation `premium` (price 1000 or more; it throws for sku `BOOM`) and `label` (sku and name, calculated on read, not
stored):

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet build tests/Karu.Runtime.Tests   # also builds extensions/Runtime.Extensions of the fixture
T=$(mktemp -d) && cp -r tests/Karu.Runtime.Tests/fixtures/extensions $T/model
dotnet run --project src/Karu.Cli -- migrations add $T/model && dotnet run --project src/Karu.Cli -- migrate $T/model
dotnet run --project src/Karu.Runtime -- --model $T/model --urls http://localhost:5180   # separate terminal
M=localhost:5180/api/data/catalogue/Product; J='Content-Type: application/json'
curl -s -XPOST -H "$J" -d '{"sku":"TV-55","name":"OLED","price":1299}' $M
curl -s $M/1
curl -s -XPOST -H "$J" -d '{"sku":"X-1","name":"Set","price":1,"premium":true}' $M
curl -si -XPOST -H "$J" -d '{"sku":"BOOM","name":"Bang","price":1}' $M
curl -s "$M?sort=label"
```

Expected: the startup log has `Extension project Runtime.Extensions loaded from <copy>/extensions/Runtime.Extensions/bin/Debug/net10.0/Runtime.Extensions.dll`.
The create is 201 and, like the read by id, holds `"premium":true,"label":"TV-55 OLED"`. Setting `premium` is 422
`{"errors":[{"field":"premium","code":"readOnly","message":"Premium is calculated and cannot be set."}]}`. `BOOM` is
500 `{"errors":[{"field":null,"code":"extensionFailed","message":"Catalogue.IsPremium failed."}]}` with no row
written; the failure text is in the log only, at Error: `Extension contract Catalogue.IsPremium failed on POST
/api/data/catalogue/Product: Contract 'Catalogue.IsPremium' failed: boom`. Sorting on `label` is 400 `unknownField`
`Product has no field 'label' to sort by.`. Then stop the runtime and `rm -rf extensions/Runtime.Extensions/bin` in the
copy: a restart exits 2 with KARU912 at `extensions/Runtime.Extensions/Runtime.Extensions.csproj:1:1`.

## Connectors, settings and secrets (change add-connector-ports)

A command handler reaches an outside service through a port the model declares (`ports:`, listed in the handler's
`uses`). `infra/connectors.yaml` binds each used port, by its **qualified** name, to an adapter class in an extension
project:

```yaml
bindings:
  Customers.TaxRegistry:                              # Feature.Port; an unqualified or undeclared key is KARU708
    adapter: HttpTaxRegistry                          # a PortAdapter class of an extension project (KARU931 / KARU932)
    timeout: PT5S                                     # ISO 8601, PT1S to PT30S, default PT5S (KARU708 otherwise)
    settings:
      baseUrl: { setting: "TaxRegistry:BaseUrl" }     # a .NET configuration key
      apiKey:  { secret: TAX_REGISTRY_API_KEY }       # an environment variable name
```

The binding keys are the qualified port name, `adapter`, `settings` and `timeout`. A used port without a binding, or a
binding file with a problem, stops the start: exit 2 with the KARU708 (or KARU931/KARU932) diagnostics and the line
``model has errors; fix them (see `karu validate`) before starting the runtime``. A model without ports and bindings
starts and answers as before.

**Where the values come from.** At startup the runtime resolves only the settings the bound adapter declares
(`[PortSetting("apiKey")]`); an adapter such as a fake that declares none reads none, so its binding needs no value.
A `setting` is read from the host configuration: command line, environment variables (`TaxRegistry__BaseUrl` for
`TaxRegistry:BaseUrl`), app settings and, in Development, user secrets. A `secret` is read from the environment
variable and, **in Development only**, then from the user secrets store of the id `karu-<name in app.yaml>`:

```bash
dotnet user-secrets set TAX_REGISTRY_API_KEY <value> --id karu-backoffice
```

Outside Development the store is ignored. Empty counts as missing. `karu validate`, `karu ui` and the migration
commands never read any of this.

**KARU709.** A missing value stops the start before any migration is checked: exit 2, one KARU709 per missing value,
all at once, in file order, each at its `setting` / `secret` reference in `infra/connectors.yaml`, for example
`infra/connectors.yaml:9:25: error KARU709: Customers.TaxRegistry needs 'apiKey' from the environment variable
TAX_REGISTRY_API_KEY, which is not set; set it in the environment, or in Development run dotnet user-secrets set
TAX_REGISTRY_API_KEY <value> --id karu-backoffice.`, followed by the fix line above.

**Timeouts and the write lock.** A port call runs inside the command's transaction and blocks until it returns, so on
SQLite the write lock (and on PostgreSQL the platform's write gate) is held for the whole call. That is why the
timeout is at most 30 s and defaults to 5 s. A call that outlasts it is cancelled.

**A failing port is 502.** When a handler does not catch the failure of a port call (a timeout or an exception of the
adapter), the write is rolled back and the answer is 502 for every write route, approval decisions included:

```json
{"errors":[{"field":null,"code":"portFailed","message":"The outside service Customers.TaxRegistry failed; nothing was saved."}]}
```

The body never holds the adapter's text. The log has it, at Error, redacted:
`Port Customers.TaxRegistry failed for Customers.CheckTaxNumber on POST /api/command/customers/VerifyTaxNumber/7; request
0f3c...: Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify failed. InvalidOperationException: ...`.
Every call also logs at Debug: `Port Customers.TaxRegistry.Verify Succeeded in 12 ms; request 0f3c...` (the outcome is
`Succeeded`, `TimedOut`, `AdapterFailed` or `Misuse`; never a value). A handler that catches `PortException` and returns
`HandlerResult.Fail(...)` gives the usual 422 `handler` answer. Asking for a port the contract does not use, an unknown
operation, a value of the wrong type and a port call made in a write by an event subscriber (ADR-0028) are extension
failures: 500 `extensionFailed`.

**Request ids and idempotency keys.** Every root write (a record or command request, an approval decision) gets a request
id (32 hex characters), shared by its nested writes and shown in the log lines above. An adapter receives it with an
idempotency key `<requestId>-<invocation>-<call>` that is unique per call, to send to the service. The platform never
retries a call.

**The rollback limit.** The database rolls back; the outside service does not. If a call succeeded and the write then
fails (a later handler refuses, a rule fails, a second port call fails), the effect of the first call stays. Send the
key, prefer calls that only read or check, and do the irreversible call last. A reliable outside effect that must follow
a commit belongs to a notification channel (ADR-0027) or, later, the outbox.

**Redaction.** No resolved value appears in a log line, an error response, a diagnostic, metadata, `karu ui` output or
the audit trail. Before an adapter's failure text is logged, every resolved value of 4 or more characters is replaced by
`***`, longest first; shorter values are not redacted. An adapter's settings object prints the names only
(`PortSettings(apiKey, baseUrl)`).

## Jobs and escalation (change add-jobs-and-escalation)

A model with `infra/jobs.yaml` runs C# job classes on a schedule, and an approval step with `escalate` is watched by a built-in
job. The runtime starts a Quartz scheduler only when the model declares a job or an escalating step; otherwise nothing of this
section exists (no scheduler service, no `karu_job_run` row) and every answer is as before.

```yaml
# infra/jobs.yaml
jobs:
  NightlyPremiumRefresh:                    # PascalCase job name
    schedule: { cron: '0 0 2 * * ?' }       # Quartz cron: seconds first, always UTC
    contract: RefreshPremiumFlags
contracts:
  RefreshPremiumFlags:                      # the class RefreshPremiumFlags : ScheduledJob in an extension project
    kind: job
    queries: [Catalogue.ActiveProducts]     # the only queries the job may read (Feature.Name)
    commands: [Catalogue.RefreshPremium]    # the only commands it may run: custom commands with exactly [System] permission
```

- **Schedule.** `schedule.cron` is a Quartz expression with a leading seconds field (`0 0 2 * * ?`; `'* * * * * ?'` is every
  second) and an optional year. It is read in UTC whatever the host's local zone. `karu validate` and the runtime parse it with the
  same Quartz parser (KARU711); a job class that is missing, ambiguous or unusable is KARU933 and stops the start with exit 2.
- **No overlap, no catch-up.** A job never runs while its previous run is going; the fire that finds it busy is skipped (logged:
  `Job X skipped: its previous run is still going.`, no row). A fire missed while the host was down or the job was busy is not
  run late: the next run is the next fire time after the job is free.
- **Each run is a new instance** of the class, so a job keeps no state between runs. It runs as `System` through the normal
  engines: a query goes through the query engine with the row filter of a caller without a name and the single role `System`;
  a command runs in its own transaction with availability, input, rules, calculations, handlers, audit, events and notifications.
  A refused command returns its errors to the job and does not fail the run. Reading a query or running a command the contract
  does not list fails the run, naming the lists.
- **History.** Every run is a row of `karu_job_run`: job name, UTC start and finish, status `Running`, `Succeeded` or `Failed`, the
  error summary of a failed run (`<ExceptionType>: <message>`, at most 1000 characters) and the model commit. A failed run does not
  stop later runs. At startup, before the scheduler starts, rows an earlier host left `Running` become `Failed` with
  `The host stopped during the run.` Each finished run logs `Job {Job} {Outcome} in {Elapsed} ms; run {RunId}`.
- **Escalation.** When any step declares `escalate`, the job `karu.ApprovalEscalation` runs every minute (`0 * * * * ?`): it adds
  the escalation role's users to each step that is overdue and notifies them (at most 100 steps per run, oldest due first, the rest
  wait a minute). It writes a `karu_job_run` row only when it escalated a step or failed, so a quiet minute leaves no row. Limits:
  a step with nobody to add (no signed-in user holds the role) is not escalated and is tried on every run, with one warning per
  step per host run; a request started under an older model commit is not escalated (its decisions would answer `modelChanged`,
  an Admin cancels it); and a command a job runs cannot start an approval (`approvalUnavailable`: a run started by System has no
  requester).
- **Reschedule.** `JobScheduleApplier.Apply` makes a running scheduler hold exactly a job set: removed jobs are deleted, new ones
  added, and a changed cron replaces the trigger under the same job key, so a run in progress finishes and the job still never
  overlaps itself. Startup uses it; the Development hot reload will call it.
- **Clock and tests.** `RuntimeHost.Build(..., TimeProvider? time = null)` gives one clock to the services, Quartz and the delivery
  worker. Tests call `app.Services.GetRequiredService<JobHost>().TriggerNow("Name")`, which runs a job at once and returns its
  `JobRunOutcome` when the run is done.

## Development identity server (change add-oidc-sign-in)

`src/Karu.DevIdentityServer` is a small OpenID Connect server that signs in the `devIdentity` users of a model folder, so
the runtime's provider sign-in can be tried locally without a real identity provider. It is for development only: it starts
in the Development environment and refuses anything else (exit 2). It has no passwords, no database and no consent screen;
keys are generated at start and never written to disk.

```bash
export PATH=$HOME/.dotnet:$PATH
export KARU_OIDC_CLIENT_SECRET=<client-secret>      # choose any value; the runtime must use the same one
dotnet run --project src/Karu.DevIdentityServer -- --model $PWD/samples/backoffice --environment Development --urls http://localhost:5190
curl -s http://localhost:5190/.well-known/openid-configuration
```

`dotnet run` resolves relative paths against the project folder, so pass `--model` as an absolute path (`$PWD/samples/backoffice`
from the repository root). The server only reads the model folder.

Options:

| Option | Default | Meaning |
| --- | --- | --- |
| `--model <folder>` | required | model folder whose `infra/identity.yaml` lists the `devIdentity` users |
| `--client-id <id>` | `karu-dev` | the one accepted client |
| `--redirect-uri <uri>` | `http://localhost:5180/signin-oidc` | the one accepted redirect URI (exact match) |
| `--urls <url>` | `http://localhost:5190` with `dotnet run` (launch profile) | ASP.NET Core listen address; the base URL is the token issuer |
| `KARU_OIDC_CLIENT_SECRET` | required | the client secret; it is read from the environment only and never printed |

Startup stops with exit 2 outside Development, without `--model`, without the secret, for a model with errors (its
diagnostics are printed) and for a model without `devIdentity` users.

The server supports the authorization code flow with PKCE (`S256`) only. An authorization request shows a page with one
button per dev user (file order, roles shown, no password field); picking a user completes the request. The ID token and
access token carry `sub` and `name` (the user name) and a `roles` claim with the user's roles in file order.

## Sign-in with an OpenID Connect provider (change add-oidc-sign-in)

Declare the provider in `infra/identity.yaml` and run with `--identity oidc` (or `KARU_IDENTITY=oidc`; a model with a provider
and no `devIdentity` runs it by default):

```yaml
provider:
  kind: oidc
  authority:    { setting: "Identity:Authority" }      # the issuer; the runtime reads <authority>/.well-known/openid-configuration
  clientId:     { setting: "Identity:ClientId" }
  clientSecret: { secret: KARU_OIDC_CLIENT_SECRET }    # an environment variable (in Development also user secrets); never a literal
  # scopes: [openid, profile]    rolesClaim: roles    nameClaim: name    claimMapping: <IdentityAdapter class>
```

| Key | Default | Meaning |
| --- | --- | --- |
| `authority`, `clientId` | required | `{ setting }` (configuration key, e.g. the environment variable `Identity__Authority`) or `{ secret }` |
| `clientSecret` | required | `{ secret: NAME }` only |
| `scopes` | `[openid, profile]` | must include `openid`, no repeats |
| `rolesClaim` | `roles` | ID-token claim whose values are the user's roles |
| `nameClaim` | `name` | ID-token claim shown as the user's name (the `sub` when missing) |

Register `<origin>/signin-oidc` as the redirect URI at the provider (for example `http://localhost:5180/signin-oidc`).
Outside Development the authority must be an `https` URL.

How it works:

- `GET /auth/sign-in?returnUrl=/path` starts the authorization code flow with PKCE (`S256`) and a `state` and `nonce`; the
  callback is `/signin-oidc` (the only other sign-in path). `returnUrl` is kept only as a local path (one leading `/`, not `//`
  or `/\`, no control character); anything else, or none, goes to `/`.
- The ID token's signature, issuer, audience and nonce are validated. Only the ID token is read (no userinfo call, no refresh
  token); no token is kept, logged, or sent to the browser.
- Roles are the `rolesClaim` values, compared exactly (case-sensitive), kept only when `app.yaml` declares them, in
  declaration order, without duplicates. `System` and undeclared values are dropped and logged as a warning with the user id
  (role names only). A user with no kept role can sign in and sees nothing until a role is assigned.
- The user is stored as subject `oidc:<issuer>|<sub>` with the display name, email (`email` claim) and roles in one transaction
  before the session exists; a failure issues no session and sends the browser to `/?signInError=1`. A changed authority
  (new issuer) makes new users.
- The session is the cookie `karu_session` (HttpOnly, SameSite=Lax, `Secure` outside Development; a browser-session cookie, so it
  also ends when the browser closes) holding a random key to a
  server-side session in memory: 8 hours idle (sliding), no absolute limit. A restart signs everyone out, and one runtime
  instance only (a shared store comes later). The correlation and nonce cookies are SameSite=Lax (response mode `query`) so
  sign-in works on `http://localhost`.
- `DELETE /api/session` (Sign out) removes the server-side session and deletes the cookie (204); a copy of the old cookie is
  refused. The provider's own session stays, so signing in again may be instant.
- Without a session every `/api` request except `/api/session` is 401 `unauthenticated` (never a redirect); the renderer
  sends the browser to `/auth/sign-in` on such a 401. `POST /api/session` is 404 while the provider runs.

### Antiforgery

A request authenticated by the provider session (cookie `karu_session`) must prove it comes from the page:

- `GET /api/session` sets the script-readable cookie `XSRF-TOKEN` (not HttpOnly, SameSite=Strict, Path `/`, `Secure` outside
  Development) and the framework's own cookie `karu_antiforgery` (HttpOnly, SameSite=Strict, `Secure` outside Development).
  The renderer copies the `XSRF-TOKEN` value into the header `X-XSRF-TOKEN` of every `POST`, `PUT`, `PATCH` and `DELETE`
  (including `DELETE /api/session`, Sign out). `GET` needs no token. Read the session again after signing in: a token is bound
  to the user it was issued to, so another session's token is refused.
- A call to `/api` without a valid pair is 400 before any endpoint runs, and nothing is written:
  `{"errors":[{"field":null,"code":"antiforgery","message":"The request has no valid antiforgery token; reload the page."}]}`.
- The development identity is exempt (it exists in Development only, its cookie is SameSite=Strict), so curl flows against a
  dev-identity runtime need no token. With the provider, send both cookies and the header, e.g.
  `curl -b "karu_session=...; karu_antiforgery=..." -H "X-XSRF-TOKEN: <XSRF-TOKEN value>" ...`.
- Outside Development the cookies are `Secure`, so the runtime must see the request as https (TLS, or a proxy that forwards the
  scheme: `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`). For a request it sees as http it issues no token and refuses unsafe calls
  of a provider session as 400 `antiforgery`.

### Identity adapters

`claimMapping: <Class>` names a public class deriving from the SDK's `IdentityAdapter` in an extension project (one instance per
runtime, constructed once at startup, called synchronously at each sign-in). The runtime hands it the issuer, the subject, the
ID token's claims in token order and the roles `app.yaml` declares; `Map` returns the roles and optionally the display name and
email, which replace the roles claim, the `nameClaim` value and the `email` claim (a `null` name or email keeps the claim's
value). The returned roles are filtered like claim roles: only declared roles, `System` dropped, declaration order, dropped
names logged as a warning with the user id. An adapter that throws fails the sign-in: no session, nothing stored (the user row
and roles stay as they were), the browser goes to `/?signInError=1`, and the log names the adapter class and the exception type
(never its message, which may quote a claim).

```csharp
public sealed class MapGroups : IdentityAdapter
{
    public override IdentityMapping Map(IdentityClaims claims) =>
        new(claims.ValuesOf("groups").Where(g => g == "g-42").Select(_ => "Manager").ToList());
}
```

### Hand verification with the development server (sample)

The sample declares both identities (`devIdentity` and the `provider` of design D13), so it runs the dev identity unless
`--identity oidc` is given. Two terminals, a temp copy of the sample, a placeholder secret (any value; both processes must use
the same one, and it is never committed). The runtime listens on another port than the development server, and the dev
server's `--redirect-uri` must be the runtime's `<origin>/signin-oidc`:

```bash
# terminal 1: the development identity server on 5190, accepting the runtime on 5181
export PATH=$HOME/.dotnet:$PATH
export KARU_OIDC_CLIENT_SECRET=sk-placeholder-not-a-secret
dotnet run --project src/Karu.DevIdentityServer -- --model $PWD/samples/backoffice --environment Development \
  --urls http://localhost:5190 --redirect-uri http://localhost:5181/signin-oidc

# terminal 2: the runtime over a temp copy, with the provider identity (build the web app first: cd web && npm run build)
export PATH=$HOME/.dotnet:$PATH
export KARU_OIDC_CLIENT_SECRET=sk-placeholder-not-a-secret
T=$(mktemp -d) && cp -r samples/backoffice $T/backoffice && rm -rf $T/backoffice/data
dotnet run --project src/Karu.Cli -- migrate $T/backoffice
Identity__Authority=http://localhost:5190 Identity__ClientId=karu-dev \
  dotnet run --project src/Karu.Runtime -- --model $T/backoffice --environment Development --identity oidc \
  --urls http://localhost:5181 --web-root $PWD/web/dist/karu-web/browser
```

1. Open `http://localhost:5181/`: the sign-in page has one **Sign in** button (no dev user list), and
   `curl -s localhost:5181/api/session` shows `"identity":"oidc"` and `"devUsers":[]`; `POST /api/session` is 404.
2. **Sign in** goes to the development server; pick `manager.dev`. Back on the runtime, the header shows `manager.dev`, the
   Switch user item is gone, and `karu_user` holds `oidc:http://localhost:5190|<sub>` with the roles Manager and Sales
   (the sign-in's roles replace the stored ones every time).
3. Create a brand, a category and a product, open **My approvals**, and approve it: the assignment is listed and the product
   turns Active, as with the dev identity. Another browser profile signed in as `sales.dev` has no approvals.
4. **Sign out** returns to the sign-in page. The development server has no session of its own, so **Sign in** asks for a user
   again; against a real provider with a session of its own the sign-in may be instant (no provider logout, by design).
5. Restart the runtime: the session is gone (it lives in memory) and the browser is signed out.
6. A wrong secret (restart the runtime with another `KARU_OIDC_CLIENT_SECRET`) ends in the sign-in page with
   "Sign-in failed. Try again." (`/?signInError=1`); the log names the failure and never a value.

Calls with curl need the antiforgery pair for unsafe methods (see "Antiforgery" above); the dev identity needs none. A database
used by the dev identity before this change has users without stored roles: each dev user must sign in again (one
`POST /api/session`) before approvals see them.

## Model theme stylesheet (change add-backoffice-shell)

A model may select one brand stylesheet in `app.yaml`: `theme: backoffice` (a slug matching `^[a-z][a-z0-9-]*$`) selects exactly
`themes/backoffice/theme.css` under the model folder. Without `theme` the renderer defaults apply. `karu validate` and the runtime
start-up check the selected file with the same reader, so a missing, unreadable, linked, oversized or invalid stylesheet is a model error
(KARU607 at the `theme` value in `app.yaml`, KARU608 at the offending line of the stylesheet) and the runtime exits 2 without serving.

### `GET /theme.css`

| Situation | Status | Body |
| --- | --- | --- |
| No `theme` in `app.yaml` | 200 | empty |
| Selected file read and valid | 200 | the file's text (one leading BOM removed, line endings kept) |
| Selected file missing, deleted, unreadable, a link, not a regular file, over 262144 bytes, not UTF-8 or invalid | 422 | empty |

Every response carries `Content-Type: text/css; charset=utf-8`, `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`
(no ETag or Last-Modified, so a browser never revalidates against a stale copy). The endpoint answers only `GET /theme.css` (any
query string is ignored: nothing selects another theme) and it answers **before** authentication, the `/api` gate, the static
files and the single-page fallback: it works signed out, with the development identity or a provider, with or without `--web-root`,
and a `theme.css` file in the web root is never served. It is not part of `/api/metadata`, and the theme name is not in any metadata.

**Reload.** The selected file is read and validated again on every request; nothing is cached and the start-up text is never reused.
A valid edit is visible after a browser reload without a restart or a renderer rebuild. If the file becomes invalid afterwards, the
runtime serves 422 with an empty body (never the invalid or the previously valid CSS), logs a warning per diagnostic such as
`theme.css refused: themes/backoffice/theme.css:4:3: error KARU608: theme CSS: ...`, and every other endpoint keeps working. The
renderer then falls back to its defaults. The logged text is model-relative: no absolute path and no exception text. **Restart boundary:**
the selection (`theme:` in `app.yaml`) is fixed at start; adding, changing or removing it needs a restart, editing the selected CSS does not.

**Path rules.** The reader refuses links (any folder or the file below the model folder, also links pointing inside the model), paths
outside the model folder and, on Unix, files that are not regular (FIFO, socket, device, directory) before opening them; where the
platform check is unavailable it fails closed as unreadable. This protects against odd models, not against someone replacing
directories concurrently while a request runs: it is not a file-system sandbox. Linux behaviour is exercised by the tests; macOS is
reviewed from source only.

**Grammar.** One construct per line: blank lines, own-line `/* ... */` comments, a block opener `:root {` or `[data-theme="dark"] {`,
one `--name: value;` custom-property declaration per line, and `}`. Values may use colours, numbers, units, font lists and the functions
`rgb rgba hsl hsla oklab oklch lab lch color color-mix var calc min max clamp`; `url(...)`, `@` rules, `!important`, backslashes,
`color-scheme` and any other property or selector are rejected. An empty file is valid. Valid:

```css theme-valid
/* Brand colours, light and dark. */
:root {
  --color-primary-600: #0b5cad;
  --color-primary-700: oklch(0.45 0.14 255);
}
[data-theme="dark"] {
  --color-primary-600: #6aa9ee;
}
```

Invalid (KARU608 at line 2, `property must be a custom property`; the whole file is refused):

```css theme-invalid
:root {
  color: red;
}
```

In development, `web/proxy.conf.json` proxies `/theme.css` to the runtime next to `/api`, so `ng serve` behaves the same. There is no
`public/theme.css` placeholder.

## Run on PostgreSQL

The sample declares a second data source, `postgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }`;
the connection string comes from that variable, never from YAML. Start a local PostgreSQL 17 once (development-only
password):

```bash
podman run -d --name karu-postgres -e POSTGRES_USER=karu -e POSTGRES_PASSWORD=karu \
  -e POSTGRES_DB=karu -p 5432:5432 -v karu-pgdata:/var/lib/postgresql/data docker.io/library/postgres:17-alpine \
  -c max_connections=300   # the test projects need more than the default 100 (CI raises it the same way)
podman start karu-postgres   # later runs
```

`karu migrate` expects an existing, empty (or already migrated) database. Create one for the sample, point the
variable at it, and migrate and run a temp copy:

```bash
export PATH=$HOME/.dotnet:$PATH
podman exec karu-postgres createdb -U karu karu_backoffice
export KARU_POSTGRES_CONNECTION="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu_backoffice"
T=$(mktemp -d) && cp -r samples/backoffice $T/backoffice && rm -rf $T/backoffice/data
dotnet run --project src/Karu.Cli -- migrate $T/backoffice --datasource postgres   # applied 0001_create_catalogue.sql ... 0004_add_customers.sql
dotnet run --project src/Karu.Runtime -- --model $T/backoffice --datasource postgres --environment Development --urls http://localhost:5180   # separate terminal
```

The startup log ends with `data source postgres, dialect postgresql`. Then run the same curl list as in
[Hand verification](#hand-verification); the statuses and bodies are the same as on SQLite. To start again, stop the
runtime and `podman exec karu-postgres dropdb -U karu karu_backoffice`. Backend tests use the same container through
`KARU_TEST_POSTGRES` (see `AGENTS.md`); they create and drop `t_<guid>` schemas in database `karu`.

## Run on SQL Server

SQL Server 2019 or later is supported (change add-sqlserver-provider). A data source is declared like the PostgreSQL one:
`sqlserver: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION }`, optionally with `platformSchema: <name>`; the
connection string comes from the variable, never from YAML, and `--database` is refused. The walkthrough uses the
`catalogue-views` test fixture, which declares a `sqlserver` data source and ships its migration script; the legacy-orders
sample runs on SQL Server over existing tables (see "Existing tables" below). Start a local SQL Server 2019 once. `ACCEPT_EULA=Y` accepts
Microsoft's licence for the image, so read it first; the image is for x64 and needs at least 2 GB of memory; the password is
for development only:

```bash
podman run -d --name karu-sqlserver -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e 'MSSQL_SA_PASSWORD=Karu-dev-2019' \
  -p 1433:1433 -v karu-mssqldata:/var/opt/mssql mcr.microsoft.com/mssql/server:2019-latest
podman logs -f karu-sqlserver   # wait for "SQL Server is now ready for client connections", then Ctrl+C
podman start karu-sqlserver     # later runs
```

`karu migrate` expects an existing database. Karu reads inside SNAPSHOT isolation, so the database must allow it; a
`db_owner` allows it once. Karu itself runs as a login that is not `sa`: it needs to own its default schema, to
`CREATE TABLE`, and to `CREATE SCHEMA` when `platformSchema` names a schema that does not exist yet. It reads
`sys.databases` and `sys.tables` for its own database, which every login can do. Create a database and such a login, then migrate
and run a temp copy of the fixture:

```bash
export PATH=$HOME/.dotnet:$PATH
SQLCMD="podman exec karu-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P Karu-dev-2019"   # /opt/mssql-tools/bin/sqlcmd without -C on older images
$SQLCMD -Q "CREATE DATABASE karu_catalogue"
$SQLCMD -Q "ALTER DATABASE [karu_catalogue] SET ALLOW_SNAPSHOT_ISOLATION ON;"
$SQLCMD -d karu_catalogue -Q "CREATE LOGIN karu_app WITH PASSWORD = 'Karu-app-2019', CHECK_POLICY = OFF; CREATE USER karu_app FOR LOGIN karu_app WITH DEFAULT_SCHEMA = karu_app; EXEC('CREATE SCHEMA karu_app AUTHORIZATION karu_app'); GRANT CREATE TABLE, CREATE SCHEMA TO karu_app;"
export KARU_SQLSERVER_CONNECTION="Server=localhost,1433;User Id=karu_app;Password=Karu-app-2019;Database=karu_catalogue;TrustServerCertificate=true"
T=$(mktemp -d) && cp -r tests/Karu.Runtime.Tests/fixtures/catalogue-views $T/catalogue
dotnet run --project src/Karu.Cli -- migrate $T/catalogue --datasource sqlserver   # applied 0001_create_catalogue.sql
dotnet run --project src/Karu.Runtime -- --model $T/catalogue --datasource sqlserver --environment Development --urls http://localhost:5180   # separate terminal
```

The startup log line names `data source sqlserver, dialect sqlserver`. If the database does not allow SNAPSHOT isolation,
`karu migrate` and the runtime stop before they write anything and print the `ALTER DATABASE` statement above for a
`db_owner` to run. A server older than 2019 is refused with `runs SQL Server <version>; Karu needs SQL Server 2019 or later`.
Then create, edit, filter and delete a product:

```bash
curl -si -c $T/jar -X POST localhost:5180/api/session -H 'content-type: application/json' -d '{"user":"manager.dev"}'
curl -si -c $T/admin -X POST localhost:5180/api/session -H 'content-type: application/json' -d '{"user":"admin.dev"}'
curl -si -b $T/jar -X POST localhost:5180/api/data/catalogue/Brand -H 'content-type: application/json' -d '{"name":"Lumina"}'
curl -si -b $T/jar -X POST localhost:5180/api/data/catalogue/Category -H 'content-type: application/json' -d '{"name":"Televisions"}'
curl -si -b $T/jar -X POST localhost:5180/api/data/catalogue/Product -H 'content-type: application/json' \
  -d '{"sku":"TV-55-OLED","name":"OLED 55","brand":1,"category":1,"price":"1299.00","warrantyMonths":24,"status":"Draft"}'
curl -si -b $T/jar -X PUT localhost:5180/api/data/catalogue/Product/1 -H 'content-type: application/json' \
  -d '{"sku":"TV-55-OLED","name":"OLED 55 Pro","brand":1,"category":1,"price":"1399.00","warrantyMonths":24,"status":"Draft"}'
curl -si -b $T/jar 'localhost:5180/api/list/catalogue/ProductList?f=name:contains:oled'
curl -si -b $T/jar 'localhost:5180/api/list/catalogue/ProductList?view=DraftProducts'
curl -si -b $T/admin -X DELETE localhost:5180/api/data/catalogue/Product/1   # 204
```

The statuses and bodies are the same as on SQLite and PostgreSQL. To start again, stop the runtime, then
`$SQLCMD -Q "ALTER DATABASE [karu_catalogue] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [karu_catalogue]; DROP LOGIN karu_app"`.
Backend tests use the same container through `KARU_TEST_SQLSERVER`, the connection string of an admin login of an existing
database, for example
`export KARU_TEST_SQLSERVER="Server=localhost,1433;User Id=sa;Password=Karu-dev-2019;Database=karu;TrustServerCertificate=true"`
(create `karu` with `$SQLCMD -Q "CREATE DATABASE karu"`). Each test creates its own login `t_<guid>` with its own user and
schema, allows SNAPSHOT isolation in that database once, and removes everything afterwards. The tests are reported as skipped
when the variable is unset.

**Refused.** A unique string without `max` or with `max` above 850, a unique enum, a string id with `max` above 450, and a
composite key above 900 bytes (SQL Server indexes hold at most 1,700 bytes, primary keys 900) stop at load or at
`karu migrations add`, with a message that names the limit.

**Existing tables.** A feature's `infra/storage/<feature>.yaml` maps its entities to tables and views that already exist on a
`sqlserver` data source, as on PostgreSQL (ADR-0042). The keys are `dialect`, and per entity `mode: mapped`, `schema`, `table`,
`id` (`column`, `generate`, `type`), `columns`, `ignore`, `readOnly`, `softDelete`, `delete` and `owner`. `schema` names a
SQL Server schema (absent: the login's default schema) and `generate: { sequence: <name> }` a sequence (`NEXT VALUE FOR`); both also
work on SQL Server (ADR-0042, amended 2026-12-18). Karu never creates or changes a mapped table, and a model with only mapped entities needs
no `migrations/` folder. `karu db verify <folder> --datasource <name>` compares the mapping with the live tables; `karu db import`
writes the mapping from them (it takes `--schema`, and adds `platformSchema: karu_platform` to the data source).
- **Date-time columns declare their type.** A `datetime`, `datetime2` or `smalldatetime` column holds no time zone. Karu keeps
  UTC wall-clock time in it and needs the physical type declared in a storage file whose `dialect` is `sqlserver`, as `type: timestamp`
  is declared on PostgreSQL. `timestamp` on SQL Server is `rowversion`, so it is never used for a date-time. A missing declaration is
  an error at `karu db verify` and at startup (exit 3):

  ```text
  error Sales.Order Orders.OrderDate: Sales.Order: OrderDate of Orders is datetime2(3) and has no time zone; the mapping must declare `type: datetime2` in a storage file with `dialect: sqlserver`
  ```

  The legacy-orders sample is written for PostgreSQL (`dialect: postgresql`, `type: timestamp`); for SQL Server its storage file has
  `dialect: sqlserver` and `type: datetime2` in place of those (the tests apply exactly these two replacements):

  ```yaml
  dialect: sqlserver
  entities:
    Order:
      mode: mapped
      table: Orders
      id: { column: OrderID, generate: identity }
      columns:
        orderDate: { column: OrderDate, type: datetime2 }   # or datetime2(3), datetime, smalldatetime
      softDelete: { column: CancelledAt, kind: timestamp, type: datetime2 }
  ```

  Values are written as UTC wall-clock time without an offset, bound as the column's own type, and read back as UTC. A database that
  stores local time needs a view or a conversion outside Karu. A `datetimeoffset` column needs no declaration.
- **Generated columns.** A `rowversion` or computed column cannot be written. Map it on a `readOnly` entity or list it in `ignore`;
  a writable entity that maps it is an error at `karu db verify` and at startup. `karu db import` lists such a column in `ignore` and
  prints a note.
- **Triggers.** Tables with triggers are written correctly. A create returns its key through `OUTPUT ... INTO`, which SQL Server
  allows on a table with a trigger. A trigger that does not `SET NOCOUNT ON` needs no change.
- **Row count.** An update or delete counts only the rows its own statement changed (`SELECT @@ROWCOUNT` after the statement), whatever a trigger writes.
  A write that matches no row answers 404 and writes nothing to the table; one that matches the row succeeds.

**Where the database and Karu's in-memory comparison can differ.** Karu adds no `COLLATE` to a mapped column, so an index on it
stays usable. On a column with a case- or accent-insensitive collation (such as `SQL_Latin1_General_CP1_CI_AS`), the database's collation decides
equality, `in`, ordering, unique checks and key lookups; conditions Karu evaluates in memory compare exactly. `contains` and
`startsWith` still fold A to Z, and under such a collation they also fold other letters (and ignore accents, if the collation does):
1. A list filter `eq`, `ne` or `in` matches values that differ only in case or accents. The same condition evaluated in memory does
   not match them: a state-machine guard, a command's `when`, a row filter checked on a single write, a scenario expectation.
2. A unique pre-check refuses a value that differs only in case. An in-memory duplicate check would accept it.
3. Reading a key by `na-east` returns the row stored as `NA-EAST`; the response carries the stored key.
4. Sort order is the collation's linguistic order, not byte order.
5. `'A'` and `'A '` are equal in every collation, and so are two keys that differ only in trailing spaces.

To get the results of the other databases (exact, byte-order text), give the column a binary collation, for example
`ALTER TABLE [Customers] ALTER COLUMN [CompanyName] varchar(40) COLLATE Latin1_General_100_BIN2 NOT NULL;` (Karu does not check the
collation, and never changes a mapped table itself). The reasons are in ADR-0048.

**Changing tables.** `karu migrations add` writes a `sqlserver` script for a changed table like for the other dialects.
Its statements are separated by `GO` lines, so each statement is its own batch. Before it changes a column, the script drops
the indexes and foreign keys that name the column, and creates them again afterwards, so a change that SQL Server would
refuse because of an index goes through. A script with a `karu_review` conversion is refused before anything runs, as
on the other dialects.
Limit: a change of `max` on its own writes no script, because the snapshot does not record `max` for a string that is not an
id. The column keeps its old `nvarchar(n)`: a larger `max` lets the API accept values that the column refuses (SQL Server
error 2628, answered as a 500), and a smaller one is checked by Karu only. Karu resizes the column only when the
field's type or required flag changes in the same migration. To resize it by hand, run, as a login that owns the table
(drop and create again any index that names the column first):
`ALTER TABLE "catalogue_product" ALTER COLUMN "sku" nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL;`
Always give the whole type, the collation and `NULL` or `NOT NULL`: without them SQL Server makes the column nullable and gives it
the database's default collation.

**sql queries.** A model with `kind: sql` queries on a `sqlserver` data source must name a second variable:
`sqlserver: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, readOnlyConnectionEnv: KARU_SQLSERVER_READ }`.
Karu runs the queries with that login, in a transaction that it rolls back, and refuses to start when the login can write.
Create it once, in the application's database, with the application's schema as its default schema
(`<schema>` is the default schema of the application's login, `dbo` when unchanged):

```sql
CREATE LOGIN [karu_reader] WITH PASSWORD = '<a long random password>', CHECK_POLICY = ON;
CREATE USER [karu_reader] FOR LOGIN [karu_reader] WITH DEFAULT_SCHEMA = [<schema>];
ALTER ROLE db_datareader ADD MEMBER [karu_reader];
```

Give the user nothing more than `db_datareader`. At startup, after the migration check and before the column check, the
runtime checks the login and stops with one message for the first problem it finds, in this order (exit 3, except for the unset variable, which is exit 2):
- `readOnlyConnectionEnv` unset or empty: exit 2, `environment variable <VAR> for data source '<ds>' is not set`;
- the login cannot connect: `... the login of readOnlyConnectionEnv cannot connect (SQL Server error <n>).`;
- its default schema is not the one that holds the application's tables: the message gives the `ALTER USER [<user>] WITH DEFAULT_SCHEMA = [<schema>];` to run;
- it holds any permission other than connect, select, references, showplan and the `VIEW ...` permissions, on the server (`sysadmin`), the database, a schema or a table: the message names the permission and what it is on (for example `INSERT on catalogue_brand`). Ownership, `ALTER`, `CONTROL`, `EXECUTE` and the `CREATE ...` permissions count as writing.

The value of either variable is never logged or printed; the messages name the data source and the variable only. A statement that
fails at run time is logged as `Database query failed (error code <n>).`, where `<n>` is SQL Server's error number (for example 8134,
divide by zero). `karu migrate`, `karu migrations` and `karu db` never read `readOnlyConnectionEnv`. A model without sql queries needs no reader.
A `.sqlserver.sql` file is sent as one batch: it must not contain `GO` lines, and its parameters are written `@name`.

**Adding SQL Server to an application that already has migrations.** `karu migrations add` refuses when the dialect folders
do not hold the same scripts. Delete the `migrations` folder, run `karu migrations add` to write every dialect again, and recreate
each database of the application before `karu migrate`: the regenerated scripts do not match the journal of an existing
database. To keep a database that holds data, leave the new data source out of `infra/datasources.yaml`.

**Parameter limit.** SQL Server accepts at most 2,100 parameters in one statement; Karu allows 2,098 of them because
the driver sends the statement and its parameter list as two more. A request that would bind more values (for example a
list of ids) is refused before any statement is sent, with 422:
`{"errors":[{"field":null,"code":"tooManyValues","message":"This request needs 2500 values in one database statement, but SQL Server accepts at most 2098; send fewer records or values at once."}]}`.
The values are never split across statements.

**Differences from SQLite and PostgreSQL.** Tables Karu creates use the binary collation `Latin1_General_100_BIN2`, so text
compares and sorts by code point, as on PostgreSQL's `C` collation, with these exceptions:
- Trailing spaces do not count in an equality or unique check: `'a'` and `'a '` are the same value (SQL Server pads the shorter value).
- Characters above U+FFFF (such as emoji) sort before the characters U+E000 to U+FFFF, because the column is UTF-16.
- Values that differ only in trailing spaces tie in a sort; their order is not defined.
- A migration that makes a column `unique` fails, and rolls back, when two live rows differ only in trailing spaces (`'a'` and `'a '`), which PostgreSQL accepts as different values.
- A `uuid` column sorts in SQL Server's byte order (the last six bytes first), not in the textual order of SQLite and PostgreSQL.

Sample API test setup distinguishes a single assignment decision (`TestSupport.Decide`)
from completed publication (`SampleApprovalSupport.Publish`). Publication setup inspects
the declared steps, provisions Finance when required, decides ManagerReview as Manager
and FinanceReview as Finance, and restores Manager. OIDC tests use separate provider
identities with persisted roles. Runtime model-copy helpers remove executable scenario
files before altering declarations or rewinding migration history; runner tests retain
and execute those files separately.

### Model scenario runs

Build extensions separately with `dotnet build Karu.slnx`, then run
`dotnet run --project src/Karu.Cli -- test samples/backoffice [catalogue|customers]`
(omit the bracketed selection to run all cases). Use the literal feature name, without brackets.
The runner provisions all dev users, uses private migrated SQLite databases and fixed clocks,
uses Development fake connector bindings, and starts no runtime host, OIDC, scheduler, escalation
or delivery worker. It never points at the deployment database. See the root README and
[scenario grammar](../../docs/design/scenario-test-format.md); external adapters can still have
external/global effects. No count, absence, query, tombstone or audit assertion is supported.
