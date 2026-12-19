# continuous-integration Specification

## Purpose
Checks every push and pull request on GitHub: the platform builds and passes its tests on both dialects, the sample model validates, its migrations match and its scenarios pass, the web app passes its browser tests, dependencies keep open-source licences and agent commits name their requester. It also documents the branch protection that makes those checks binding.

## Requirements

### Requirement: CI workflow triggers and permissions
The repository SHALL hold `.github/workflows/ci.yml` triggered on `push` and `pull_request`. It MUST declare `permissions: contents: read` at workflow level and grant no other permission anywhere. It MUST use no repository secret and no `pull_request_target` trigger. The existing `.github/workflows/sdk-consumers.yml` MUST stay byte-identical.

#### Scenario: Read-only workflow
- **GIVEN** the committed `ci.yml`
- **WHEN** a test parses it
- **THEN** its triggers are exactly `push` and `pull_request`, its only permission is `contents: read`, no job declares `permissions`, and the text contains no `secrets.` expression

#### Scenario: SDK consumer workflow untouched
- **GIVEN** the branch of this change
- **WHEN** `git diff main -- .github/workflows/sdk-consumers.yml` runs
- **THEN** it prints nothing

### Requirement: Actions pinned by commit
Every `uses:` in `ci.yml` MUST name an action by a full 40-character commit SHA followed by a comment with its release tag. An action that `sdk-consumers.yml` already uses MUST use the same SHA as there.

#### Scenario: Pinned actions
- **GIVEN** the committed `ci.yml`
- **WHEN** a test reads every `uses:` value
- **THEN** each matches `owner/repo@<40 hex digits>` followed by `# v<version>`, and `actions/checkout` and `actions/setup-dotnet` use the SHAs from `sdk-consumers.yml`

### Requirement: Failures are not masked
Every job in `ci.yml` MUST declare `timeout-minutes`. No step or job may use `continue-on-error`, and no `run` script may hide a failing command with `|| true`, `|| :`, `set +e` or a pipe whose exit status is lost. Each command MUST run in a shell that stops at the first failing command.

#### Scenario: Strict jobs
- **GIVEN** the committed `ci.yml`
- **WHEN** a test inspects every job and step
- **THEN** each job has a positive `timeout-minutes`, the workflow's `defaults.run.shell` is `bash` (which GitHub runs with `-e -o pipefail`), no `continue-on-error` key exists, and no `run` text contains `|| true`, `|| :` or `set +e`

### Requirement: Backend job
A backend job SHALL build `Karu.slnx` and run `dotnet test Karu.slnx` with a PostgreSQL and a SQL Server 2019 service container, `KARU_TEST_POSTGRES` and `KARU_TEST_SQLSERVER` pointing at them, and a step that creates the SQL Server database first. Each service password is a throwaway value for its container only. The job MUST fail, not pass, when SQL Server tests would be skipped.

#### Scenario: PostgreSQL tests run in CI
- **GIVEN** the committed `ci.yml`
- **WHEN** a test reads the backend job
- **THEN** it declares a `postgres` service with a health check, sets `KARU_TEST_POSTGRES` to a connection string for `localhost:5432`, and has a step running `dotnet test Karu.slnx`

#### Scenario: SQL Server tests run in CI
- **GIVEN** the committed `ci.yml`
- **WHEN** a test reads the backend job
- **THEN** it declares a `sqlserver` service on image `mcr.microsoft.com/mssql/server:2019-latest` with a health check, a step before `dotnet test` that creates database `karu`, `KARU_TEST_SQLSERVER` for `localhost,1433` and database `karu`, and `KARU_TEST_SQLSERVER_REQUIRED` set to `true`

#### Scenario: Skipped SQL Server tests fail the job
- **GIVEN** `KARU_TEST_SQLSERVER_REQUIRED` is `true` and `KARU_TEST_SQLSERVER` is unset
- **WHEN** the backend tests run
- **THEN** the SQL Server server tests fail naming `KARU_TEST_SQLSERVER`, none is reported as skipped, and `dotnet test` exits non-zero

#### Scenario: No secret in the workflow
- **GIVEN** the committed `ci.yml`
- **WHEN** a test reads it
- **THEN** both service passwords are literal test values marked in a comment as throwaway values, and the text contains no `secrets.` expression

### Requirement: Sample model job
A sample job SHALL build `Karu.slnx` (which builds the sample's extension projects) and then run `karu validate`, `karu migrations check` and `karu test` on `samples/backoffice` through the built CLI, each as its own step.

#### Scenario: Sample checks
- **GIVEN** the committed `ci.yml`
- **WHEN** a test reads the sample job
- **THEN** it has a build step followed by separate steps running `validate samples/backoffice`, `migrations check samples/backoffice` and `test samples/backoffice`

### Requirement: Web job
A web job SHALL set up .NET and Node, then in `web/` run `npm ci`, `npm run build`, `npx playwright install --with-deps chromium` and `npx playwright test`. In CI the browser tests MUST retry a failed test at most once and MUST fail when a test is marked `only`. Local runs keep zero retries.

#### Scenario: Browser tests in CI
- **GIVEN** the committed `ci.yml` and `web/playwright.config.ts`
- **WHEN** a test reads them
- **THEN** the web job runs the four commands in that order with working directory `web`, and the config sets `retries` to 1 and `forbidOnly` to true only when `CI` is set

### Requirement: Licence and trailer jobs
A licences job SHALL restore `Karu.slnx`, run `npm ci` in `web/` and run `dotnet run tools/licence-check.cs`. An agent-trailers job SHALL run only for `pull_request` events. It checks out the full history at the pull request head and runs `dotnet run tools/agent-trailer-check.cs` with the event's base and head SHAs passed through environment variables, not interpolated into the script.

#### Scenario: Checks wired into CI
- **GIVEN** the committed `ci.yml`
- **WHEN** a test reads the licences and agent-trailers jobs
- **THEN** the first runs the licence check after both restores; the second has `if: github.event_name == 'pull_request'`, `fetch-depth: 0`, and passes `github.event.pull_request.base.sha` and `head.sha` through `env`

### Requirement: Branch protection documented
The root `README.md` SHALL have a "Branch protection" section listing the GitHub settings for `main` to switch on by hand: pull requests with at least one approving review, the CI jobs as required status checks by their job names, and no force pushes or deletion.

#### Scenario: README lists the settings
- **GIVEN** the root `README.md`
- **WHEN** a test reads its "Branch protection" section
- **THEN** it names required review, every job name of `ci.yml` as a required check, and that force pushes and deletion of `main` are blocked
