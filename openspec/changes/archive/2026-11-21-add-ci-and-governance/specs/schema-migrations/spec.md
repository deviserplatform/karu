# Spec Delta: schema-migrations

## ADDED Requirements

### Requirement: Check migrations against the model
`karu migrations check <folder>` SHALL validate the model as `karu migrations add` does and compare its snapshot with `migrations/model-snapshot.json` (missing counts as empty). It MUST exit 1 with one line per difference: entity added or removed, table renamed, field added, removed, renamed through `renamedFrom`, or changed in type, required, unique, precision, scale or target. With no difference it MUST exit 0 printing `migrations match the model`.

#### Scenario: Sample is consistent
- **GIVEN** the backoffice sample with its committed migrations
- **WHEN** `karu migrations check samples/backoffice` runs
- **THEN** it exits 0 and prints `migrations match the model`

#### Scenario: Field added without a migration
- **GIVEN** a copy of the sample whose Product declares a new field `ean: { type: string }` and whose migrations are unchanged
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1 with a line naming `Catalogue.Product.ean` as added and telling the author to run `karu migrations add`

#### Scenario: Field dropped without a migration
- **GIVEN** a fixture model whose committed snapshot lists Item fields `code`, `name` and `note`, and whose model no longer declares `note`
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 with a line naming `Shop.Item.note` as removed

#### Scenario: Field renamed without a migration
- **GIVEN** the same fixture whose Item field `name` becomes `title: { type: string, required: true, renamedFrom: name }`
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 with one line naming `Shop.Item.title` as renamed from `name`, and no separate added or removed line for those two fields

#### Scenario: Field changed without a migration
- **GIVEN** the same fixture whose required Item field `code` becomes optional
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 with a line naming `Shop.Item.code` and the change of required from true to false

#### Scenario: Several differences at once
- **GIVEN** a fixture model whose snapshot lists entities Item and Tag, and whose model drops Tag and adds a field `colour` to Item
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 and names both `Shop.Tag` as removed and `Shop.Item.colour` as added, although `karu migrations add` would refuse the entity removal

#### Scenario: Model has errors
- **GIVEN** a model folder with a validation error
- **WHEN** `karu migrations check` runs
- **THEN** it prints the diagnostics, exits 1 and compares nothing

### Requirement: Check snapshot format
`karu migrations check` MUST exit 1 with the existing message telling the author to regenerate the migrations and recreate the development database when `migrations/model-snapshot.json` has another `formatVersion`. It MUST exit 1 naming the file when the snapshot is not valid JSON. It MUST also exit 1 when the snapshot is semantically equal to the model but not byte-identical to the text `karu migrations add` would write.

#### Scenario: Old snapshot format
- **GIVEN** a model folder whose snapshot has `formatVersion` 1
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 with the regenerate message and writes no file

#### Scenario: Hand-formatted snapshot
- **GIVEN** a copy of the sample whose snapshot was re-indented by hand but lists the same tables and columns
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1 saying the snapshot is not in the generated form and should be regenerated with `karu migrations add`

### Requirement: Check dialect scripts by number
For every script number found in any declared dialect's folder, `karu migrations check` MUST exit 1 when a declared dialect has no script with that number, has a script with that number under another name, or has two scripts with that number. Each line names the dialect, the number and the scripts involved. A snapshot that holds tables while a declared dialect folder holds no script MUST also fail. Folders of undeclared dialects are ignored.

#### Scenario: PostgreSQL script missing
- **GIVEN** a copy of the sample from which `migrations/postgresql/0004_add_customers.sql` was deleted
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1 with a line naming `postgresql`, number `0004` and `0004_add_customers.sql` from `sqlite`

#### Scenario: Same number, different names
- **GIVEN** a copy of the sample where the PostgreSQL script 0005 is renamed to `0005_add_vat_number.sql`
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1 with a line naming number `0005`, `0005_add_vat_number.sql` in `postgresql` and `0005_add_tax_number.sql` in `sqlite`

#### Scenario: Only one dialect declared
- **GIVEN** a model that declares only a `sqlite` data source, with scripts only under `migrations/sqlite/` and a matching snapshot
- **WHEN** `karu migrations check` runs
- **THEN** it exits 0

#### Scenario: Snapshot without scripts
- **GIVEN** a model folder whose snapshot matches the model, holds tables, and whose declared dialect folders are empty
- **WHEN** `karu migrations check` runs
- **THEN** it exits 1 saying the declared dialects have no scripts for a non-empty snapshot

### Requirement: Check refuses unreplaced placeholders
`karu migrations check` MUST exit 1 when any script of any declared dialect still contains a `karu_review(` call outside SQL comments, as `karu migrate` detects it. It names each script and the line numbers of its calls.

#### Scenario: Placeholder left in the PostgreSQL script
- **GIVEN** a copy of the sample after Product gained `ean: { type: string, required: true }` and `karu migrations add` wrote `0006_add_ean.sql` for both dialects, and a reviewer replaced the `karu_review(` call in the SQLite script only
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1 naming `postgresql/0006_add_ean.sql` with the line of its call, and does not name the SQLite script

#### Scenario: Placeholder only in a comment
- **GIVEN** the same copy after the PostgreSQL call is also replaced, leaving `karu_review(` only inside a `--` comment
- **WHEN** `karu migrations check` runs
- **THEN** it exits 0

### Requirement: Check writes nothing
`karu migrations check` MUST NOT create, change or delete any file or folder, MUST NOT open or create a database, and MUST NOT read `KARU_DATASOURCE`, `--datasource` or `--database`. It takes exactly one folder argument; any other argument MUST exit 2 with the usage text, which lists `migrations check <folder>`.

#### Scenario: Failing check leaves the folder untouched
- **GIVEN** a copy of the sample with a model change, a missing PostgreSQL script and no `data/` folder
- **WHEN** `karu migrations check` runs on the copy
- **THEN** it exits 1, and every file's content and timestamp is unchanged, and no `data/` folder or database file exists

#### Scenario: Unexpected argument
- **WHEN** `karu migrations check samples/backoffice --database x.db` runs
- **THEN** it exits 2 and prints the usage text, which contains `migrations check <folder>`
