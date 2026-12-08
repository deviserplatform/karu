# Tasks: add-db-import

Start after the decision-maker accepts ADR-0044 (`docs/adr/0044-generate-the-model-from-an-existing-database.md`) and
design.md (D5, D6, D9, D13 were reviewed and agreed on 8 December 2026).

## Dependency overview

```text
wave 1:  1 Import names and type table (no dependency)                       [prompt G1, part 1]
         5 char(n) trimming, fixture column and sample (no dependency)       [prompt G4]
wave 2:  2 ModelImporter: keys, references, YAML, goldens (after 1)          [prompt G1, part 2]
wave 3:  3 karu db import command, edits and write checks (after 2)          [prompt G2]
wave 4:  4 Golden import of both fixtures (after 3, 5)                       [prompt G3]
         6 Docs (after 3, 5)                                                 [prompt G5]
wave 5:  7 Integration only (after 4, 6)
```

The prompt's G1 is split in two (1 and 2) to fit one Sonnet session each. The groups of one wave own disjoint files.
Single owners: `src/Karu.Data/Import/` (group 1 creates `ImportModel.cs`, `ImportNames.cs`, `ImportTypes.cs`; group 2
`ModelImporter.cs`, `ImportYaml.cs`); `src/Karu.Cli/` and `src/Karu.Model/Format/ModelEdits.cs` (group 3);
`src/Karu.Metamodel/FieldDef.cs`, `src/Karu.Data.PostgreSql/`, `samples/legacy-orders/` and `tests/shared/` (group 5);
`docs/` (group 6). Group 5 is the only group that runs browser tests in wave 1; no other wave has a web change.

Shared rules for every group:
- Before starting, read AGENTS.md, proposal.md, design.md and the delta specs of this change, plus
  `docs/design/karu-brownfield-plan.md` (B7, B10, B11, B13; Design section 3). Do not edit anything under `openspec/`.
- No new NuGet or npm package. `Karu.Data` must not reference `Karu.Model` (design D2).
- Commit as `add-db-import: group <n>`.
- `samples/backoffice`, its snapshot and scripts, and every existing golden SQL, DDL and JSON file stay byte-identical.
  Never regenerate an existing golden. New goldens are written once from reviewed output and committed.
- Never print a connection string or a driver message that could contain one.
- PostgreSQL tests use `[PostgresFact]` and `PgSchema` of their own test project and never a fixed schema name. Start
  the `karu-postgres` podman container (`src/Karu.Runtime/README.md`); PostgreSQL cases must run, not skip.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders`.
  Give `dotnet test` a 600 s timeout (slow `/mnt/d` host); run it in the background and wait on its log.

## 1. Import names and type table

Dependencies: none.

Files:
- New `src/Karu.Data/Import/ImportModel.cs` (`ImportOptions`, `ImportResult`, `ImportDiagnostic`, `ImportSeverity`,
  design D2; `ImportDiagnostic.ToString()` format), `src/Karu.Data/Import/ImportNames.cs` (D3),
  `src/Karu.Data/Import/ImportTypes.cs` (D4: a function from `SchemaColumn` and dialect to a field shape, or to
  "ignored" with the warning text).
- Tests: new `tests/Karu.Data.Tests/Import/ImportNamesTests.cs`, `tests/Karu.Data.Tests/Import/ImportTypesTests.cs`.

- [x] 1.1 Names. Table-driven tests: `order_items` → `OrderItems`, `Customers` → `Customers`, `ORDERS` → `Orders`,
      `HTTPStatus` → `HttpStatus`, `CompanyName` → `companyName`, `unit_price` → `unitPrice`, `CustomerID` →
      `customerId`, `address2` → `address2`, `2020_sales` → `Table2020Sales` (warning), `$$` → `Table` (warning);
      reference stripping `CustomerID` → `customer`, `category_id` → `category`, `ORDER_ID` → `order`, `paid` →
      `paid`, `id` → `id`; suffixing `OrderItems`, `OrderItems2`, `OrderItems3`; reserved `id` → `id2`, `deletedAt` →
      `deletedAt2`. Covers the "Imported names" scenarios.
- [x] 1.2 Types. Tests for every row of the D4 table on both dialects, with native types as each introspector reports
      them (`character varying(40)`, `character(8)`, `numeric(10,2)`, `numeric`, `money`, `real`,
      `timestamp without time zone`, `timestamp with time zone`, `uuid`, `jsonb`, `bytea`; SQLite `VARCHAR(40)`,
      `CHAR(8)`, `REAL`, `NUMERIC`, `BOOLEAN`, `TIMESTAMP`, `BLOB`, empty). Check the required rule (`NOT NULL`,
      default, identity) and that `timestamp without time zone` yields physical type `timestamp` and `character(8)`
      yields `character(8)`. Covers "Supported types" and "Unsupported type" at the type level.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~Import"`,
then the backend gate.

## 2. ModelImporter: keys, references, YAML, goldens

Dependencies: after group 1.

Files:
- New `src/Karu.Data/Import/ModelImporter.cs` (selection by globs, keys D5, left-out tables D6, references D7, unique,
  read-only rules D4, ordering D8), new `src/Karu.Data/Import/ImportYaml.cs` (D8 writer).
- `src/Karu.Data/Import/ImportModel.cs`, `ImportNames.cs`, `ImportTypes.cs` only for fixes found here.
- Tests: new `tests/Karu.Data.Tests/Import/ModelImporterTests.cs`, new goldens
  `tests/Karu.Data.Tests/Import/golden/<case>/{app.yaml,storage.yaml,diagnostics.txt}`, built from hand-written
  `DatabaseSchema` values (no database).

- [x] 2.1 Keys and views. Cases: identity key (PostgreSQL `integer`, `type: integer`; SQLite rowid, no `type`), `default`
      key, assigned integer key (read-only, add-record-keys warning, no `generate`), uuid key, `char(2)` key and
      composite key (left out with the D6 warnings), no key with a single integer unique index (read-only on it), no
      key at all (left out), a view keyed by its first integer column (warning), a view without an integer column (left
      out), a key-only table (`fields: {}`), a `karu_user` table (left out, note), a table with triggers (note). Covers
      the "Keys of imported tables", "Tables that cannot be mapped yet" and "Views and triggers" scenarios.
- [x] 2.2 Fields and references. Cases: the legacy-orders tables as hand-built PostgreSQL and SQLite schemas (references
      `customer: Customers`, `employee: Employees?`, `category: Categories?` with `type: smallint` on PostgreSQL),
      foreign key to a table outside the globs, to a left-out table, to a non-key column, two-column foreign key (plain
      fields, warnings), self-reference, two foreign keys on one column, unique index → `unique: true`, ignored
      `jsonb` column, ignored `NOT NULL` column without default → read-only, a column name failing
      `Naming.MappedNameProblem`, `char(8)` with `type: character(8)`, `timestamp` with `type: timestamp`, `--schema`
      writing `schema:`, globs `order*` and `Orders` and a glob matching nothing (warning). Covers "Table globs",
      "Required and unique fields", "References from foreign keys", "Complete storage entries".
- [x] 2.3 Output properties. For every golden: `ModelFormatter.Format(text, Application|Storage)` returns the text
      unchanged; the two files plus a minimal `app.yaml`/`infra/datasources.yaml` in a temp folder build with
      `MetamodelBuilder.Build` without errors; importing the same schema with its tables, foreign keys and indexes given in reverse
      order (amended during apply: fields follow column order by design, so columns are not reversed) yields byte-identical text and diagnostics (ordering, D8). Covers "Stable, formatted output" for the pure
      part.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests --filter "FullyQualifiedName~Import"`,
then the backend gate.

## 3. karu db import command, edits and write checks

Dependencies: after group 2.

Files:
- New `src/Karu.Cli/DbImportCommand.cs` (D10), `src/Karu.Cli/DbCommand.cs` (dispatch `import`; message "db needs a
  subcommand: verify or import"; `UsageError` internal), `src/Karu.Cli/Program.cs` (`Usage`: one line
  `db import <folder> --datasource <name> --feature <name> [--schema <s>] [--tables <glob>]... [--dry-run] [--force]`
  aligned with the others, and one footnote line).
- New `src/Karu.Model/Format/ModelEdits.cs` (D9).
- Tests: new `tests/Karu.Model.Tests/ModelEditsTests.cs`, new `tests/Karu.Cli.Tests/DbImportCommandTests.cs`
  (`[Collection(CliCollection.Name)]`, temp folders, a small SQLite database created in the test, the pattern of
  `DbVerifyCommandTests.cs`), and `tests/Karu.Cli.Tests/DbVerifyCommandTests.cs` only where it pins the old
  subcommand message or usage text (line 162 and any `needs a subcommand` assertion).

- [x] 3.1 Edits. `AddFeature` on `features: []`, `[a]`, a block list with a comment, an already listed feature;
      `AddPlatformSchema` on a flow entry with a comment above it, a block entry, an entry that has one, a SQLite entry.
      Each result keeps every other line byte for byte and is a fixed point of `ModelFormatter.Format`. Covers
      "PostgreSQL data source without platform schema".
- [x] 3.2 Usage and selection. Verify "Missing data source option", "Missing feature option", "Schema on SQLite", "Unknown subcommand",
      "Undeclared data source", "Invalid feature name", "Empty starter model" (check that a model with `features: []`
      builds; if the builder refuses it, stop and report rather than changing the builder), "Nothing matched", and
      that `karu db verify` behaves as before.
- [x] 3.3 Writing. Verify "Existing files refused" (folder byte-identical afterwards, checked by hashing every file),
      "Force overwrites", "Generated model fails to build" (an `app.yaml` `types:` entry named like a generated entity;
      nothing written, the temp copy removed), "Dry run of the fixture" (folder unchanged, `--- <path>` blocks on
      stdout), and the summary and `wrote` lines of D10.
- [x] 3.4 Secrets. Verify "Unreachable server during import": data source `postgres` with
      `Host=localhost;Port=1;Username=u;Password=s3cr3t-import;Database=d` in its variable; exit 1, the D10 message,
      and neither stdout nor stderr contains `s3cr3t-import`, `Port=1` or `Username=u`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests --filter "FullyQualifiedName~ModelEdits" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~DbImport|FullyQualifiedName~DbVerify"`,
then the backend gate.

## 4. Golden import of both fixtures

Dependencies: after groups 3 and 5 (the fixtures hold the `char(8)` column).

Files:
- New `tests/Karu.Cli.Tests/DbImportFixtureTests.cs` (design D13, D14).
- New goldens `tests/Karu.Cli.Tests/golden/db-import/sqlite/{sales.app.yaml,sales.storage.yaml,app.yaml,diagnostics.txt}`
  and `tests/Karu.Cli.Tests/golden/db-import/postgresql/{sales.app.yaml,sales.storage.yaml,app.yaml,datasources.yaml,diagnostics.txt}`
  (the PostgreSQL schema name replaced by `TEST_SCHEMA`). Make sure the test project copies them to the output or reads
  them from the source tree as other Karu.Cli.Tests fixtures do.
- `src/Karu.Data/Import/*` or `src/Karu.Cli/DbImportCommand.cs` only for fixes the fixtures reveal; report each fix.

- [x] 4.1 SQLite. A starter folder (`app.yaml` with `features: []`, `default` SQLite data source on a file built from
      `samples/legacy-orders/fixtures/sqlite.sql`, plus a `postgres` entry whose variable is unset). Import with
      `--datasource default --feature sales`; compare with the goldens; run `karu validate`, `karu fmt --check` and
      `karu db verify` on the folder (all exit 0, verify with no `error` line); import again into a second starter
      and compare byte for byte. Verify "SQLite fixture round trip", "Run twice", "Fixed-length code" (SQLite form).
- [x] 4.2 PostgreSQL (`[PostgresFact]`). Load `fixtures/postgresql.sql` into `PgSchema`, import into a starter whose only
      data source is `default` on PostgreSQL (amended during apply: a model declaring a SQLite data source refuses
      `schema:`, KARU720) with `--datasource default --schema <PgSchema.Name> --feature sales`, compare with the goldens after replacing the
      schema name, and run `karu db verify` (no `error` line). Verify "PostgreSQL fixture round trip", "Identity key",
      "Timestamp without time zone", "Reference column type on PostgreSQL", "Product sales view", and that
      `datasources.yaml` gained `platformSchema: karu_platform`.
- [x] 4.3 Sample comparison (D13), on both dialects: load the committed sample's metamodel and the imported one, and
      assert per sample entity the same table and id column, every sample column listed or ignored in the import, and
      every sample reference column an import reference to the same table. Assert the known differences of D13
      explicitly, so a later change to either side fails the test.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~DbImport"`,
then the backend gate.

## 5. char(n) trimming, fixture column and sample

Dependencies: none.

Files:
- `src/Karu.Metamodel/FieldDef.cs` (`FixedLength`, `[JsonIgnore]`, D11), `src/Karu.Data.PostgreSql/PostgreSqlValueConverter.cs`
  (`FromDb` String arm only).
- `samples/legacy-orders/fixtures/sqlite.sql`, `samples/legacy-orders/fixtures/postgresql.sql` (`"CustomerCode" char(8)`
  and its values, D12), `samples/legacy-orders/features/sales/sales.app.yaml`, `samples/legacy-orders/infra/storage/sales.yaml`,
  `samples/legacy-orders/README.md` (Customer row).
- Tests: new `tests/Karu.Metamodel.Tests/FixedLengthTests.cs`, `tests/Karu.Data.PostgreSql.Tests/ValueConverterTests.cs`,
  `tests/shared/MappedBehaviourScenarios.cs` (Customer JSON with `customerCode`; new scenario methods for the
  storage-mapping delta), `tests/Karu.Data.PostgreSql.Tests/MappedBehaviourTests.cs` and
  `tests/Karu.Data.Sqlite.Tests/MappedBehaviourTests.cs` (one `[Fact]`/`[PostgresFact]` per new scenario method), and
  every other test that pins Customer columns or JSON of the legacy-orders sample: start from
  `grep -rn "contactName\|RowVersion\|CompanyName" tests web/e2e --include=*.cs --include=*.ts` and list in the report
  each file changed (expected: `tests/Karu.Runtime.Tests/LegacyOrdersApiTests.cs`, `tests/Karu.Model.Tests/LegacyOrdersSampleTests.cs`,
  both `SchemaIntrospectorTests.cs` if they count columns, `web/e2e/brownfield.spec.ts` only if it lists Customer
  columns).

- [x] 5.1 Derivation. `FixedLength` is true for `char(8)`, `CHARACTER(8)`, ` character ( 8 ) `; false for
      `character varying(8)`, `varchar(8)`, `char`, `bpchar`, `text`, null. The metamodel JSON of `samples/backoffice` and
      `samples/legacy-orders` is unchanged apart from the new field.
- [x] 5.2 Converter. `FromDb` trims trailing spaces (only spaces) for a String field with `FixedLength`, keeps them
      otherwise, and leaves Enum and other types alone; `ToDb` and `ToQueryParameter` are unchanged. Verify "Varying
      text keeps its spaces" and "Managed entity unchanged" (a code-built managed entity on `PgSchema`).
- [x] 5.3 Sample and parity. With the new column, verify "Padded code read on PostgreSQL" (the stored value is padded:
      `SELECT octet_length("CustomerCode")` is 8) and "Same value on both providers" (create `BLAUS`, read, equality
      filter, `contains` filter `LAU`, sort by `customerCode`) through the shared mapped behaviour tests; `karu db
      verify samples/legacy-orders` on a SQLite database rebuilt from the fixture exits 0; the mapped-schema-check
      scenario "Fixture matches the sample" still holds on both providers.
- [x] 5.4 Frontend gate (the only browser group of wave 1): `cd web && npm ci && npm run build && npx playwright test`
      passes; fix `web/e2e/brownfield.spec.ts` only if a Customer column assertion fails.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Metamodel.Tests --filter "FullyQualifiedName~FixedLength" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~ValueConverter|FullyQualifiedName~MappedBehaviour|FullyQualifiedName~SchemaIntrospector|FullyQualifiedName~MappedSchemaCheck" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~MappedBehaviour|FullyQualifiedName~SchemaIntrospector|FullyQualifiedName~MappedSchemaCheck" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~LegacyOrders|FullyQualifiedName~Mapped"`,
then the backend gate and 5.4.

## 6. Docs

Dependencies: after groups 3 and 5.

Files:
- `docs/guide/build/existing-databases.md`: a new "Import the model" section before "The storage file" (walkthrough:
  starter `app.yaml` and `infra/datasources.yaml`, `karu db import` on the SQLite fixture with `--dry-run` then for
  real, reading the warnings, the edits a user makes next: entity and field renames, soft delete, `ignore`, value
  objects, permissions; then `karu validate` and `karu db verify`); `char(n)` trimming under "The storage file"; the
  "What later changes add" section updated (import is here; uuid, string and composite keys come with C4 and C5, and
  then the left-out tables import too). Say why the import writes `platformSchema: karu_platform` and that it can be renamed (design D9).
- `docs/guide/reference/cli.md`: a `db import` section after `db verify`, with every option, the exit codes, the output
  lines of D10 and an example.
- `docs/guide/reference/model-files.md`: in "The storage file", that `char(n)` types are read trimmed on PostgreSQL and
  that `karu db import` writes these files.

- [x] 6.1 Run every command of the walkthrough on a scratch copy and paste the real output; check that each message
      quoted in the docs matches design D10 and the import diagnostics; no page prints a connection string.

Test: the backend gate (docs only; confirms nothing else moved).

## 7. Integration only

Dependencies: after groups 4 and 6.

- [x] 7.1 Run the full gate with `KARU_TEST_POSTGRES` set and confirm no PostgreSQL test was skipped:
      `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && openspec validate add-db-import && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- validate samples/legacy-orders && (cd web && npm ci && npm run build && npx playwright test)`.
- [x] 7.2 Confirm greenfield is byte-identical: `git diff --stat origin/main -- samples/backoffice tests/*/golden src/Karu.Data.*/migrations`
      shows no changed file.
- [x] 7.3 By hand: import the SQLite fixture into an empty starter folder, run `karu validate` and `karu db verify` on
      it, and start the runtime on it. On PostgreSQL, open a customer of the sample with a `customerCode` and check the
      value shows without padding.

## Workflow follow-up

- Accept ADR-0044 (`status: accepted`) in the proposal pull request before apply.
- After apply and review, archive with `/openspec-archive-change add-db-import` and tick C3 in `docs/karu-brownfield.md`.
