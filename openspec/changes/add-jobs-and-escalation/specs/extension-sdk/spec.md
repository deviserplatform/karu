# Spec Delta

## ADDED Requirements

### Requirement: Job base and context
The SDK SHALL provide a job base class with one asynchronous run method taking a job context. The context SHALL give
the job name, the run id, the current UTC time from the platform clock, a cancellation token that fires when the host
stops, a paged query read by qualified query name, and a command run by qualified command name with a record id and an
input map. It MUST NOT expose connections, services or the model.

#### Scenario: Sample job
- **GIVEN** `RefreshPremiumFlags` deriving from the job base
- **WHEN** it reads `Catalogue.ActiveProducts` page by page and runs `Catalogue.RefreshPremium` for each row id
- **THEN** it compiles against the SDK alone and every row is visited once

#### Scenario: Refused command result
- **GIVEN** a job that runs a command its rule refuses
- **WHEN** the run method reads the command result
- **THEN** the result is not ok, has status `invalid` and carries the rule's field errors

### Requirement: Job values in the JSON wire format
Query rows and command inputs in the job context SHALL use the JSON wire format of the extension SDK: exact decimals,
dates as `yyyy-MM-dd`, UTC datetimes, references as ids, and paths such as `brand.name` as names.

#### Scenario: Query row values
- **GIVEN** a row of `Catalogue.ActiveProducts` with price `1299.00` and brand Acme
- **WHEN** a job reads it
- **THEN** `Get<decimal>("price")` is `1299.00`, `Get<string>("brand.name")` is `Acme` and `Id` is the product id

### Requirement: Test helpers for jobs
The test helpers SHALL run a job class against a fake job context built from the model's `infra/jobs.yaml`: tests set
the rows each listed query returns and the result of each listed command, read the commands run in order, and set the
clock. A query or command the contract does not list MUST fail with the runtime's message.

#### Scenario: Unit test of the sample job
- **GIVEN** the sample model folder, the sample extension assembly, and two fake rows of `Catalogue.ActiveProducts`
- **WHEN** a test runs `RefreshPremiumFlags` through the helper
- **THEN** the recorded calls are `Catalogue.RefreshPremium` for both row ids, in order

#### Scenario: Unlisted name in a test
- **GIVEN** a job class that runs `Catalogue.PublishProduct`
- **WHEN** a test runs it through the helper
- **THEN** the helper throws with the message naming the contract's listed commands
