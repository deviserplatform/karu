# AGENTS.md

## Build and test
- Backend build: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx`
- Backend tests: `export PATH=$HOME/.dotnet:$PATH && dotnet test Karu.slnx`
- Frontend tests: `cd web && npm ci && npm run build && npx playwright test`
- Model validation: `export PATH=$HOME/.dotnet:$PATH && dotnet run --project src/Karu.Cli -- validate samples/backoffice`
- Host notes: the dotnet SDK lives in `$HOME/.dotnet` (export PATH as above); on WSL without sudo Playwright's Chromium libs come from `web/.pw-libs/` (loaded by `playwright.config.ts`, git-ignored).

## Architecture rules
- The application model never references the UI or infrastructure models.
- YAML holds configuration only; loops, branching and algorithms go to C# extensions.
- Data access goes through the query-compiler interface (SqlKata) and Dapper.
- Schema changes are pure SQL scripts under migrations/<dialect>/.

## Dependencies
- Open-source licences only. No commercial packages and no paid tiers.
- Do not add a NuGet or npm package unless the task says so.

## Working rules for agents
- Never edit files under openspec/ unless the task is an OpenSpec task.
- Run the tests for what you changed before reporting done.
- Commit messages: "<change>: group <n>" for delegated work.

## Design
- Design plan: docs/design/karu-design-plan.md
- Decisions: docs/adr/