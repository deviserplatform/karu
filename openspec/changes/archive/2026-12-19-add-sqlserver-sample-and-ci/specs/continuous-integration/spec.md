## MODIFIED Requirements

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
