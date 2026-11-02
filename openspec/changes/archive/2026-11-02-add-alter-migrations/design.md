# Design: add-alter-migrations

## Context

See proposal.md for the motivation. Current state, as read in the code:

- `SnapshotDiff.Compare` (`src/Karu.Data/Migrations/SnapshotDiff.cs`) returns `CreateTable`, `CreateUniqueIndex` and
  `CreateIndex` operations for new entities only. Every other difference goes into `Unsupported` as
  `<Entity>.<field>: field added|changed|removed`, `<Entity>: entity removed` or `table renamed`.
- The snapshot (`ModelSnapshot`, format 2) stores per column: field name, field type, required, unique,
  precision, scale and reference target table. It stores no column name (derived from the field name:
  `Naming.Column`, or `Naming.ReferenceColumn` for `ref`) and no enum values. A snapshot parsed from JSON has no
  `Source` entity. Only the new side of a diff has one.
- `IDdlGenerator.Render(SchemaOperation)` in each provider is a switch over the three operations with a throwing
  default arm. `ITypeMapper.ColumnType(FieldDef)` renders a column definition including `NOT NULL` and the inline
  `REFERENCES`.
- `MigrationRunner.Migrate` runs each pending script in its own transaction with its journal row. The SQLite
  connection factory opens connections with `Foreign Keys=True`.
- `renamedFrom` exists only in the design docs. It is not in `schemas/app.schema.json`, `FieldDef` or the loader.
  The `field` schema definition is shared by entity fields and command inputs (`app.schema.json` lines 16 and 126),
  and `FieldRules.Check` runs for both (`ModelRules.cs:48`, `CommandRules.cs:207`).
- Probe (python sqlite3 on SQLite 3.53.1, in the scratch folder, not committed): rebuilding a table that another
  table references, with create-new, copy, drop old, rename, fails with `FOREIGN KEY constraint failed` when
  foreign keys are on, and also with `PRAGMA defer_foreign_keys=ON` inside the transaction. It succeeds when
  `PRAGMA foreign_keys=OFF` is set before `BEGIN`. `PRAGMA foreign_key_check` inside the transaction then reports a
  broken reference as `(table, rowid, parent, fkid)`, and a rollback restores the old table. Self references
  (`catalogue_category.parent_id`) survive the rebuild because the new table's `REFERENCES "catalogue_category"`
  already names the final table.

## Goals / Non-Goals

**Goals:**
- Generate alter scripts for field add, drop, rename (by hint), type and constraint changes, and index changes,
  per declared dialect, with existing rows kept.
- Never write a statement that silently changes a stored value. Where the generator cannot know a value it writes a
  placeholder that blocks `karu migrate` until a reviewer replaces it.
- Keep the engines dialect-neutral (ADR-0021). The diff produces neutral operations, and each provider renders them.

**Non-Goals:**
- Entity removal (drop table), entity or table renames, entity-level `renamedFrom`, a CLI `rename` command
  (ADR-0015), SQL Server.
- A live schema reader at startup. The drift check stays snapshot- and journal-based, as built.
- Enum value changes. They need no DDL (no CHECK constraint exists), so stored values outside a shrunk value list
  are not detected. This is the same as today.
- Changing `samples/backoffice` or its committed migrations.

## Decisions

### D1. Scope: field renames only, everything else about entities stays refused

User decision. Still refused, with the same `Unsupported` mechanism and no file written: `<Entity>: entity
removed`, `<Entity>: table renamed from <old> to <new>`, reference cycles between new entities (unchanged), and
the PostgreSQL foreign-key name limit (D8). One refused change blocks the whole plan, as today.
Rejected: entity renames, which need an entity-level hint, table and index renames everywhere, and a rule for the
reference columns of other tables.

### D2. The `renamedFrom` keyword (group 1)

- `app.schema.json`, `definitions/field`: `"renamedFrom": { "type": "string", "pattern": "^[a-z][A-Za-z0-9]*$",
  "description": "The field's previous name; the migration generator renames the column instead of dropping it." }`.
  This is the only schema keyword the change adds. Entities keep `additionalProperties: false`, so an entity-level
  `renamedFrom` is an unknown key.
- `FieldDef` gains `string? RenamedFrom` as a new optional constructor parameter `renamedFrom: null` placed last,
  so every existing call compiles. `MetamodelBuilder.BuildField` sets it for typed and reference fields.
- Rules (new file `src/Karu.Model/Rules/RenameRules.cs`) with code KARU313 (`Codes.RenameHint`, the next free 3xx
  field-rule number; 312 is `DefaultValue` and 320 to 323 are query codes). Entity check, called in `ModelRules` after
  the per-field loop of each entity. The error sits on the `renamedFrom` value unless noted:
  - same as own name: `a field cannot be renamed from itself; remove 'renamedFrom' from '<field>'`
  - names a declared field: `'<old>' is still declared in <Entity>; 'renamedFrom' names the field's previous name, which no longer exists`
  - names `id` or `deletedAt`: `'<old>' is a platform field and cannot be renamed; remove 'renamedFrom' from '<field>'`
  - duplicate old name (on the second): `field '<first>' is already renamed from '<old>'; each previous name can be used once`
  - On command inputs, `CommandRules` reports at the `renamedFrom` key: `'renamedFrom' applies to entity fields only; remove it from the input '<input>'`.
- The hint has no runtime effect beyond the metamodel, and it is not written to the snapshot. Format 2 stays and
  committed snapshots stay byte-identical.

### D3. Neutral schema operations (group 2)

Added to `src/Karu.Data/Schema/SchemaOperation.cs`, with no change to the three existing records:

```text
AlterTable(EntityDef Entity, string Summary,
           IReadOnlyList<ColumnChange> Columns,
           IReadOnlyList<string> DroppedIndexes,          // index names, dropped first
           IReadOnlyList<(string From, string To)> RenamedIndexes,
           IReadOnlyList<SchemaOperation> CreatedIndexes)  // CreateUniqueIndex / CreateIndex, created last
ColumnChange =
  AddColumn(FieldDef Field, ColumnFill Fill)
  DropColumn(FieldDef Old)
  AlterColumn(FieldDef Old, FieldDef Field, Conversion Conversion)   // rename when Old.Column != Field.Column
ColumnFill = FillNull | FillValue(string EnumValue) | FillReview(string Reason)
Conversion(ConversionKind Kind, string? Reason, string? FillNullsWith)
ConversionKind = Same | Cast | Review
```

- `Entity` is the new entity. `SchemaOperation.Indexes(EntityDef)` is added: the index part of `ForNewEntity`,
  reused by `ForNewEntity` and by the SQLite rebuild.
- `Old` is a `FieldDef` rebuilt from the snapshot column (group 4: name, type, column from `Naming`, required,
  unique, precision, scale, a `ReferenceTarget` whose table is the snapshot's `references` and whose qualified name
  is taken from the snapshot table with that table name, label `new Label(name, name)`). The DDL generators can then
  call `ITypeMapper.ColumnType` on both sides.
- `Summary` is the dialect-neutral comment written above the statements (D6).
- The placeholder text: `ReviewPlaceholder.Name = "karu_review"` (group 3, `src/Karu.Data/Migrations/ReviewPlaceholder.cs`).
  Calls are `karu_review('<Entity.field>: <reason>', <old value expression>)` for conversions and
  `karu_review('<Entity.field>: value for existing rows')` for fills. Reasons contain only validated names,
  digits, spaces, commas and dots, so they need no quote escaping.

Rejected: one operation per column (`AddColumn`, `DropColumn` as top-level operations). SQLite must see every
change of a table at once to rebuild it once.

### D4. Conversion table (group 2, `src/Karu.Data/Schema/Conversions.cs`)

`Conversions.Classify(FieldDef old, FieldDef @new)` is the only place that decides review versus automatic. The
diff and both generators use it, so the dialects cannot drift. Type names in reasons are the snapshot names (`int`,
`decimal`, `string`, `bool`, `date`, `dateTime`, `enum`, `ref`).

| old → new | Kind | Reason when Review |
| --- | --- | --- |
| same type, same precision/scale, same target | Same | |
| int → decimal | Cast | |
| int, decimal, bool, date, dateTime, enum → string | Cast | |
| string → enum, enum → string | Same (both stored as text on every dialect) | |
| decimal → decimal, new scale ≥ old scale and new integer digits (p − s) ≥ old | Cast | |
| decimal → decimal, otherwise | Review | `decimal 12,2 to 12,1` |
| ref → ref with another target | Review | `ref Catalogue.Brand to ref Catalogue.Supplier` |
| anything else, including any change to or from ref | Review | `enum to ref`, `string to int` |

`required` is handled beside the type conversion: required → optional drops NOT NULL. Optional → required sets
NOT NULL, and when the new field is an enum with a `Default`, `FillNullsWith` = that value. Without a default, NULL
rows make the script fail, and it is rolled back (spec "Optional to required with missing values"). User decision:
this is a loud failure, not a placeholder. An `AddColumn` fill is `FillNull` for an optional field, `FillValue` for a
required enum with a default, and otherwise `FillReview("value for existing rows")`.

Rejected (user decision): refusing every non-lossless change, which leaves Q9's enum → ref impossible, and emitting
a plain CAST with a warning (SQLite's CAST turns `'abc'` into 0 without an error).

### D5. Diff (group 4)

`SnapshotDiff.Compare` keeps the new-entity path. For each entity present on both sides (matched by qualified name;
a changed table name stays refused), it builds one `AlterTable` when anything differs:

1. Match each new field to an old column by name. Otherwise, when `Source` field `RenamedFrom` is set, the old side
   has that name and the new side does not, match to it (rename). A hint that matches nothing is ignored.
2. Unmatched new fields → `AddColumn`. Unmatched old columns → `DropColumn`. Matched pairs that differ in column
   name, type, precision/scale, target or required → `AlterColumn` with `Conversions.Classify`.
3. Indexes, by name (`ux_<table>_<column>`, `ix_<table>_<column>`). The old set is computed from the old columns,
   the new set from the new entity. A rename whose old index exists and whose new one is wanted (same kind) →
   `RenamedIndexes`. On a Review `AlterColumn` (the column is replaced, D8; this wins over a rename of the same
   field) and on drops, old indexes → `DroppedIndexes`. Wanted indexes that do not exist after that → `CreatedIndexes`. A `Cast` keeps the column's
   indexes.
4. Possible rename: for each dropped and added pair in one entity with the same field type (and the same target for
   `ref`), with no hint, add a warning (D9).
5. The platform columns `id` and `deleted_at` never change. A snapshot always holds them in format 2.

Order in the plan: new tables (reference order, unchanged), then `AlterTable` operations in model declaration order.
New tables come first, so an added reference column can point at them.

`SnapshotDiffResult` gains `AlteredEntities`, `Review` (`<Entity.field>: <reason>`, one line each) and `Warnings`
(D9). `HasChanges` stays operations-or-unsupported.

### D6. Script text (group 7)

- The first line stays `-- Generated by karu migrations add from model diff: create A, B` for create-only scripts,
  so the committed sample and golden scripts do not change. With alterations it is
  `-- Generated by karu migrations add from model diff: create A; alter Catalogue.Product`, or `... diff: alter
  Catalogue.Product` without creates.
- Each `AlterTable` starts with `-- <Summary>`. The summary is
  `Catalogue.Product: add ean; drop legacyCode (data lost); rename warrantyMonths to warrantyPeriod; change price (decimal 12,2 to 15,2); required ean; optional name; unique name; not unique sku`,
  in field order of the new entity, then drops in old order.
- Default name (`ScriptWriter.DefaultName`): `create_<a>_and_<b>` (unchanged), `alter_<a>_and_<b>`, or
  `create_<a>_and_alter_<b>`. Entity names are snake case without the feature.

### D7. SQLite rendering (group 5)

`AlterTable` → rebuild when any `ColumnChange` is an `AddColumn` or `DropColumn`, or an `AlterColumn` whose column
name or `types.ColumnType` differs between `Old` and `Field`. Otherwise, render `DROP INDEX` statements for
`DroppedIndexes` and the `CreatedIndexes` (`RenamedIndexes` cannot occur without a column rename). If nothing is
left, render `-- SQLite storage does not change for <field list>`. Rebuild:

```sql
-- <Summary>
CREATE TABLE "karu_new_catalogue_product" (
  <every column of Entity in field order, via ITypeMapper>
);

INSERT INTO "karu_new_catalogue_product" ("id", "deleted_at", ...) SELECT "id", "deleted_at", <expr>... FROM "catalogue_product";

DROP TABLE "catalogue_product";

ALTER TABLE "karu_new_catalogue_product" RENAME TO "catalogue_product";

<every index of SchemaOperation.Indexes(Entity)>
```

- The `karu_` prefix is reserved by `Naming`, so `karu_new_<table>` cannot collide with a model table.
- Ids are copied, so rowids and references survive and new ids continue after the maximum.
- Copy expressions (`x` is the quoted old column). NULL stays NULL in every case:

| conversion | expression |
| --- | --- |
| Same, or Cast to the same storage (enum/string/date/dateTime → string, decimal widening) | `x` |
| int → decimal | `CAST(x AS REAL)` |
| int → string | `CAST(x AS TEXT)` |
| bool → string | `CASE x WHEN 1 THEN 'true' WHEN 0 THEN 'false' END` |
| decimal → string | `CASE WHEN x IS NULL THEN NULL ELSE printf('%.<scale>f', x) END` (printf turns NULL into `0.00`) |
| FillNullsWith v | `COALESCE(<expr>, 'v')` |
| Review | `karu_review('<reason>', x)` |
| AddColumn FillNull / FillValue v / FillReview | `NULL` / `'v'` / `karu_review('<Entity.field>: value for existing rows')` |

- Foreign keys are off during the script and checked before commit by the runner (D10). The rebuild does not
  include pragmas, so the script stays plain SQL that also works in a `sqlite3` shell when foreign keys are off.

### D8. PostgreSQL rendering (group 6)

Statement order per `AlterTable`, each statement on its own lines, separated by blank lines as today:

1. `DROP INDEX "<name>";` for `DroppedIndexes`.
2. `ALTER TABLE t DROP COLUMN "c";` for `DropColumn`.
3. Renames: `ALTER TABLE t RENAME COLUMN "a" TO "b";`, then `ALTER INDEX "<from>" RENAME TO "<to>";` for
   `RenamedIndexes`, then for reference columns `ALTER TABLE t RENAME CONSTRAINT "t_a_fkey" TO "t_b_fkey";`.
4. `AlterColumn`:
   - Same: no type statement.
   - Cast: `ALTER TABLE t ALTER COLUMN "c" TYPE <type without NOT NULL/REFERENCES> USING <expr>;`.
   - Review: add, update, drop, rename, because `USING` cannot hold a subquery (PostgreSQL: "cannot use subquery in
     transform expression"), and a reviewer's lookup usually is one. When the column name changes (enum `category`
     → ref `category_id`): `ADD COLUMN "category_id" bigint REFERENCES ...`, then `UPDATE t SET "category_id" =
     karu_review('...', "category")`, then `DROP COLUMN "category"`. When it stays (`string` → `int`): add
     `"karu_new_<c>"`, update, drop `"c"`, rename `"karu_new_<c>"` to `"c"`, and for a reference also
     `RENAME CONSTRAINT "t_karu_new_<c>_fkey" TO "t_<c>_fkey"`.
   - required: `UPDATE t SET "c" = 'v' WHERE "c" IS NULL;` when `FillNullsWith`, then `ALTER COLUMN "c" SET NOT
     NULL;`, or `DROP NOT NULL`.
5. `AddColumn`: `ALTER TABLE t ADD COLUMN "c" <type, REFERENCES inline, no NOT NULL>;`. A fill other than NULL
   adds `UPDATE t SET "c" = <fill>;`, and a required field then gets `SET NOT NULL`. Adding NOT NULL with a DEFAULT
   clause was rejected: it would leave a database default the model does not have.
6. `CreatedIndexes`, rendered as for new tables.

Cast expressions (`x` is the quoted column):

| conversion | `USING` |
| --- | --- |
| int → decimal, decimal widening | `x::numeric(p,s)` |
| int → string | `x::text` |
| bool → string | `CASE WHEN x THEN 'true' WHEN NOT x THEN 'false' END` |
| decimal → string | `x::text` (numeric(p,s) prints exactly `s` digits) |
| date → string | `to_char(x, 'YYYY-MM-DD')` |
| dateTime → string | `to_char(x AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS.MS')` |
| enum ↔ string | none (Same) |

String targets use `text COLLATE "C"`. Foreign-key names follow PostgreSQL's default `<table>_<column>_fkey`,
which inline `REFERENCES` produced for every existing table. PostgreSQL shortens such names over 63 bytes with its
own rule, which a script cannot reproduce. So the diff (group 4, dialect-neutral) refuses, as an unsupported
change, a reference rename, target change or reference-to-other change whose old or new
`<table>_<column>_fkey` (or `<table>_karu_new_<column>_fkey`) exceeds 63 bytes:
`<Entity.field>: foreign key name <name> is longer than 63 bytes`.

### D9. CLI output of `migrations add` (group 7)

After the written paths:

```text
review before `karu migrate` (replace each karu_review(...) call in every dialect's script):
  Catalogue.Product.category: enum to ref
warnings:
  Catalogue.Product.ean: dropped; its data is lost
  Catalogue.Product.warrantyMonths removed and warrantyPeriod added: if this is a rename, add `renamedFrom: warrantyMonths` to warrantyPeriod, delete the new scripts, restore migrations/model-snapshot.json and run `karu migrations add` again
```

Exit 0. The unsupported header becomes `unsupported schema changes:`. `ScriptPlan` and `MultiScriptPlan` gain
`Review` and `Warnings`, copied from the diff.

### D10. Runner (group 3)

- Before applying anything: `ReviewPlaceholder.Find(text)` returns the 1-based line numbers of `karu_review(`
  outside `--` comments, `/* */` comments and single-quoted literals. It is run on every pending script. If any are
  found, the run applies nothing and returns `MigrationFailureKind.Unreviewed` with the message
  `Migration 0002_alter_product.sql still has review placeholders on lines 9, 14: replace each karu_review(...) call with SQL, then run `karu migrate` again.`
  (one line per script). The CLI prints it as a refusal (like `UnknownScript`) and exits 1.
- New provider part `IMigrationSessionSql MigrationSession` on `IDialectProvider` (`Contracts.cs`):
  `string? BeforeScript` (run outside the transaction), `string? ForeignKeyCheck` (a query run inside the
  transaction after the script; any row is a violation), `string? AfterScript` (run in `finally`). SQLite:
  `PRAGMA foreign_keys = OFF`, `PRAGMA foreign_key_check`, `PRAGMA foreign_keys = ON`. PostgreSQL: all null,
  because DDL is transactional and foreign keys are enforced per statement.
- A violation rolls back and fails with `ScriptFailed` and the message
  `references without a target in <table> (rows 3, 7)`, grouped by table in first-seen order. The CLI prints it in
  the existing `migration <script> failed and was rolled back: <message>` form.
- No test code implements `IDialectProvider`. Only the two providers do, so the new member breaks nothing.

### D11. Parity hazards (each has a test)

| Hazard | Handling | Test (group) |
| --- | --- | --- |
| Column order differs (PostgreSQL appends added columns; SQLite rebuilds in field order) | Queries and writes always name columns; nothing reads by position | round trip reads by name (8) |
| bool/decimal/datetime to text differ by default | explicit expressions in D7/D8 | "Converted to string" on both (5, 6, 8) |
| `printf` turns NULL into `0.00` | `CASE WHEN x IS NULL` | "NULL kept in a conversion" (5) |
| `to_char` follows the session time zone | `AT TIME ZONE 'UTC'` | PG test sets `SET TIME ZONE 'Europe/Berlin'` before migrating (6) |
| Collation of altered text columns | `text COLLATE "C"` in every PG type statement | golden (6) |
| Index and FK names drift after renames | renamed with the column (D8); 63-byte refusal | golden and PG execution (6), diff test (4) |
| SQLite FK enforcement during rebuild | session part (D10) | runner tests (3) |
| New ids after rebuild | ids copied; rowid continues | round trip insert (8) |

### D12. Tests and fixtures

- Server-free goldens: `tests/Karu.Data.Sqlite.Tests/golden/alter_product.sqlite.sql` and
  `tests/Karu.Data.PostgreSql.Tests/golden/alter_product.postgresql.sql`, rendered from code-built operations in
  groups 5 and 6 (Product with `ean` added, `warrantyMonths` renamed to `warrantyPeriod`, `name` made unique, `price`
  widened to 15,2, `status` enum to string). Group 7 then checks that `PlanAll` on the matching snapshots renders
  exactly those operations.
- PostgreSQL tests use `[PostgresFact]` and run only with `KARU_TEST_POSTGRES`. Group 8 fails if any PostgreSQL
  test was skipped in its run (it runs with the variable set and checks the test summary for 0 skipped in the two
  PostgreSQL-backed projects).
- `samples/backoffice` and its `migrations/` stay unchanged. Alter tests copy the sample to a temp folder and edit
  the copy's YAML (the `CopyBackoffice` and CLI `CopyDir` helpers).

## Risks / Trade-offs

- [Foreign keys are off while a SQLite script runs] → `PRAGMA foreign_key_check` before commit catches every broken
  reference the script leaves. `ON DELETE` actions do not fire during a migration, and the platform declares none.
- [A reviewer deletes the placeholder but writes wrong SQL] → `karu migrate` cannot judge it. The round-trip tests
  show the intended lookup pattern, and the review stays human (ADR-0006).
- [Rebuilding a large SQLite table is slow and doubles its disk use for the transaction] → acceptable for the pilot
  (ADR-0019 sizes). PostgreSQL uses ALTER and rewrites only on a type change.
- [A dropped field loses data once applied] → the summary marks `(data lost)` and the CLI warns. The script must
  still be applied by someone after review.
- [Possible-rename detection is a heuristic] → warning only. A drop and add is never silently turned into a rename.
- [PostgreSQL FK name convention] → existing tables use the default names. The 63-byte refusal covers the case
  where the convention cannot be reproduced.
- [string → enum keeps values outside the list] → same as removing an enum value today. Noted in Non-Goals.

## Migration Plan

- No developer step: snapshot format, the sample's committed scripts and the existing databases stay as they are.
- Rollback of a failed alter script is automatic (one transaction per script). Rolling back an applied alter
  script needs a new script, as for any migration.
- Docs (group 8): ADR-0006 and ADR-0022 "More Information" get dated amendments (alter migrations built; drop and
  rename of entities still open). The pilot-model README marks questions 9 and 14 as settled for alter migrations
  and lists `renamedFrom` as built in the field-option table. The design plan's backlog note (line 359) drops "do
  not exist yet".

## Hint lifecycle (D13)

User decision: a `renamedFrom` hint is needed only until `karu migrations add` has written the rename and the
snapshot holds the new name. After that it can be removed. Removing it is a no-op: the hint is not in the snapshot
(D2), so the diff finds no change, no script is written and the startup drift check still passes. Keeping it is
harmless too, because D5 ignores a hint whose old name is no longer in the snapshot. The author deletes stale hints
by hand. A later CLI `rename` command (ADR-0015) may delete them automatically, but that is out of scope here. The
generator does not warn about stale hints, so an unchanged model produces exactly `no schema changes`.
