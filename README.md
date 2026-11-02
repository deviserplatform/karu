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
# Builds Karu and the sample's extension project (samples/backoffice/extensions/Catalogue.Extensions). Karu never
# builds extensions: validate and the runtime load its bin/ output, and report KARU912 when it is not built.
dotnet build Karu.slnx

# 1. Validate the model and match the built extension against its contracts
dotnet run --project src/Karu.Cli -- validate samples/backoffice

# 2. Write a migration after changing the model (the pilot already has 0001_create_catalogue.sql and 0002_add_premium.sql)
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

`web/e2e/serve.sh` builds the sample's extension project, copies `samples/backoffice` to a temp directory, migrates
it, and serves it on port 5180. PostgreSQL tests run when `KARU_TEST_POSTGRES` is set (see `AGENTS.md`) and are
reported as skipped otherwise.

| Project | Covers |
| --- | --- |
| `tests/Karu.Metamodel.Tests` | the immutable metamodel types |
| `tests/Karu.Model.Tests` | YAML loading, schema and rule diagnostics, the pilot model |
| `tests/Karu.Ui.Tests` | default and effective UI metadata |
| `tests/Karu.Data.Tests` | query resolution, user filters, views, migration diffs |
| `tests/Karu.Data.Providers.Tests` | data-source selection and multi-dialect script plans |
| `tests/Karu.Data.Sqlite.Tests` | the SQLite provider: records, commands, computed fields, rules, migrations |
| `tests/Karu.Data.PostgreSql.Tests` | the PostgreSQL provider, the same scenarios (needs `KARU_TEST_POSTGRES`) |
| `tests/Karu.Extensions.Tests` | the Extension SDK record API, wire format, invoker, discovery and contract matching |
| `tests/Karu.Extensions.Testing.Tests` | the extension test helpers (`ExtensionTestHost`) |
| `tests/Karu.Cli.Tests` | `karu validate`, `ui`, `migrations add` and `migrate` |
| `tests/Karu.Runtime.Tests` | the HTTP API, startup checks and the sample over HTTP on SQLite and PostgreSQL |
| `samples/backoffice/extensions/Catalogue.Extensions.Tests` | the sample's calculation and rule, through the test helpers |
| `web/e2e` (Playwright) | the web app against the real runtime, desktop and phone viewports |
