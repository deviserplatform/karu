# Tasks: add-alter-migrations

## Dependency overview

```text
wave 1:  1 Rename hint: schema, rule, metamodel    2 Schema operations and conversion table    3 Runner: review refusal, SQLite FK session
wave 2:  4 Diff for existing entities (after 1, 2)    5 SQLite rebuild DDL (after 2, 3)    6 PostgreSQL ALTER DDL (after 2, 3)
wave 3:  7 Script writer and `migrations add` output (after 4, 5, 6)
wave 4:  8 Round trips, startup and docs (after 1-7)
```

The groups in one wave own disjoint files and test files, so they can run in parallel worktrees. No group runs
Playwright. The web UI and `samples/backoffice` do not change, and the parent runs the frontend gate once after
group 8.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change. Do not edit anything under
  `openspec/`.
- Add no NuGet or npm package. Do not add SQL Server.
- Commit as `add-alter-migrations: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full suite
  green, not only its own project.
- `samples/backoffice` (YAML and `migrations/`) and the committed golden `0001_create_catalogue.sql` files stay
  byte-identical in every group. Tests that need a changed sample copy it to a temp folder and edit the copy.
- PostgreSQL tests use the existing `[PostgresFact]` attribute of their project. Server-free tests (goldens, diff)
  are plain `[Fact]`.
- Give `dotnet test` and git merges a timeout of 600 s. They are slow on /mnt/d.

## 1. Rename hint: schema keyword, rule, metamodel

Files:
- `schemas/app.schema.json`: `renamedFrom` in `definitions/field` only (design D2).
- `src/Karu.Metamodel/FieldDef.cs`: `RenamedFrom` and a last optional constructor parameter `renamedFrom`.
- `src/Karu.Model/MetamodelBuilder.cs`: only `BuildField`.
- `src/Karu.Model/Rules/RenameRules.cs` (new), the call in `src/Karu.Model/Rules/ModelRules.cs` after the per-field
  loop, and the command-input check in `src/Karu.Model/Rules/CommandRules.cs` beside its `FieldRules.Check` call.
- `src/Karu.Model/Diagnostics/Codes.cs`: `RenameHint = "KARU313"` with a doc comment.
- Tests: `tests/Karu.Model.Tests/RenameHintTests.cs` (new) and fixtures `tests/Karu.Model.Tests/fixtures/rename-*/`
  (new; copies of the smallest existing catalogue fixture). Metamodel assertion in
  `tests/Karu.Metamodel.Tests/RenameHintMetamodelTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Metamodel.Tests`,
then the backend gate.

- [ ] 1.1 Add `renamedFrom` to the field definition per D2. Verify that `SchemaKeywordTests` still passes (five files,
      no forbidden keyword) and that `RenameHintTests` covers "Hint not camelCase" (schema error at the value) and
      "Entity rename hint not supported" (unknown key at `renamedFrom`).
- [ ] 1.2 Add `FieldDef.RenamedFrom` and set it in `BuildField` for typed and reference fields. Verify "Rename hint
      loads" and "Hint on a reference field" (metamodel value `warrantyMonths` and `brand`), and that
      `dotnet build Karu.slnx` compiles with no edits outside this group's files.
- [ ] 1.3 Add KARU313 and `RenameRules` with the four messages of D2, plus the command-input message. Verify the
      scenarios "Hint names a declared field", "Hint names the field itself", "Hint names a platform field", "Two
      hints with the same old name" and "Hint on a command input": code, message and line/column of each. Run the
      backend gate.

## 2. Schema operations and conversion table

Files:
- `src/Karu.Data/Schema/SchemaOperation.cs`: `AlterTable`, `ColumnChange` records, `ColumnFill`, `Conversion`,
  `ConversionKind`, `SchemaOperation.Indexes(EntityDef)` (D3). Keep the three existing records and `ForNewEntity`
  output unchanged. `ForNewEntity` calls `Indexes`.
- `src/Karu.Data/Schema/Conversions.cs` (new): `Conversions.Classify` and the add-column fill rule (D4).
- Tests: `tests/Karu.Data.Tests/Schema/ConversionTests.cs` (new), `tests/Karu.Data.Tests/Schema/SchemaOperationTests.cs` (new).
- Do not edit the DDL generators (groups 5, 6) or `SnapshotDiff.cs` (group 4).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Tests`, then the backend gate.

- [ ] 2.1 Add the D3 records. Verify in `SchemaOperationTests` that `ForNewEntity` returns exactly the same
      operations as before for the code-built Product of `SnapshotTests.Product()`, and that `Indexes` returns its
      index part. The existing `SnapshotDiffTests` and the DDL goldens of both providers stay green.
- [ ] 2.2 Add `Conversions.Classify` with every row of the D4 table, the reasons in the D4 wording, and
      `FillNullsWith` for optional → required enums with a default. Verify one `ConversionTests` case per table row,
      plus decimal 12,2 → 15,2 (Cast), 12,2 → 12,1 and 12,2 → 11,2 (Review), ref Brand → ref Brand (Same) and
      ref → int (Review `ref to int`). Verify the fill rule: optional NULL, required enum with default its value,
      required string the reason `value for existing rows`. Run the backend gate.

## 3. Runner: review refusal and the SQLite foreign-key session

Files:
- `src/Karu.Data/Migrations/ReviewPlaceholder.cs` (new): `Name`, `Find(text)` (D10).
- `src/Karu.Data/Migrations/MigrationRunner.cs`: pre-scan, `MigrationFailureKind.Unreviewed`, session hooks.
- `src/Karu.Data/Dialect/Contracts.cs`: `IMigrationSessionSql` and `IDialectProvider.MigrationSession`.
- `src/Karu.Data.Sqlite/SqliteMigrationSessionSql.cs` (new), `src/Karu.Data.Sqlite/SqliteProvider.cs`;
  `src/Karu.Data.PostgreSql/PostgreSqlMigrationSessionSql.cs` (new), `src/Karu.Data.PostgreSql/PostgreSqlProvider.cs`.
- `src/Karu.Cli/Program.cs`: only the `migrate` command, printing `Unreviewed` like `UnknownScript`.
- Tests: `tests/Karu.Data.Tests/Migrations/ReviewPlaceholderTests.cs` (new),
  `tests/Karu.Data.Sqlite.Tests/Migrations/MigrationSessionTests.cs` (new),
  `tests/Karu.Data.PostgreSql.Tests/Migrations/MigrationSessionTests.cs` (new),
  `tests/Karu.Cli.Tests/MigrateReviewTests.cs` (new, in `CliCollection` like `CliTests`).
- Do not edit `ScriptWriter.cs` or the CLI `migrations add` code (group 7).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests && dotnet test tests/Karu.Cli.Tests`,
then the backend gate.

- [ ] 3.1 Add `ReviewPlaceholder.Find`. Verify in `ReviewPlaceholderTests`: a call on line 9 gives `[9]`; calls in a
      `--` comment, in a trailing `--` comment, inside `/* ... */` over several lines and inside a `'karu_review('`
      literal are ignored; two calls on lines 9 and 14 give `[9, 14]`.
- [ ] 3.2 Pre-scan every pending script in `Migrate` and return `Unreviewed` with the D10 message before applying
      anything. Verify "Placeholder left in a script" (with `0001` pending before it: nothing applied, journal empty)
      and "Placeholder only in a comment" on SQLite in `MigrationSessionTests`, and on PostgreSQL with a test server.
      Verify in `MigrateReviewTests` that `karu migrate` exits 1 and prints the message on stderr.
- [ ] 3.3 Add `IMigrationSessionSql` and the SQLite and PostgreSQL parts (D10), and use them in `Migrate`, with
      `AfterScript` in `finally`. Verify on SQLite "Rebuild of a referenced table" with a hand-written rebuild script
      of `catalogue_brand` (a new connection afterwards still refuses a product with a missing brand) and "Script
      breaks a reference" (message names `catalogue_product` and the row, the script is rolled back and not
      journalled). Verify on PostgreSQL that the session SQL is null and the existing runner tests still pass. Run
      the backend gate.

## 4. Diff for existing entities

After groups 1 and 2.

Files:
- `src/Karu.Data/Migrations/SnapshotDiff.cs`, `src/Karu.Data/Migrations/AlterDiff.cs` (new; the D5 steps and the
  snapshot-column → `FieldDef` rebuild of D3), `SnapshotDiffResult` (`AlteredEntities`, `Review`, `Warnings`).
- Tests: `tests/Karu.Data.Tests/Migrations/AlterDiffTests.cs` (new); in
  `tests/Karu.Data.Tests/Migrations/SnapshotDiffTests.cs` rewrite `Field_added_is_unsupported_and_named`,
  `Field_removed_changed_and_entity_removed_are_unsupported` and the `category: field changed` test (line 115) to
  the new behaviour, keeping the entity-removed and cycle assertions; in `tests/Karu.Cli.Tests/CliTests.cs` change
  only `Migrations_add_unsupported_change_exits_1_and_writes_nothing` from adding `ean` to appending two new
  entities that reference each other (a reference cycle, which stays refused; removing Brand from the sample copy
  would need many UI and permission edits).
- Do not edit `ScriptWriter.cs`, the CLI or the DDL generators.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Cli.Tests`, then
the backend gate.

- [ ] 4.1 Match fields by name and by `RenamedFrom` (D5 steps 1 and 2). Verify in `AlterDiffTests` with code-built
      entities and snapshots parsed from JSON (no `Source` on the old side): "Field added to an existing entity",
      "Field dropped" (warning `Catalogue.Product.ean: dropped; its data is lost`), "Field renamed", "Reference field
      renamed", "Hint already applied" (no changes), a stale hint that matches nothing (plain add), and "Hint
      removed after the rename" (design D13): `ModelSnapshot.From` gives byte-identical JSON with and without the
      hint, and the diff against the post-rename snapshot has no changes.
- [ ] 4.2 Index changes (D5 step 3). Verify "Field becomes unique", "Field no longer unique", "Reference field
      added" (`ix_` created), and that a renamed unique field renames `ux_` while a Review change of a unique field
      drops and recreates it.
- [ ] 4.3 Conversions, fills and summary. Verify the `Review` lines of "Enum changed to a reference", "Required
      field added" and "Narrower decimal", the `FillNullsWith` of "Optional enum with a default made required", and
      the D6 summary text for a Product with one change of each kind.
- [ ] 4.4 Possible renames, ordering and refusals. Verify "Possible rename without a hint" (warning text of D9),
      "New table referenced by a changed entity" (create before alter), "Entity removed", "Supported change beside a
      refused one" (no operations), and the 63-byte foreign-key name refusal of D8 on a code-built entity with long
      names. Run the rewritten `SnapshotDiffTests` and `CliTests`, then the backend gate.

## 5. SQLite rebuild DDL

After groups 2 and 3.

Files:
- `src/Karu.Data.Sqlite/SqliteDdlGenerator.cs`, `src/Karu.Data.Sqlite/SqliteConversions.cs` (new; the D7
  expression table).
- Tests: `tests/Karu.Data.Sqlite.Tests/AlterDdlTests.cs` (new), golden
  `tests/Karu.Data.Sqlite.Tests/golden/alter_product.sqlite.sql` (new),
  `tests/Karu.Data.Sqlite.Tests/AlterExecutionTests.cs` (new).
- Do not edit `DdlTests.cs`, the existing goldens or `SqliteTypeMapper.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests`, then the backend gate.

- [ ] 5.1 Render `AlterTable` as the D7 rebuild. Verify "Alter DDL for Product" against the golden built from the
      D12 operations (code-built `AlterTable`, no diff), byte for byte.
- [ ] 5.2 Index-only and same-storage cases. Verify "Index-only change" and "Same storage on SQLite" (decimal 12 → 15
      and enum → string emit only the comment).
- [ ] 5.3 Copy expressions and placeholders. Verify in `AlterExecutionTests`, by running the rendered DDL through
      `MigrationRunner` on a temp database with rows: "Int to decimal", "Converted to string" (SQLite values),
      "NULL kept in a conversion", "Optional enum with a default made required", "Required enum with a default
      added", "Optional to required with missing values" (rolled back), and that a rebuild keeps soft-deleted rows,
      ids and references from another table. Verify that a Review conversion renders `karu_review('<reason>',
      "<old column>")` in the SELECT list. Run the backend gate.

## 6. PostgreSQL ALTER DDL

After groups 2 and 3.

Files:
- `src/Karu.Data.PostgreSql/PostgreSqlDdlGenerator.cs`, `src/Karu.Data.PostgreSql/PostgreSqlConversions.cs` (new; the D8
  `USING` table).
- Tests: `tests/Karu.Data.PostgreSql.Tests/AlterDdlTests.cs` (new, server-free), golden
  `tests/Karu.Data.PostgreSql.Tests/golden/alter_product.postgresql.sql` (new),
  `tests/Karu.Data.PostgreSql.Tests/AlterExecutionTests.cs` (new, `[PostgresFact]`).
- Do not edit `DdlTests.cs`, the existing goldens or `PostgreSqlTypeMapper.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Data.PostgreSql.Tests`,
then the backend gate.

- [ ] 6.1 Render `AlterTable` in the D8 statement order. Verify "Alter DDL for Product" against the golden from the
      same D12 operations as group 5, byte for byte, with no server.
- [ ] 6.2 Renames and review shape. Verify "Reference column renamed" (column, index and constraint) and "Review
      conversion shape" (enum `category` → ref `category_id`), and the same-name review pattern with `karu_new_<c>`
      and its constraint rename, as server-free text tests.
- [ ] 6.3 Execute on a test server. Verify in `AlterExecutionTests`: "Int to decimal", "Converted to string" with the
      session time zone set to `Europe/Berlin` ("Datetime to string on PostgreSQL"), "Optional enum with a default
      made required", "Required enum with a default added", "Optional to required with missing values" (rolled
      back), and a rename of a reference column after which inserting a row with a missing target still fails and
      `pg_constraint` lists `catalogue_product_maker_id_fkey`. Run the backend gate.

## 7. Script writer and `migrations add` output

After groups 4, 5 and 6.

Files:
- `src/Karu.Data/Migrations/ScriptWriter.cs`: header, `DefaultName`, and `Review`/`Warnings` on `ScriptPlan` and
  `MultiScriptPlan` (D6, D9).
- `src/Karu.Cli/Program.cs`: only `MigrationsAdd` (D9 output, the `unsupported schema changes:` header).
- Tests: `tests/Karu.Data.Providers.Tests/AlterPlanTests.cs` (new), `tests/Karu.Cli.Tests/MigrationsAlterTests.cs`
  (new, in `CliCollection`). Check that `tests/Karu.Cli.Tests/CliTests.cs` still passes with the new header text
  (grep it for `only adding new entities` first and update only the matching assertions).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Providers.Tests && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Cli.Tests`,
then the backend gate.

- [ ] 7.1 Header and default names. Verify in `AlterPlanTests`: create-only scripts are byte-identical to the
      committed golden `0001_create_catalogue.sql` of both providers (existing `ScriptWriterTests` and `PlanAllTests`
      stay green), "Default name of an alter script" (`0002_alter_product.sql` in both folders) and "Default name of a
      mixed script".
- [ ] 7.2 Plans render the provider DDL. Verify in `AlterPlanTests` that `PlanAll` on the D12 old and new snapshots
      writes scripts whose bodies equal the group 5 and group 6 goldens after the header, and that `Review` and
      `Warnings` are copied from the diff.
- [ ] 7.3 CLI output. Verify in `MigrationsAlterTests` on a temp copy of the sample (SQLite only, like `CliTests`):
      "Field added to an existing entity" (exit 0, paths printed, snapshot updated), "Narrower decimal" on `price`
      (review block of D9, exit 0), "Possible rename without a hint" (warning text), "Field dropped" (warning), and a
      new field `ean` beside a new reference cycle (exit 1 naming the cycle, no file, snapshot unchanged; the CLI form
      of "Supported change beside a refused one", whose Brand-removal form group 4 covers). Run the backend gate.

## 8. Round trips, startup and docs

After groups 1 to 7. Integration only: earlier groups own their unit tests.

Files:
- Tests: `tests/Karu.Data.Sqlite.Tests/Migrations/AlterRoundTripTests.cs` (new),
  `tests/Karu.Data.PostgreSql.Tests/Migrations/AlterRoundTripTests.cs` (new),
  `tests/Karu.Runtime.Tests/AlterMigrationStartupTests.cs` (new).
- Docs: `docs/adr/0006-generated-sql-migrations.md`, `docs/adr/0022-soft-delete.md` ("More Information" amendments
  only), `docs/design/pilot-model/README.md` (field-option table row, questions 9 and 14),
  `docs/design/karu-design-plan.md` (the backlog note at line 359).
- Edits to a temp copy of the sample that rename `warrantyMonths` must also replace it in the copy's
  `features/catalogue/catalogue.ui.yaml` (the "Pricing and warranty" section lists it).

Test: the backend gate with `KARU_TEST_POSTGRES` set, then
`export PATH=$HOME/.dotnet:$PATH && dotnet run --project src/Karu.Cli -- validate samples/backoffice` and
`cd web && npm ci && npm run build && npx playwright test`.

- [ ] 8.1 Provider round trips. Verify "Rows kept on SQLite and PostgreSQL" and "Referenced table altered" from the
      sample's catalogue snapshot (`MigrationTestSupport.SampleCatalogueSnapshot`): migrate `0001`, insert three
      products (one soft-deleted) and two brands, plan the alter script with `ScriptWriter.Plan`, migrate, and
      compare every row by column name; insert one more product and check its id is higher. Same test on both
      providers.
- [ ] 8.2 Placeholder replaced. Verify "Placeholder replaced" in the SQLite `AlterRoundTripTests` with code-built
      snapshots (a variant of `SampleCatalogueSnapshot` whose Product `category` is an enum of the category names):
      migrate the create script, insert categories and products, plan "Enum changed to a reference" with
      `ScriptWriter.Plan`, check that `MigrationRunner` refuses it (`Unreviewed`), replace the `karu_review` call with
      the lookup of the category id by name, migrate again, and check every product's `category_id`.
- [ ] 8.3 Startup. Verify in `AlterMigrationStartupTests` "Alter script not applied", "Field renamed without a
      migration" and "Serving after an alter migration" (sign in as `admin.dev`, list products, check
      `warrantyPeriod` values) on SQLite, then delete the hint from the copy and verify the runtime part of "Hint
      removed after the rename" (it still starts and serves). Verify "Serving after an alter migration" on PostgreSQL
      with a test server.
- [ ] 8.4 Docs per the design's Migration Plan, dated 2026-11-01: ADR-0006 (alter migrations and `renamedFrom` built
      in change add-alter-migrations; entity drop and rename still open), ADR-0022 (alter-column and index migrations
      built), pilot README (questions 9 and 14 settled for alter migrations; `renamedFrom` built), design plan line
      359. Verify with `grep -rn "alter-column and index migrations remain open\|do not exist yet\|are still open" docs`
      that no stale claim is left.
- [ ] 8.5 Run the backend gate with `KARU_TEST_POSTGRES` set and confirm that the test summary of
      `Karu.Data.PostgreSql.Tests`, `Karu.Cli.Tests` and `Karu.Runtime.Tests` reports 0 skipped. Run the model
      validation and the frontend gate, and check that `git status` shows no change under `samples/backoffice`.
