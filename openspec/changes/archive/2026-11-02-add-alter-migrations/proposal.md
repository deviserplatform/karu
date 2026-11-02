# Proposal: add-alter-migrations

## Why

`karu migrations add` only creates new tables. Any other change to an existing entity (a new field, a removed
field, a rename, a new unique flag, a type change such as Product's `category` going from enum to reference) is
refused. So far each slice that touched an existing table regenerated the sample's migrations and recreated the
development database (pilot-model questions 9 and 14). That stops working once a database holds data that must be
kept. ADR-0006 already decided that alter scripts are generated from the model diff, with a `renamedFrom:` hint for
renames, and ADR-0021 put the SQLite table rebuild in the dialect providers. This change builds both, so later
slices can change existing entities and keep the rows.

## What Changes

- `karu migrations add` generates scripts for these changes to existing entities, in addition to new entities:
  - **Add a field.** An optional field adds a nullable column. A required enum field with a `default` fills
    existing rows with that default. Any other required field gets a review placeholder (see below) for the value
    of existing rows.
  - **Drop a field.** The column and its indexes are dropped. The CLI warns that the column's data is lost.
  - **Rename a field** through the new `renamedFrom: <oldName>` field option. The column keeps its data, and its
    index and foreign-key names follow the new column name. A removed field plus an added field of the same storage
    type with no hint is written as drop plus add, and the CLI flags it as a possible rename (ADR-0006 "the generator
    flags guesses").
  - **Change a field's type, `required`, decimal precision/scale or reference target.** A conversion that keeps
    every value, or makes the database fail loudly on a bad value, is generated automatically: int to decimal, any
    type except reference to string, string to enum and back, wider decimals, required to optional, optional to
    required (enum fields with a default fill NULLs with it). Every other conversion (enum to reference, string to
    int, narrower decimals, reference changes and so on) gets a review placeholder.
  - **Add or drop an index.** A field that becomes unique gets the soft-delete partial unique index
    `ux_<table>_<column> ... WHERE "deleted_at" IS NULL` (ADR-0022). A field that stops being unique has its index
    dropped. A new reference column gets its `ix_` index.
- **Review placeholders.** When the generator cannot know a value, it writes a call to `karu_review('<field>:
  <reason>', ...)` and lists each one in the CLI output. `karu migrate` refuses to apply a script that still
  contains one, names the script and the lines, and applies nothing. The reviewer replaces each call with SQL
  (ADR-0006 step 4).
- **Per dialect, same number and name.** SQLite rebuilds an altered table (create `karu_new_<table>`, copy every
  row with its id, drop the old table, rename, recreate the indexes). PostgreSQL uses `ALTER TABLE`. Both scripts
  are pure SQL under `migrations/<dialect>/` with the same number and name. The default name is `alter_<entity>`,
  or `create_<a>_and_alter_<b>` when the diff does both.
- **Runner.** Each script still runs in one transaction. On SQLite, the runner turns foreign-key enforcement off
  for the migration connection before the transaction (SQLite ignores that pragma inside one), runs
  `PRAGMA foreign_key_check` before commit, rolls back on any violation and turns enforcement back on. Without
  this, rebuilding a table that other tables reference fails, as a probe on SQLite 3.53 showed.
- **Still refused**, without writing files: a removed entity, a renamed entity or table, and a reference cycle
  between new entities. Snapshot format stays 2. The rename hint is read from the model and never stored in the
  snapshot.
- **Startup drift check unchanged.** The runtime still refuses to serve when a script is unapplied (including one
  with review placeholders), a checksum differs, or the model differs from the snapshot (for example a field renamed
  in YAML with no migration).
- **Model loading.** The application file gains exactly one keyword, the only one this change adds to the JSON
  Schemas: the field option `renamedFrom` (a camelCase field name). A new code KARU313 rejects a hint that names the
  field itself, another declared field of the entity or a platform field, and two hints with the same old name in
  one entity. `renamedFrom` on a command input (they share the field schema) is also KARU313. Entity-level
  `renamedFrom` stays out of the schema.
- Not SQL Server. No new package.

## Capabilities

### New Capabilities
- (none)

### Modified Capabilities
- `schema-migrations`: alter scripts from the model diff (add, drop, rename, type change, index changes), review
  placeholders refused by the runner, SQLite foreign-key check per script, the default name for alter scripts,
  narrower refusal list, existing rows survive, startup check after alter migrations.
- `sqlite-dialect`: table rebuild DDL for altered tables and SQLite conversion expressions.
- `postgresql-dialect`: `ALTER TABLE` DDL for altered tables and PostgreSQL conversion expressions, with the same
  stored results as SQLite.
- `model-loading`: the `renamedFrom` field option and KARU313.

## Impact

- Design decisions relied on: ADR-0006 (generated migrations, `renamedFrom` hint, generator flags guesses),
  ADR-0021 (dialect providers, SQLite rebuild in the DDL generator), ADR-0022 (partial unique index on live rows),
  ADR-0015 (references by name; a later CLI `rename` command writes the hint; not built here). Settles the
  remaining open part of pilot-model questions 9 and 14 (alter-column and index migrations).
- Models touched: application model schema only (`renamedFrom` on fields, loaded into the metamodel). No UI or
  infrastructure model change. No YAML file of `samples/backoffice` changes, and its committed migrations stay
  byte-identical.
- Code: `src/Karu.Data/Schema` (new schema operations and the conversion table), `src/Karu.Data/Migrations`
  (diff, script writer, runner), `src/Karu.Data.Sqlite` and `src/Karu.Data.PostgreSql` (DDL generators, migration
  session part), `src/Karu.Cli` (output of `migrations add` and `migrate`), `src/Karu.Model` and
  `src/Karu.Metamodel` (`renamedFrom`), `schemas/app.schema.json`.
- Docs: ADR-0006 and ADR-0022 "More Information" amendments, pilot-model README (questions 9 and 14, field-option
  table), design plan (backlog note).
- Dependencies: none added (AGENTS.md).
