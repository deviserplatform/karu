# Contributing to Karu

Thank you for helping to improve Karu. This page is for people who work on Karu itself. To build an application with Karu, read the [user guide](docs/guide/README.md).

- **Report a bug or suggest an idea** in [GitHub Issues](https://github.com/deviserplatform/karu/issues). For a bug, include the output of `karu --version`, the smallest model that shows the problem, and what you expected.
- **Discuss a larger change first.** Open an issue before you write the code. The [design plan](docs/design/karu-design-plan.md) and the [architecture decisions](docs/adr/README.md) explain how Karu is built and why.

## Prerequisites

- .NET SDK (version in `global.json`), installed in `$HOME/.dotnet`: `export PATH=$HOME/.dotnet:$PATH`
- Node.js and npm (for `web/`)
- Frontend tests only: Chromium and its system libraries for Playwright. Install them once with sudo:
  `cd web && npx playwright install --with-deps chromium`

## Run Karu from source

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

# 2b. Check that the model, its snapshot and the migration scripts agree (exit 1 names each difference, writes nothing)
dotnet run --project src/Karu.Cli -- migrations check samples/backoffice

# 3. Create/update the database (samples/backoffice/data/backoffice.db, git-ignored)
dotnet run --project src/Karu.Cli -- migrate samples/backoffice

# 4. Build the web app, then run the runtime serving API and web app on http://localhost:5180
(cd web && npm ci && npm run build)
dotnet run --project src/Karu.Runtime -- --model "$PWD/samples/backoffice" --web-root "$PWD/web/dist/karu-web/browser" --environment Development --urls http://localhost:5180
```

Use absolute paths for the runtime (`dotnet run --project` starts it in the project folder). Open <http://localhost:5180>. For web development run the runtime as above (without `--web-root` if you like) and,
in a second terminal, `cd web && npx ng serve` (<http://localhost:4200>, `/api` is proxied to port 5180).

## Making a change

1. Create a branch from `main`.
2. Make the change, with tests. Keep to these rules:
   - The application model never refers to the UI or infrastructure models.
   - YAML holds configuration only. Loops, branching and algorithms belong in C# extensions.
   - Data access goes through the query-compiler interface (SqlKata) and Dapper.
   - Schema changes are plain SQL scripts under `migrations/<dialect>/`.
   - Agree on a new NuGet or npm package in an issue first. It must have an open-source licence.
3. Run the tests for what you changed ([Tests](#tests)).
4. Open a pull request against `main`. CI runs the full test suite and the [repository checks](#repository-checks).

AI agents also follow [AGENTS.md](AGENTS.md).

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
| `tests/Karu.Data.Sqlite.Tests` | the SQLite provider: the shared provider tests (`tests/shared`) and the SQLite-only tests: records, commands, computed fields, rules, migrations |
| `tests/Karu.Data.PostgreSql.Tests` | the PostgreSQL provider: the same shared provider tests and the PostgreSQL-only tests (needs `KARU_TEST_POSTGRES`) |
| `tests/shared` | source files compiled into both provider test projects (see [Provider tests](#provider-tests)) |
| `tests/Karu.Extensions.Tests` | the Extension SDK record API, wire format, invoker, discovery and contract matching |
| `tests/Karu.Extensions.Testing.Tests` | the extension test helpers (`ExtensionTestHost`) |
| `tests/Karu.Cli.Tests` | `karu validate`, `test`, `ui`, `migrations add` and `migrate` |
| `tests/Karu.Runtime.Tests` | the HTTP API, startup checks and the sample over HTTP on SQLite and PostgreSQL |
| `tests/Karu.Tools.Tests` | the `tools/` checks (licence check, agent trailer check, release smoke test) and the CI and release workflows |
| `samples/backoffice/extensions/Catalogue.Extensions.Tests` | the sample's calculation and rule, through the test helpers |
| `web/e2e` (Playwright) | the web app against the real runtime, desktop and phone viewports |

### Provider tests

A behaviour that every database provider must show lives once, in `tests/shared/` (namespace `Karu.Tests`, the same
sub-folders as before). Both provider test projects compile that folder with one wildcard item, so each runs the class
under its own provider, with the same class and method names. A shared file names no provider type, namespace or
exception, and has no `#if`.

Each provider test project supplies three things in its `SharedSupport/` folder:

- `TestDb`: a fresh, empty database for one test (`Provider`, `Open()`, `NewProvider()`, `Dispose()`).
- `Dialect`: the literals and small SQL builders in which the databases differ (name, golden file names, id and timestamp
  column types, identity reset, failing triggers, and topic members in `Dialect.<Topic>.cs`). Each member holds the value
  of its own database.
- `GlobalUsings.cs`: `global using Karu.Tests;` and the aliases `DbFact` and `DbTheory`. On SQLite they are `Fact` and
  `Theory`; on PostgreSQL they are `PostgresFact` and `PostgresTheory`, which report a test as skipped when
  `KARU_TEST_POSTGRES` is unset.

Write a test that opens a database as `[DbFact]` or `[DbTheory]`. Tests that need no server (golden SQL, SQL shape,
documentation checks) keep plain `[Fact]` or `[Theory]`, so they also run without `KARU_TEST_POSTGRES`; a class that
holds a `TestDb` field contains only `[DbFact]`/`[DbTheory]` tests. When a few tests of a shared class cannot give the
same result on every database, they stay in a `<Class>Specific` class in that project's own folder, with their original
attributes and assertions. Tests of one database's own behaviour (DDL text, value conversion, error mapping, migrations)
stay in the project and are not shared.

## Repository checks

Dependencies must have open-source licences: `dotnet run tools/licence-check.cs` (after `dotnet restore Karu.slnx` and `npm ci` in `web/`) fails on any other. Agent commits must carry a `Requested-by:` trailer: `dotnet run tools/agent-trailer-check.cs -- main HEAD`. Both are described in [tools/README.md](tools/README.md).

## Model scenarios

Author optional `features/<feature>/<feature>.scenarios.yaml` files using the [scenario format](docs/design/scenario-test-format.md). Build extensions explicitly before running cases; `karu test` loads existing output and never runs an extension build. The following executable fixture has two independent clock cases and needs no custom extensions:

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet build Karu.slnx
dotnet run --no-build --project src/Karu.Cli -- test tests/Karu.Cli.Tests/fixtures/scenarios/command
dotnet run --no-build --project src/Karu.Cli -- test tests/Karu.Cli.Tests/fixtures/scenarios/command clock
```

`test <folder> [feature]` selects exact manifest feature names, such as `catalogue` or `customers`; element references inside YAML use qualifiers such as `Catalogue.Product`. The whole model, including unselected scenarios, is validated first. No selected cases prints `0 scenario(s)` and succeeds without opening databases or resolving runner settings. Each executed case gets its own migrated private SQLite file and fixed clock, then normal engine actions and partial postconditions. Deployment database files stay untouched. Committed reviewed SQLite migrations and their model snapshot are required; PostgreSQL scenario execution is not supported.

PASS/FAIL lines, positioned expected/actual details and counts go to stdout. Usage/preflight diagnostics go to stderr. Exit codes are 0 for a passing or empty selection, 1 for validation/preparation/case/cleanup failure, and 2 for bad arguments or an unknown feature. A failed case does not suppress later independent cases.

The runner uses Development connector bindings and configuration. Choose fake adapters explicitly: real adapters can have external effects that the private database cannot roll back. Extension process globals are also outside database isolation. It starts no OIDC provider, job/escalation scheduler or external notification delivery worker; assertions inspect stored notifications, including pending deliveries. Clock advancement, jobs, external delivery, absence/count and per-step result assertions are excluded. Use synthetic data because mismatch output may include authored field values. See [runner composition and verification](src/Karu.Scenarios/README.md) for details.

The executable backoffice suites contain seven catalogue and four customer cases. Run all cases or
select a feature (every feature is still validated):

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet build Karu.slnx
dotnet run --project src/Karu.Cli -- validate samples/backoffice
dotnet run --project src/Karu.Cli -- test samples/backoffice
dotnet run --project src/Karu.Cli -- test samples/backoffice catalogue
dotnet run --project src/Karu.Cli -- test samples/backoffice customers
```

Product publication now requires ManagerReview followed by FinanceReview. Both are `any`; only the
last approval runs System-only publication. Scenario runs provision the seven dev users automatically.
For API/browser use, sign in Manager and Finance before creating products, then decide their separate
assignments. Finance has Product read permission; Manager's P2D escalation and Admin cancellation
remain. The design pilot's order examples are format/name checks, with unbuilt target contracts.

## Releases

Releases are made on GitHub by `.github/workflows/release.yml` (ADR-0029, ADR-0041), never by pushing a tag. Open **Actions > Release > Run workflow**, keep the branch `main`, type the version (`0.1.3`, or `0.2.0-rc.1` for a prerelease) and run it. The workflow:
1. refuses a version that is not SemVer, a run on another branch, and a version whose tag `v<version>` already exists;
2. builds and smoke-tests everything from the commit `main` was at when the run started;
3. only if every smoke test passed, creates the tag `v<version>` on that commit together with the GitHub Release;
4. pushes the packages to nuget.org.

The GitHub Release holds:
- one self-contained bundle per platform (`karu-<version>-<rid>.zip` or `.tar.gz`, with `bin/karu`, `bin/karu-runtime`, `web/` and `schemas/`);
- seven NuGet packages: the six extension SDK packages (`Karu.Extensions.*`, `Karu.Model`, `Karu.Metamodel`) and the CLI as a .NET tool, `Karu.Cli` (ADR-0040);
- `SHA256SUMS.txt`.

After the GitHub Release, the `nuget` job pushes the same seven packages to nuget.org (ADR-0039). Each bundle and the packages are smoke-tested by `tools/release-smoke.cs` first (see [tools/README.md](tools/README.md)). Both executables print their version with `--version`; local builds report `0.0.0-dev`.

- **Dry run.** Check **dry_run** to build and smoke-test without publishing: no tag, no GitHub Release, no nuget.org. It works on any branch, so you can try a branch before merging it. The files are uploaded as workflow artifacts.
- **A run fails before the release.** Nothing was published and no tag exists. Fix `main` and run the same version again.
- **The `nuget` job fails.** Rerun it (Re-run failed jobs) once the cause is fixed. The GitHub Release and the tag stay as they are.
- **Don't create releases or `v*` tags by hand.** A pushed tag starts nothing, and an existing tag blocks that version: the run refuses it.

### Publishing to nuget.org

The `nuget` job uses [trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing): it trades the job's GitHub OIDC token for a nuget.org API key that lasts one hour, so no API key is stored. Set it up once, by hand:

1. On nuget.org, sign in, open your user name > **Trusted Publishing** and add a policy: repository owner `deviserplatform`, repository `karu`, workflow file `release.yml` (the file name only), environment `nuget`. Pick the owner (you or an organisation) that will own the `Karu.*` packages. If you narrow the policy to package names, the pattern must cover all seven, `Karu.Cli` included.
2. On GitHub, open the repository's Settings > Environments and create the environment `nuget`. Add the environment secret `NUGET_USER` with the nuget.org profile name (not the email address) of the user who created the policy. Optionally, limit deployments to the branch `main` and add required reviewers to approve each publish. A private repository on the GitHub Free plan has no environments: add `NUGET_USER` as a repository secret instead (Settings > Secrets and variables > Actions), and leave the policy's environment empty.
3. Run a release within 7 days. A new policy is only temporarily active until its first successful publish. If the window passes, restart it on nuget.org.

If the job fails, fix the cause and rerun it (Re-run failed jobs). `--skip-duplicate` skips the packages that were already pushed. A version on nuget.org cannot be deleted, only unlisted.
