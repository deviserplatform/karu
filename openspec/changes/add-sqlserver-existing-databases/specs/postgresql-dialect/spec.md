## MODIFIED Requirements

### Requirement: Shared behaviour tests on every provider
Provider behaviour tests (records, queries, views, filters, commands, events, approvals, audit, notifications, jobs,
mapped entities, record keys) SHALL exist once and run on every supported database, except a named list left out of
a database until it supports the feature. Only tests of one database's own SQL, storage, errors or catalog MAY exist
for one database. PostgreSQL runs MUST use `KARU_TEST_POSTGRES` and be reported skipped when it is unset.

#### Scenario: No test server
- **GIVEN** `KARU_TEST_POSTGRES` is unset
- **WHEN** the backend tests run
- **THEN** the PostgreSQL database tests are reported as skipped and the golden DDL and SQL tests for PostgreSQL still run

#### Scenario: Test server available
- **GIVEN** `KARU_TEST_POSTGRES` holds the connection string of the local podman PostgreSQL container
- **WHEN** the backend tests run
- **THEN** the PostgreSQL database tests run, each in its own empty schema that is dropped afterwards

#### Scenario: One copy runs on every database
- **GIVEN** a provider behaviour test that is not about one database's SQL text, storage, errors or catalog, and not on the left-out list of a database
- **WHEN** the backend tests run with `KARU_TEST_POSTGRES` and `KARU_TEST_SQLSERVER` set
- **THEN** the same test, from one source file and under the same class and method name, runs and passes on SQLite, on PostgreSQL and on SQL Server

#### Scenario: A changed assertion reaches every database
- **GIVEN** a developer changes an assertion in a shared provider behaviour test
- **WHEN** the backend tests run
- **THEN** every provider test project that runs that test runs the changed assertion, and no second copy of the test exists to edit

#### Scenario: Moving tests loses none
- **GIVEN** the list of test names each provider test project reported before the tests were shared
- **WHEN** the shared tests are in place and the backend tests run with `KARU_TEST_POSTGRES` set
- **THEN** every listed test still exists, every test listed for one database only has a counterpart on the other or a recorded reason, and neither project passes fewer tests than before

#### Scenario: Left-out tests are named
- **GIVEN** the SQL Server test project, which runs the shared tests of mapped entities, record keys and composite keys
- **WHEN** a reviewer reads its project file
- **THEN** each left-out shared file is named there with the reason it cannot run on SQL Server, none is left out for a later change, and no other shared file is left out
