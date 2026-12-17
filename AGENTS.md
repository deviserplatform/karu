# AGENTS.md

## Build and test
- Backend build: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx`
- Backend tests: `export PATH=$HOME/.dotnet:$PATH && dotnet test Karu.slnx`
- Frontend tests: `cd web && npm ci && npm run build && npx playwright test`
- PostgreSQL tests run when `KARU_TEST_POSTGRES` is set (for example `export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"` with the dev-only podman container from `src/Karu.Runtime/README.md`) and are reported as skipped otherwise.
- Model validation: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice`; the mapped sample: `dotnet run --project src/Karu.Cli -- validate samples/legacy-orders`
- Host notes: the dotnet SDK lives in `$HOME/.dotnet` (export PATH as above); Playwright needs Chromium and its system libraries, installed once with `cd web && sudo npx playwright install --with-deps chromium`. Without sudo, `playwright.config.ts` picks up libraries unpacked into the git-ignored `web/.pw-libs/` if present.

## Architecture rules
- The application model never references the UI or infrastructure models.
- YAML holds configuration only; loops, branching and algorithms go to C# extensions.
- Data access goes through the query-compiler interface (SqlKata) and Dapper.
- Schema changes are pure SQL scripts under migrations/<dialect>/.

## Dependencies
- Open-source licences only. No commercial packages and no paid tiers.
- Do not add a NuGet or npm package unless the task says so.
- The one exception is Microsoft's SQL Server driver: its native Windows library `Microsoft.Data.SqlClient.SNI.runtime` is under Microsoft's licence terms (ADR-0047).

## Working rules for agents
- Never edit files under openspec/ unless the task is an OpenSpec task.
- Run the tests for what you changed before reporting done.
- Commit messages: "<change>: group <n>" for delegated work.

## Design
- Design plan: docs/design/karu-design-plan.md
- Decisions: docs/adr/