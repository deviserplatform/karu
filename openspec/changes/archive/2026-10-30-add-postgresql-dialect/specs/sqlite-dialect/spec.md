# Spec Delta

## MODIFIED Requirements

### Requirement: Golden SQL across dialect compilers
A test SHALL compile each test query with the SQLite and PostgreSQL providers' query compilers and with the SQL
Server compiler of the query library, and compare the SQL with stored golden files, without a database server.

#### Scenario: Compiler output changes
- **GIVEN** a change that alters the compiled SQL for any of the three compilers
- **WHEN** the backend tests run
- **THEN** the golden-SQL test fails and shows the differing SQL

### Requirement: Engines stay database-neutral
Among production projects, only the SQLite provider MAY directly reference the SQLite driver, only the
PostgreSQL provider MAY directly reference the PostgreSQL driver, and only the shared query-compilation part
used by both providers MAY directly reference the query compilation library. Their types MUST NOT be usable at
compile time by projects that reference them. The provider selection part, runtime host and CLI MAY reference
the provider projects to select one at startup.

#### Scenario: Engine references a driver
- **GIVEN** a change that adds a direct reference to the SQLite driver, the PostgreSQL driver or the query library in an engine, metamodel, model, UI, runtime or CLI project
- **WHEN** the backend tests run
- **THEN** a test fails naming the project and the reference

#### Scenario: Provider references the other driver
- **GIVEN** a change that adds a direct reference to the PostgreSQL driver in the SQLite provider
- **WHEN** the backend tests run
- **THEN** a test fails naming the project and the reference
