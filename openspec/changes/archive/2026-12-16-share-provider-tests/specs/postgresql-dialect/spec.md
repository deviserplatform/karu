## MODIFIED Requirements

### Requirement: Shared behaviour tests on every provider
The provider behaviour tests (records, queries, views and filters, commands, events, approvals, audit, notifications, jobs,
mapped entities, record keys) SHALL exist once and run against every supported database. Only tests of one database's own
SQL text, storage, error mapping, schema reader or catalog MAY exist for one database alone. PostgreSQL runs MUST use the
server named by `KARU_TEST_POSTGRES` and MUST be reported as skipped, not passed or failed, when it is unset.

#### Scenario: No test server
- **GIVEN** `KARU_TEST_POSTGRES` is unset
- **WHEN** the backend tests run
- **THEN** the PostgreSQL database tests are reported as skipped and the golden DDL and SQL tests for PostgreSQL still run

#### Scenario: Test server available
- **GIVEN** `KARU_TEST_POSTGRES` holds the connection string of the local podman PostgreSQL container
- **WHEN** the backend tests run
- **THEN** the PostgreSQL database tests run, each in its own empty schema that is dropped afterwards

#### Scenario: One copy runs on every database
- **GIVEN** a provider behaviour test that is not about one database's SQL text, storage, errors or catalog
- **WHEN** the backend tests run with `KARU_TEST_POSTGRES` set
- **THEN** the same test, from one source file and under the same class and method name, runs and passes on SQLite and on PostgreSQL

#### Scenario: A changed assertion reaches every database
- **GIVEN** a developer changes an assertion in a shared provider behaviour test
- **WHEN** the backend tests run
- **THEN** both the SQLite and the PostgreSQL test projects run the changed assertion, and no second copy of the test exists to edit

#### Scenario: Moving tests loses none
- **GIVEN** the list of test names each provider test project reported before the tests were shared
- **WHEN** the shared tests are in place and the backend tests run with `KARU_TEST_POSTGRES` set
- **THEN** every listed test still exists, every test listed for one database only has a counterpart on the other or a recorded reason, and neither project passes fewer tests than before
