# Karu

Model-driven application platform: a YAML model (`samples/backoffice`) becomes a database, an HTTP API and a
web UI. See `docs/design/karu-design-plan.md` and `docs/adr/`.

## Prerequisites

- .NET SDK (version in `global.json`), installed in `$HOME/.dotnet`: `export PATH=$HOME/.dotnet:$PATH`
- Node.js and npm (for `web/`)
- Frontend tests only: Chromium and its system libraries for Playwright. Install them once with sudo:
  `cd web && npx playwright install --with-deps chromium`

## Quickstart

Run from the repository root.

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet build Karu.slnx

# 1. Validate the model
dotnet run --project src/Karu.Cli -- validate samples/backoffice

# 2. Write a migration after changing the model (the pilot already has 0001_create_product.sql)
dotnet run --project src/Karu.Cli -- migrations add samples/backoffice

# 3. Create/update the database (samples/backoffice/data/backoffice.db, git-ignored)
dotnet run --project src/Karu.Cli -- migrate samples/backoffice

# 4. Build the web app, then run the runtime serving API and web app on http://localhost:5180
(cd web && npm ci && npm run build)
dotnet run --project src/Karu.Runtime -- --model "$PWD/samples/backoffice" --web-root "$PWD/web/dist/karu-web/browser" --urls http://localhost:5180
```

Use absolute paths for the runtime (`dotnet run --project` starts it in the project folder). Open <http://localhost:5180>. For web development run the runtime as above (without `--web-root` if you like) and,
in a second terminal, `cd web && npx ng serve` (<http://localhost:4200>, `/api` is proxied to port 5180).

## Tests

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet build Karu.slnx && dotnet test Karu.slnx
(cd web && npm ci && npm run build && npx playwright test)   # starts the real runtime via web/e2e/serve.sh
```

`web/e2e/serve.sh` copies `samples/backoffice` to a temp directory, migrates it, and serves it on port 5180.
