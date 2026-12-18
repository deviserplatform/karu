## MODIFIED Requirements

### Requirement: Dialect script sets stay aligned
Before writing, `karu migrations add` MUST check that the folder of every declared dialect holds the same script
names. When they differ, it MUST fail without writing files, name the missing scripts per dialect, and say what to
do: regenerate the migrations for all declared dialects and recreate each database, or remove the new data source, or
restore a deleted script.

#### Scenario: PostgreSQL declared after SQLite scripts exist
- **GIVEN** `migrations/sqlite/0001_create_catalogue.sql`, no `migrations/postgresql/` folder, and a `postgresql` data source newly declared
- **WHEN** `karu migrations add` runs
- **THEN** it exits 1 naming `0001_create_catalogue.sql` as missing for `postgresql`, says to delete the migrations folder, run `karu migrations add` and recreate each database, or else to remove the new data source, and writes no file
