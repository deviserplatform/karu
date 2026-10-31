# Karu.Runtime

ASP.NET Core host. Endpoints:

- `GET /api/metadata`: the effective UI, the computed defaults merged with the features' `<feature>.ui.yaml`
  overrides (ADR-0007; a declared page has `isDefault: false`).
- `GET|POST /api/data/{feature}/{Entity}`: list (`page`, `size`, `sort`, `dir`) and create. A reference is listed as
  `{ "id", "display" }` and posted as the referenced record's integer id.
- `GET|PUT /api/data/{feature}/{Entity}/{id}`: read and update one live record. `GET` returns 200 with the record in
  the shape of a list item. `PUT` takes every declared field, with the create rules (a field left out becomes null,
  `required` still applies; a body `id` or `deletedAt` is a 422), and returns 200 with the stored record. An id that is
  not a positive whole number, or has no live record (never created or soft-deleted), is 404
  `{"errors":[{"field":null,"code":"notFound","message":"catalogue/Product 7 was not found."}]}`, and nothing is
  written. Field errors are 422, a body that is not JSON is 400 (`malformedJson`).
- `GET /api/query/{feature}/{Query}`: a named query (`page`, `size`, `sort` limited to the selected paths, `dir`),
  `{ items, total, page, size }` with path keys such as `brand.name`. It ignores `f`.
- `GET /api/list/{feature}/{Page}`: the grid query of a list page declared in `<feature>.ui.yaml`, answered like the
  query endpoint, plus repeated user filters `f=<path>:<op>:<value>` (split at the first two colons, ANDed with the
  query's `where`). The path must be one of the page's `userFilters` and the op one its type offers; a reference takes
  an id, `isNull` takes `true`/`false`. Invalid filters are 400 with field `f` and code `filterSyntax`,
  `filterNotAllowed`, `filterOp` or `filterValue`. A page without a declared grid (a computed page such as
  `BrandList`) is 404 `Unknown list page 'catalogue/BrandList'.`
- `GET /api/lookup/{feature}/{Entity}`: live records as `{ items: [{ id, display }], total }` for pickers (`q`, `size`).
- Optional static web root with SPA fallback.

Every `/api/` response carries `X-Karu-Model-Commit`.

Options (argument, else environment): `--model`/`KARU_MODEL` (required), `--datasource`/`KARU_DATASOURCE` (a name
from `infra/datasources.yaml`, default `default`), `--database`/`KARU_DATABASE` (SQLite file override; refused for a
postgresql data source), `--web-root`/`KARU_WEB_ROOT`, `--urls`; `KARU_MODEL_COMMIT` overrides the Git lookup.
Exit codes: 2 = bad options, model errors or data source selection errors (unknown name, unset connection variable,
`--database` on postgresql), 3 = migration status problems, including a data source that cannot be reached (run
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

Run against a temp copy so the repository stays clean:

```bash
export PATH=$HOME/.dotnet:$PATH
T=$(mktemp -d) && cp -r samples/backoffice $T/backoffice && rm -rf $T/backoffice/data
dotnet run --project src/Karu.Cli -- migrate $T/backoffice
dotnet run --project src/Karu.Runtime -- --model $T/backoffice --urls http://localhost:5180   # separate terminal

curl -si localhost:5180/api/metadata
curl -si -X POST localhost:5180/api/data/catalogue/Brand -H 'content-type: application/json' -d '{"name":"Lumina"}'
curl -si -X POST localhost:5180/api/data/catalogue/Category -H 'content-type: application/json' -d '{"name":"Televisions"}'
curl -si -X POST localhost:5180/api/data/catalogue/Product -H 'content-type: application/json' \
  -d '{"sku":"TV-55-OLED","name":"55\" OLED TV","brand":1,"category":1,"price":"1299.00","warrantyMonths":24,"status":"Active"}'
curl -si 'localhost:5180/api/data/catalogue/Product?sort=brand'
curl -si localhost:5180/api/query/catalogue/ActiveProducts
curl -si 'localhost:5180/api/lookup/catalogue/Brand?q=lum'
curl -si localhost:5180/api/nope        # 404 with { "errors": [...] }
```

Expected: metadata 200 with `modelCommit`; Brand and Category POST 201 with id 1; Product POST 201 with
`"brand":{"id":1,"display":"Lumina"}` and `"price":"1299.00"`; the list holds that product; the query returns
`{"items":[{"id":1,"sku":"TV-55-OLED",...,"brand.name":"Lumina",...}],"total":1,"page":1,"size":20}`; the lookup
returns `{"items":[{"id":1,"display":"Lumina"}],"total":1}`; `/api/nope` is 404 with the error body. Every response
carries `X-Karu-Model-Commit` (`unknown` for a copy outside Git).

### Records by id and list pages

Use a model with a UI file, for example the test fixture `tests/Karu.Runtime.Tests/fixtures/catalogue-ui` (the sample
plus `features/catalogue/catalogue.ui.yaml`, whose `ProductList` runs query `AllProducts` with
`userFilters: [sku, name, brand, category, status]`). Copy, migrate and start it as above
(`cp -r tests/Karu.Runtime.Tests/fixtures/catalogue-ui $T/backoffice`), create Lumina, Televisions and TV-55-OLED with
the POSTs above, then:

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
