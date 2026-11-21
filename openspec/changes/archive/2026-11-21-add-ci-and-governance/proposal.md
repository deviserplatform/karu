# Proposal: add-ci-and-governance

## Why

Phase 5.3: MVP exit criterion 3 (ADR-0020) and the design plan's "Traceability and tooling" rules need every change checked by CI and every author named. Today only `sdk-consumers.yml` runs on GitHub; nothing checks that a model change came with its migration, that dependencies stay open source, or that agent commits name the person who asked for them.

## What Changes

- New CLI command `karu migrations check <folder>`. It exits 1 and names each difference when the model differs from `migrations/model-snapshot.json` (entity or field added, removed, renamed or changed). It also exits 1 when a declared dialect has no script for a number that another declared dialect has, or when the two dialects name that script differently. It writes nothing and opens no database. It is added to the CLI usage text and the README.
- Taken as the recommended option after an unanswered clarification, please review (design D1): `migrations check` also fails on an unreplaced `karu_review(...)` placeholder in any declared dialect's script. Today `karu migrate` refuses these only for the dialect it applies, so CI would never see one in a PostgreSQL script.
- New `.github/workflows/ci.yml`, on push and pull_request, with `permissions: contents: read`. Every action is pinned by full commit SHA with a version comment, and every job has a timeout. Jobs:
  - backend: `dotnet build`, then `dotnet test Karu.slnx` against a PostgreSQL service container with `KARU_TEST_POSTGRES` set.
  - sample: `karu validate`, `karu migrations check` and `karu test` on `samples/backoffice`.
  - web: `npm ci`, `npm run build`, `npx playwright install --with-deps chromium` and `npx playwright test`.
  - licences: the licence check.
  - agent trailers: the trailer check, on pull_request only.
  `sdk-consumers.yml` stays byte-identical.
- New licence check: a .NET 10 file-based app `tools/licence-check.cs`, run with `dotnet run tools/licence-check.cs`. It reads NuGet licences from every solution project's `obj/project.assets.json` and the package cache, and npm licences from every package under `web/node_modules`, including nested ones. It compares them with `tools/licences.allow.txt`, which holds SPDX ids plus named package exceptions, each with a required reason. It fails naming package, version and licence. Design D6 lists every exception the current dependency tree needs.
- App repository kit in `samples/backoffice/`, per ADR-0011:
  - `.vscode/settings.json` maps `app.yaml`, `*.app.yaml`, `*.ui.yaml`, `*.scenarios.yaml` and the five `infra/*.yaml` files to the platform schemas, with YAML 1.2 and SchemaStore off.
  - `.vscode/extensions.json` recommends `redhat.vscode-yaml`.
  - `.vscode/tasks.json` holds a validate task with a problem matcher that puts validator errors in the Problems panel.
  - `AGENTS.md` is an agent guide for app repositories. It covers folder layout, which files each role owns, naming, the validate/test/migrations commands, the rule never to hand-edit a generated migration without saying so in the commit, commit trailers, and how Hermes sets its own git author.
  - `CODEOWNERS.example` gives BAs `features/`, designers `themes/`, and developers `extensions/` and `migrations/`.
- Agent identity: `.github/agent-authors.txt` lists agent author emails. A file-based app `tools/agent-trailer-check.cs` fails a pull request when any commit in its base..head range, merge commits included, is authored by a listed email and has no non-empty `Requested-by:` trailer. Hermes commits as `Hermes (agent) <hermes@agents.karu.invalid>` (design D1, please review).
- A short "Branch protection" section in the root `README.md`: required review, the required CI checks by job name, and no force push or deletion on `main`. These are switched on by hand in GitHub.
- `web/playwright.config.ts` gets at most one retry and `forbidOnly` when `CI` is set (phase plan risk table). Local runs are unchanged.

## Capabilities

### New Capabilities

- `continuous-integration`: the CI workflow (triggers, permissions, pinned actions, timeouts, jobs and the commands they run) and the documented branch protection settings.
- `licence-check`: the allow list format, which NuGet and npm packages are checked, how licences are read and matched, exceptions, and failure output.
- `app-repository-kit`: the VS Code workspace files, the agent guide and the CODEOWNERS example shipped with an app repository.
- `agent-commits`: the agent author list, the `Requested-by:` trailer rule and its pull request check.

### Modified Capabilities

- `schema-migrations`: adds a read-only `karu migrations check` command (snapshot drift, dialect script alignment by number, unreplaced placeholders). Existing requirements are unchanged.

## Impact

Relies on ADR-0006 (generated migrations, model snapshot, review placeholders), ADR-0011 (VS Code, JSON Schemas, validate task), ADR-0017 (scenario tests and Playwright run in CI) and ADR-0020 (exit criterion 3: traceability). ADR-0021 (one shared snapshot, a script set per dialect) constrains the alignment check.

Models touched: none. No application, UI or infrastructure keyword, schema, sample model file, migration or snapshot changes. The sample gains only editor, guide and ownership files that the model loader does not read.

Affected areas:
- `src/Karu.Data/Migrations`: a new read-only check, reusing `ModelSnapshot`, `ScriptFiles` and `ReviewPlaceholder`.
- `src/Karu.Cli/Program.cs`: dispatch and usage text.
- New `tools/` with two file-based apps and the allow list.
- New `tests/Karu.Tools.Tests`, added to `Karu.slnx`.
- New `.github/workflows/ci.yml` and `.github/agent-authors.txt`.
- `web/playwright.config.ts`, the sample kit files, README, ADR amendments and design-plan status lines.

No new NuGet or npm package and no version change. The new test project uses the xunit, test SDK and runner versions the other test projects already use. `actions/setup-node` is the only new action; it is pinned by SHA. Branch protection itself is a GitHub setting the owner switches on by hand; this change only documents it.
