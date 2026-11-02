# Karu.Runtime

ASP.NET Core host. Endpoints:

- `GET /api/metadata`: the effective UI, the computed defaults merged with the features' `<feature>.ui.yaml`
  overrides (ADR-0007; a declared page has `isDefault: false`), computed for the caller's roles (pages, navigation,
  create actions and `recordActions` it may use). The body is serialised once per sorted role set and cached, so callers
  with the same roles get the same bytes; without roles there is one body.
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
postgresql data source), `--web-root`/`KARU_WEB_ROOT`, `--urls`; `KARU_MODEL_COMMIT` overrides the Git lookup.
Exit codes: 2 = bad options, model errors, data source selection errors (unknown name, unset connection variable,
`--database` on postgresql), or `infra/identity.yaml` declaring `devIdentity` outside Development, 3 = migration status problems, including a data source that cannot be reached (run
`karu migrate` / `karu migrations add`). The startup log names the data source and its dialect.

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
dev user (here `manager.dev`, kept in a cookie jar). Product bodies carry no `status`: a new product is Draft, and
`PublishProduct` makes it Active.

```bash
export PATH=$HOME/.dotnet:$PATH
T=$(mktemp -d) && cp -r samples/backoffice $T/backoffice && rm -rf $T/backoffice/data
dotnet run --project src/Karu.Cli -- migrate $T/backoffice
dotnet run --project src/Karu.Runtime -- --model $T/backoffice --environment Development --urls http://localhost:5180   # separate terminal

curl -si -c $T/jar -X POST localhost:5180/api/session -H 'content-type: application/json' -d '{"user":"manager.dev"}'
curl -si -b $T/jar localhost:5180/api/metadata
curl -si -b $T/jar -X POST localhost:5180/api/data/catalogue/Brand -H 'content-type: application/json' -d '{"name":"Lumina"}'
curl -si -b $T/jar -X POST localhost:5180/api/data/catalogue/Category -H 'content-type: application/json' -d '{"name":"Televisions"}'
curl -si -b $T/jar -X POST localhost:5180/api/data/catalogue/Product -H 'content-type: application/json' \
  -d '{"sku":"TV-55-OLED","name":"55\" OLED TV","brand":1,"category":1,"price":"1299.00","warrantyMonths":24}'
curl -si -b $T/jar -X POST localhost:5180/api/command/catalogue/PublishProduct/1
curl -si -b $T/jar 'localhost:5180/api/data/catalogue/Product?sort=brand'
curl -si -b $T/jar localhost:5180/api/query/catalogue/ActiveProducts
curl -si -b $T/jar 'localhost:5180/api/lookup/catalogue/Brand?q=lum'
curl -si -b $T/jar localhost:5180/api/nope        # 404 with { "errors": [...] }
curl -si localhost:5180/api/data/catalogue/Product   # no cookie: 401 unauthenticated
```

Expected: the sign-in is 200 with `"user":{"name":"manager.dev","roles":["Manager","Sales"]}`; metadata 200 with
`modelCommit`; Brand and Category POST 201 with id 1; Product POST 201 with `"brand":{"id":1,"display":"Lumina"}`,
`"price":"1299.00"`, `"status":"Draft"` and `"_actions":["update","PublishProduct"]`; the command 200 with
`"status":"Active"` and `"_actions":["update","DiscontinueProduct"]`; the list holds that product; the query returns
`{"items":[{"id":1,"sku":"TV-55-OLED",...,"brand.name":"Lumina",...}],"total":1,"page":1,"size":20}`; the lookup
returns `{"items":[{"id":1,"display":"Lumina"}],"total":1}`; `/api/nope` is 404 with the error body; the call
without a cookie is 401. Every response carries `X-Karu-Model-Commit` (`unknown` for a copy outside Git).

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

`infra/identity.yaml` declares `devIdentity.users`, each with a `name` and its `roles`. It is for development only:
the runtime refuses to start with exit 2 unless the environment is Development, printing
`infra/identity.yaml declares devIdentity, which is for development only; start the runtime with --environment
Development (or ASPNETCORE_ENVIRONMENT=Development)`. A signed-in dev user is the cookie `karu_dev_user` (its value is
the user name; HttpOnly, SameSite=Strict, Path=/), read by authentication scheme `KaruDev`. The cookie is not signed:
anyone can pick any dev user, which is the point of a development identity.

- `GET /api/session`: `{ "accessChecks", "user": { "name", "roles" } | null, "devUsers": [{ "name", "roles" }] }`.
  A model without roles gives `{"accessChecks":false,"user":null,"devUsers":[]}`.
- `POST /api/session` with `{ "user": "<name>" }`: sets the cookie and returns the same shape. An unknown name is 422
  `{"errors":[{"field":"user","code":"unknownUser",...}]}`; a model without `infra/identity.yaml` is 404.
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

## Run on PostgreSQL

The sample declares a second data source, `postgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }`;
the connection string comes from that variable, never from YAML. Start a local PostgreSQL 17 once (development-only
password):

```bash
podman run -d --name karu-postgres -e POSTGRES_USER=karu -e POSTGRES_PASSWORD=karu \
  -e POSTGRES_DB=karu -p 5432:5432 -v karu-pgdata:/var/lib/postgresql/data docker.io/library/postgres:17-alpine
podman start karu-postgres   # later runs
```

`karu migrate` expects an existing, empty (or already migrated) database. Create one for the sample, point the
variable at it, and migrate and run a temp copy:

```bash
export PATH=$HOME/.dotnet:$PATH
podman exec karu-postgres createdb -U karu karu_backoffice
export KARU_POSTGRES_CONNECTION="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu_backoffice"
T=$(mktemp -d) && cp -r samples/backoffice $T/backoffice && rm -rf $T/backoffice/data
dotnet run --project src/Karu.Cli -- migrate $T/backoffice --datasource postgres   # applied 0001_create_catalogue.sql
dotnet run --project src/Karu.Runtime -- --model $T/backoffice --datasource postgres --urls http://localhost:5180   # separate terminal
```

The startup log ends with `data source postgres, dialect postgresql`. Then run the same curl list as in
[Hand verification](#hand-verification); the statuses and bodies are the same as on SQLite. To start again, stop the
runtime and `podman exec karu-postgres dropdb -U karu karu_backoffice`. Backend tests use the same container through
`KARU_TEST_POSTGRES` (see `AGENTS.md`); they create and drop `t_<guid>` schemas in database `karu`.
