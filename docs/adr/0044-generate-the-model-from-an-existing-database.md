---
status: proposed
date: 2026-12-08
decision-makers: Karthick
---

# Generate the model from an existing database

## Context and Problem Statement

ADR-0042 lets a model map the tables of an existing database, but every mapped entity must list its table, key and
every column (B11). For a database of a hundred tables, writing those application and storage files by hand is the
real barrier. Karu already reads the live schema for `karu db verify` (ADR-0042). Should Karu write the first version of
the model from that schema, and how far should it guess?

A second, smaller question comes with it: PostgreSQL `char(n)` columns, common for codes in legacy databases, return
values padded with spaces, so the same row reads differently on PostgreSQL and SQLite.

## Decision Drivers

* The generated model must load, format cleanly (ADR-0036) and pass `karu db verify` on the database it came from
* Nothing is written unless the result builds, and nothing the user wrote is overwritten without asking
* Output is deterministic, so a re-import shows a reviewable diff
* No guessing the user cannot predict: names follow fixed rules and the user renames afterwards
* What the model cannot express yet must be reported, never mapped wrongly
* Connection strings never appear in output
* SQLite and PostgreSQL alike (ADR-0021)

## Considered Options

* `karu db import`: a pure importer from the schema reader's records to model text, behind a CLI command
* No generator: document the mapping and let users or agents write it (the Phase 5 position for `scaffold`)
* Generate source code or SQL views instead of model files
* An interactive wizard that asks per table

## Decision Outcome

Chosen option: **`karu db import`**, because the schema reader already exists, the mapping format is fixed, and a pure
importer can be golden-tested without a database.

* **Command.** `karu db import <folder> --datasource <name> --feature <name> [--schema <s>] [--tables <glob>]...
  [--dry-run] [--force]` reads one schema of one data source of an existing model folder and writes
  `features/<f>/<f>.app.yaml` and `infra/storage/<f>.yaml`, adds the feature to `app.yaml`, and adds
  `platformSchema: karu_platform` to the selected PostgreSQL data source when it has none (ADR-0043). `--feature` is
  required, because the feature name becomes part of every API route.
* **Names (B10).** Entity = PascalCase of the table, field = camelCase of the column, a foreign key column becomes a
  reference named after the column without `_id`/`ID`. No singular or plural forms, no prefix stripping; collisions get
  a numeric suffix and a warning.
* **Types and keys.** A per-dialect table maps column types; others go to `ignore:` with a warning. A single integer
  primary key becomes the default id with its column, generation and, on PostgreSQL, its physical type. A key the
  database does not generate makes the entity read-only until assigned keys exist (ADR-0045). Views are read-only.
  Tables whose key the model cannot express (uuid, string and composite keys, or no usable key) are left out with a
  warning naming the change that will map them, because a read-only entry would still fail the startup check.
* **Complete and explicit (B11).** Every mapped column is listed, and every `char(n)` column carries its physical type.
* **Safe writing.** The result is built on a temporary copy first; existing feature files are refused without
  `--force`; `--dry-run` prints instead of writing; output order is fixed.
* **`char(n)` padding (B13).** On PostgreSQL, a string field of a mapped entity whose physical type is `char(n)` or
  `character(n)` is read with trailing spaces removed. Writes are unchanged, since PostgreSQL pads them. There is no
  setting; managed entities and SQLite are unchanged.

### Consequences

* Good, because mapping a large database starts from a working model instead of a blank file
* Good, because the generated model is verified against the database before the user edits it
* Good, because `char(n)` codes compare, display and serialize the same on both providers
* Bad, because generated names are mechanical (`Customers`, `OrderItems`) and need renaming by hand
* Bad, because tables with uuid, string or composite keys are left out until ADR-0045 and ADR-0046 are implemented
* Bad, because a re-import cannot merge with an edited feature; `--force` replaces the files
* Neutral, because the platform schema is `karu_platform`, not `karu`: a database role named `karu` would make the
  default search_path resolve to a schema `karu`, which ADR-0043 refuses at startup

### Confirmation

The change add-db-import lands the importer, the command and the `char(n)` read rule. Golden tests cover hand-built
schemas and both legacy-orders fixtures; the imported fixtures pass `karu validate`, `karu fmt --check` and
`karu db verify`, and map every table and column the committed sample maps. `samples/backoffice` and every existing
golden stay byte-identical.

## Pros and Cons of the Options

### `karu db import` with a pure importer

* Good, because it is testable without a database and deterministic
* Good, because it reuses the schema reader, the formatter and the model builder
* Bad, because its naming rules are simple on purpose and need follow-up edits

### No generator

* Good, because there is nothing to build
* Bad, because B11 makes hand-written mappings long, and mistakes surface only at `db verify`

### Source code or SQL views

* Good, because views could rename tables to Karu's conventions
* Bad, because Karu interprets models and generates no source code, and views need triggers to write (ADR-0042)

### An interactive wizard

* Good, because it could ask for better names
* Bad, because it cannot run in CI or by an agent, and its answers are not reviewable; renaming the output is

## More Information

* Source: [../design/karu-brownfield-plan.md](../design/karu-brownfield-plan.md), decisions B7, B10, B11 and B13, Design
  section 3, change C3 (add-db-import).
* Relies on ADR-0036 (model style and formatter), ADR-0042 (storage mapping) and ADR-0043 (platform schema).
* Reverses the Phase 5 out-of-scope entry for `scaffold` ([../design/karu-phase-5-plan.md](../design/karu-phase-5-plan.md))
  for existing databases; `karu rename` and `diff` stay out of scope.
* Related, planned: ADR-0045 record keys and ADR-0046 composite keys, which let import map the tables it leaves out.
