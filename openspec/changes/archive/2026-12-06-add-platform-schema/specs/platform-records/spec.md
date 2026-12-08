# Spec Delta

## MODIFIED Requirements

### Requirement: Versioned platform migrations
The runtime MUST apply versioned platform SQL migrations before synchronizing registries or serving requests. Platform migrations SHALL have a separate journal, serialize concurrent startup, and run transactionally. A failed migration MUST prevent startup and leave neither partial schema nor its journal entry. Application migrations MUST remain operator-applied. On a PostgreSQL data source with `platformSchema`, the platform tables and the platform journal SHALL be created in that schema, with the same scripts and checksums as without it.

#### Scenario: Fresh and repeated startup
- **GIVEN** a database with all application migrations applied and no platform tables
- **WHEN** the runtime starts twice on SQLite or PostgreSQL
- **THEN** the platform tables and journal are created once, registry synchronization succeeds twice, and no application script is applied by startup

#### Scenario: Fresh and repeated startup in a platform schema
- **GIVEN** a PostgreSQL database with all application migrations applied and a data source with `platformSchema: karu`
- **WHEN** the runtime starts twice
- **THEN** the platform tables and journal are created once in `karu`, and the journal's checksums equal those of a database without a platform schema

#### Scenario: Failed platform migration
- **GIVEN** a platform script that fails after creating a table
- **WHEN** the runtime starts
- **THEN** it exits 3 naming the platform script, serves nothing, and the script's schema changes and journal entry are absent

#### Scenario: Concurrent startup
- **GIVEN** two runtime instances starting against the same migrated application database
- **WHEN** both initialize the platform schema
- **THEN** they serialize initialization and observe one applied entry per platform script without duplicate registry rows
