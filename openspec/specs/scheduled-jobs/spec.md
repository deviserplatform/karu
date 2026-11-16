# scheduled-jobs Specification

## Purpose
Runs scheduled jobs declared in the infrastructure model: C# job classes on Quartz cron schedules, limited to the
application queries and commands their contracts list, executed as `System` through the normal engines, with a stored
history of every run.

## Requirements

### Requirement: Job binding file
A model MAY have `infra/jobs.yaml` with `jobs:` keyed by PascalCase job names, each `{ schedule: { cron }, contract }`,
and `contracts:` keyed by PascalCase contract names, each `{ kind: job, queries, commands }` where `queries` and
`commands` are lists of qualified names (`Feature.Name`) and at least one list is present. Unknown keys MUST be
positioned schema errors. A model without the file MUST load and start as before.

#### Scenario: Sample jobs file loads
- **GIVEN** `jobs: { NightlyPremiumRefresh: { schedule: { cron: '0 0 2 * * ?' }, contract: RefreshPremiumFlags } }` and `contracts: { RefreshPremiumFlags: { kind: job, queries: [Catalogue.ActiveProducts], commands: [Catalogue.RefreshPremium] } }`
- **WHEN** the model loads
- **THEN** it loads without errors and the job binding holds the job, its schedule and the contract with one query and one command

#### Scenario: Misspelt schedule key
- **GIVEN** a job with `schedule: { crn: '0 0 2 * * ?' }`
- **WHEN** the model loads
- **THEN** a schema error at `crn` in `infra/jobs.yaml` lists `cron`

#### Scenario: Contract of another kind
- **GIVEN** a contract `{ kind: commandHandler, commands: [Catalogue.RefreshPremium] }` in `infra/jobs.yaml`
- **WHEN** the model loads
- **THEN** a schema error at `kind` says job contracts take `kind: job`

### Requirement: Job references checked at load
A job's `contract` MUST name a contract of the file; a contract no job names MUST be a warning. Every listed query
MUST be a named YAML query without required parameters, and every listed command a custom command, both written
`Feature.Name`. Every listed command MUST have exactly `[System]` permission and MUST NOT be an approval's `onApproved`
or `onRejected` command. Violations are KARU710 errors at the value.

#### Scenario: Unknown query with suggestion
- **GIVEN** a contract listing `Catalogue.ActiveProduct`
- **WHEN** the model loads
- **THEN** KARU710 at that item says no query `Catalogue.ActiveProduct` exists and suggests `Catalogue.ActiveProducts`

#### Scenario: Command a user may run
- **GIVEN** a contract listing `Catalogue.DiscontinueProduct`, whose permission is `[Manager]`
- **WHEN** the model loads
- **THEN** KARU710 at that item says a job runs commands as System and the command needs exactly `[System]` permission

#### Scenario: Approval completion command
- **GIVEN** a contract listing `Catalogue.PublishProduct`, the `onApproved` command of `ProductApproval`
- **WHEN** the model loads
- **THEN** KARU710 at that item says the command completes `Catalogue.ProductApproval` and only the approval may run it

#### Scenario: Unqualified name
- **GIVEN** a contract listing `ActiveProducts`
- **WHEN** the model loads
- **THEN** KARU710 at that item says names in `infra/jobs.yaml` are written `Feature.Name` and suggests `Catalogue.ActiveProducts`

#### Scenario: Unused contract
- **GIVEN** a contract that no job names
- **WHEN** the model loads
- **THEN** loading succeeds with a KARU710 warning naming the contract

#### Scenario: Sql query listed
- **GIVEN** a contract listing `Catalogue.BrandSummary`, a sql query
- **WHEN** the model loads
- **THEN** KARU710 at that item says a job cannot run sql queries yet

#### Scenario: Query with a required parameter
- **GIVEN** a contract listing a query whose parameter `brand` is required
- **WHEN** the model loads
- **THEN** KARU710 at that item says a job passes no parameters, so it cannot run a query with the required parameter `brand`; an optional parameter is left out

### Requirement: Cron schedules checked at load
`schedule.cron` MUST be a cron expression in Quartz's format, with a leading seconds field and an optional year
field, as the scheduler parses it. An invalid expression MUST be KARU711 at the value with the parser's reason; a
five-field expression MUST also say that Quartz starts with seconds and suggest the expression with `0 ` in front.

#### Scenario: Five-field cron
- **GIVEN** `schedule: { cron: '0 2 * * *' }`
- **WHEN** the model loads
- **THEN** KARU711 at the value says Quartz cron starts with a seconds field and suggests `0 0 2 * * ?`

#### Scenario: Invalid field
- **GIVEN** `schedule: { cron: '0 0 25 * * ?' }`
- **WHEN** the model loads
- **THEN** KARU711 at the value reports the hour field as out of range

### Requirement: Job classes matched at load
Each job contract SHALL be implemented by exactly one public, non-abstract class with a public parameterless
constructor, named like the contract and deriving from the SDK job base, in the model's extension projects. A missing,
ambiguous or unusable class MUST be KARU933 at the contract in `infra/jobs.yaml`, reported by `karu validate` and at
startup (exit 2).

#### Scenario: Missing job class
- **GIVEN** a contract `RefreshPremiumFlag` and an extension class `RefreshPremiumFlags`
- **WHEN** `karu validate` runs
- **THEN** it reports KARU933 at the contract saying no job class `RefreshPremiumFlag` was found and suggests `RefreshPremiumFlags`

#### Scenario: Two classes with the contract's name
- **GIVEN** classes `RefreshPremiumFlags` deriving from the job base in two extension projects
- **WHEN** the runtime starts
- **THEN** startup fails with exit 2 and KARU933 naming both projects

### Requirement: Job context runs only listed names
A running job SHALL be able to read a page of each query its contract lists and run each command it lists on one
record with an input; any other query or command MUST fail the run with a message naming the contract's lists, without
reading or writing anything.

#### Scenario: Listed query and command
- **GIVEN** the sample job and two Active products
- **WHEN** `RefreshPremiumFlags` reads `Catalogue.ActiveProducts` and runs `Catalogue.RefreshPremium` on each row
- **THEN** both commands succeed and the run is `Succeeded`

#### Scenario: Unlisted command
- **GIVEN** a job class that runs `Catalogue.PublishProduct`, which its contract does not list
- **WHEN** the job runs
- **THEN** the run is `Failed` with a summary naming `Catalogue.PublishProduct` and the listed commands, and no record changed

### Requirement: Jobs run as System through the normal engines
A job's query SHALL go through the query engine with the entity's row filter applied for a caller without a name and
with the single role `System`. A job's command SHALL run through the command engine as `System`, each call in its own
transaction, with availability, input validation, rules, calculations, handlers, audit, events, subscribers and
notifications applied. A refused command MUST return its errors to the job without failing the run.

#### Scenario: Row filter applies to System
- **GIVEN** the sample row filter `ProductsForRole`, which hides Draft products from callers without the Manager role, and a contract listing `Catalogue.AllProducts`
- **WHEN** a job reads `Catalogue.AllProducts`
- **THEN** no Draft product is returned

#### Scenario: Each command in its own transaction
- **GIVEN** a job that runs `Catalogue.RefreshPremium` on products 1 and 2, where a rule refuses product 2
- **WHEN** the job runs on SQLite or PostgreSQL
- **THEN** product 1's change and audit entry are committed, product 2 is unchanged, and the job receives product 2's rule error

#### Scenario: Command that would start an approval
- **GIVEN** a System command listed for a job whose write enters an approval's trigger state
- **WHEN** the job runs it
- **THEN** the command is refused with `approvalUnavailable`, because a run started by System has no requester, and nothing of that command is written

### Requirement: Schedules in UTC without overlap or catch-up
The runtime SHALL schedule each job by its cron expression in UTC. A job MUST NOT run while its previous run is still
going. A fire time missed while the host was down, or while the previous run was going, MUST NOT be run late; the next
run is the next fire time after the host is free.

#### Scenario: Runs on its schedule
- **GIVEN** a fixture job with `cron: '* * * * * ?'`
- **WHEN** the runtime runs for three seconds
- **THEN** at least two `Succeeded` rows exist for the job

#### Scenario: No overlap
- **GIVEN** a fixture job firing every second whose run takes three seconds
- **WHEN** the runtime runs for six seconds
- **THEN** no two of its runs overlap in time

#### Scenario: Schedule in UTC
- **GIVEN** a host whose local time zone is UTC+01:00 and a job with `cron: '0 0 2 * * ?'`
- **WHEN** the next fire time is computed
- **THEN** it is 02:00 UTC

### Requirement: Job run history
Each run SHALL be recorded in `karu_job_run` with the job name, start and finish times in UTC, status `Running`,
`Succeeded` or `Failed`, the error summary of a failed run (exception type and message, at most 1000 characters) and
the running model commit. A failed run MUST NOT stop later runs. At startup, rows left `Running` MUST become `Failed`.

#### Scenario: Failing job records Failed
- **GIVEN** a fixture job that throws `InvalidOperationException("stock feed missing")` on its first run only
- **WHEN** it runs twice
- **THEN** the first row is `Failed` with summary `InvalidOperationException: stock feed missing` and the second is `Succeeded`

#### Scenario: Host stopped during a run
- **GIVEN** a `karu_job_run` row with status `Running` left by a stopped host
- **WHEN** the runtime starts
- **THEN** the row is `Failed` with a finish time and the summary `The host stopped during the run.`

#### Scenario: Same history on every provider
- **GIVEN** the same job and clock on SQLite and PostgreSQL
- **WHEN** it runs once successfully and once with a failure
- **THEN** both databases hold the same two rows apart from ids

### Requirement: One job set applied by rescheduling
The runtime SHALL apply its job set through one reschedule operation: jobs no longer declared are removed, new jobs are
added, and a job whose schedule or contract changed keeps its identity, so a run in progress finishes and the job
still never overlaps itself. Startup uses it; Development hot reload will use it once built.

#### Scenario: Changed schedule
- **GIVEN** a running scheduler with job A every second, a run of A in progress, and a new job set where A runs every two seconds and B is added
- **WHEN** the new job set is applied
- **THEN** the run in progress finishes, A is not run twice at once, A fires every two seconds and B fires on its schedule

#### Scenario: Removed job
- **GIVEN** a running scheduler with job A and a new job set without A
- **WHEN** the new job set is applied
- **THEN** A has no later run

### Requirement: Scheduler only when needed
The runtime SHALL start the scheduler only when the model declares a job or an approval step with `escalate`. When it
declares neither, startup, services and answers MUST be as before. The built-in job `karu.ApprovalEscalation` SHALL run
every minute (`0 * * * * ?`) when any step escalates, and record a run only when it escalated a step or failed.

#### Scenario: Model without jobs or escalation
- **GIVEN** a model without `infra/jobs.yaml` and without `escalate`
- **WHEN** the runtime starts
- **THEN** no scheduler runs and no `karu_job_run` row is ever written

#### Scenario: Quiet escalation runs
- **GIVEN** the sample with no overdue step
- **WHEN** the escalation job runs three times
- **THEN** no `karu_job_run` row exists for `karu.ApprovalEscalation`
