# Karu.Runtime

ASP.NET Core host: `GET /api/metadata`, `GET|POST /api/data/{feature}/{Entity}`, optional static web root with SPA fallback.
Every `/api/` response carries `X-Karu-Model-Commit`.

Options (argument, else environment): `--model`/`KARU_MODEL` (required), `--database`/`KARU_DATABASE`,
`--web-root`/`KARU_WEB_ROOT`, `--urls`; `KARU_MODEL_COMMIT` overrides the Git lookup.
Exit codes: 2 = bad options or model errors, 3 = migration status problems (run `karu migrate` / `karu migrations add`).

## Hand verification (task 12.6)

Run against a temp copy so the repository stays clean:

```bash
export PATH=$HOME/.dotnet:$PATH
T=$(mktemp -d) && cp -r samples/backoffice $T/backoffice
dotnet run --project src/Karu.Cli -- migrate $T/backoffice
dotnet run --project src/Karu.Runtime -- --model $T/backoffice --urls http://localhost:5180   # separate terminal

curl -si localhost:5180/api/metadata
curl -si -X POST localhost:5180/api/data/catalogue/Product -H 'content-type: application/json' \
  -d '{"sku":"TV-55-OLED","name":"55\" OLED TV","brand":"Lumina","category":"Televisions","price":"1299.00","warrantyMonths":24}'
curl -si localhost:5180/api/data/catalogue/Product
curl -si localhost:5180/api/nope        # 404 with { "errors": [...] }
```

Observed: metadata 200 with `modelCommit`, POST 201 `{"id":1,...,"price":"1299.00"}`, list 200 with that product,
`/api/nope` 404 error body, all with `X-Karu-Model-Commit` (`unknown` for a copy outside Git).
