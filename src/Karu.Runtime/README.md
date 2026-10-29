# Karu.Runtime

ASP.NET Core host. Endpoints:

- `GET /api/metadata`: the computed default UI.
- `GET|POST /api/data/{feature}/{Entity}`: list (`page`, `size`, `sort`, `dir`) and create. A reference is listed as
  `{ "id", "display" }` and posted as the referenced record's integer id.
- `GET /api/query/{feature}/{Query}`: a named query (`page`, `size`, `sort` limited to the selected paths, `dir`),
  `{ items, total, page, size }` with path keys such as `brand.name`.
- `GET /api/lookup/{feature}/{Entity}`: live records as `{ items: [{ id, display }], total }` for pickers (`q`, `size`).
- Optional static web root with SPA fallback.

Every `/api/` response carries `X-Karu-Model-Commit`.

Options (argument, else environment): `--model`/`KARU_MODEL` (required), `--database`/`KARU_DATABASE`,
`--web-root`/`KARU_WEB_ROOT`, `--urls`; `KARU_MODEL_COMMIT` overrides the Git lookup.
Exit codes: 2 = bad options or model errors, 3 = migration status problems (run `karu migrate` / `karu migrations add`).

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
