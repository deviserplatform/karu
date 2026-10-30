# Design: references and queries

## Context

The walking skeleton (archived change `2026-10-29-add-walking-skeleton`) runs flat entities: `FieldDef` has no
reference type, `QueryResolver.ListQuery` selects root columns only (`ResolvedQuery` has no joins), migrations
support new tables only (`SnapshotDiff`), and the sample's `catalogue_product` table has no `deleted_at` and a
plain unique index. The Phase 0 spikes already proved the missing parts:

- `spikes/yaml-validator`: reference resolution with did-you-mean and qualify-it hints (`ModelRules.cs`), the
  `ref` and `queries` schema (`schemas/app.schema.json`) and the condition schema (`schemas/condition.schema.json`).
- `spikes/data-access`: a resolver with reference-path LEFT JOINs, aliases, LIKE escaping and the row-filter
  hook (`QueryResolver.cs`), SqlKata output for joins (FINDINGS.md), the own compiler (`HandWrittenSqliteCompiler.cs`).
- `spikes/angular-renderer`: a lookup combobox (`src/app/templates/lookup.ts`) and the `{ id, display }` value.

Tasks port and adapt from these; production code never references spike paths. The motivation is in
proposal.md; the behaviour is in the delta specs.

## Goals / Non-Goals

**Goals:**
- References, named queries and the soft-delete storage rules, end to end from YAML to the renderer.
- Keep the engines database-neutral: joins, the live-row filter and LIKE escaping are resolved before the
  query-compiler interface (ADR-0003); only the SQLite provider renders SQL (ADR-0021).

**Non-Goals:**
- Alter-column, add-column and index migrations. The dev database is recreated instead (proposal, BREAKING).
- Delete, update and restore endpoints; `deletedAt` is only ever set by SQL in tests.
- Query `params`, `.sql` queries, user filters, views, list pages bound to queries (slice 2 and later).
- `children`, `aggregate`, value objects, `default`, `pattern` and the other keywords of the pilot model.
- A `display:` keyword (the convention in the entity-references spec is fixed).
- Filtering joined (referenced) rows by `deletedAt`. Only the root is filtered (see D5).

## Decisions

### D1. Metamodel shape (Karu.Metamodel)

- `FieldType.Ref` is added. `FieldDef` gains `Target`, a `ReferenceTarget(string QualifiedName, string Table)`
  record, set only for references. The builder computes both strings from the resolved name, so `EntityDef` stays
  a tree without object cycles (self references are common: `Category.parent`).
- A reference's column is `Naming.Column(field) + "_id"` (`brand` → `brand_id`), computed by a new
  `Naming.ReferenceColumn`. The storage-collision rule in `NameRules.CheckField` uses the same function.
- `FieldDef.PlatformDeletedAt`: name `deletedAt`, type DateTime, column `deleted_at`, not required, read-only.
  `EntityDef.Fields` becomes `[id, deletedAt, ...declared]`. New helpers: `FieldDef.IsPlatform` (id or deletedAt),
  `EntityDef.DeclaredFields`, `EntityDef.DeletedAt`.
- `EntityDef.DisplayField`: the declared string field `name`, else the first declared string field, else `Id`.
  Computed once in the constructor, so every engine uses the same rule.
- Queries: `QueryDef(Name, Feature, From (qualified entity name), Select (paths), Where (ConditionDef?),
  OrderBy (OrderDef list))` in `FeatureDef.Queries`. `ConditionDef` is a neutral tree (`CondCompare(Path, CondOp,
  Value)`, `CondAll`, `CondAny`, `CondNot`) whose values are already typed by the path's terminal field (string,
  long, decimal, bool, DateOnly, DateTime, string list for `in`). `CondOp` lists the ten ADR-0002 operators; the
  Data layer maps it to its own `Op`. Rationale: the metamodel must not depend on Karu.Data or on YAML.
- `AppModel.FindQuery(feature, name)` mirrors `FindEntity`.

Alternative rejected: `FieldDef.Target` as an `EntityDef` object. It needs a two-phase mutable build and creates
cycles for self references.

### D2. Loading and validation (Karu.Model)

- `schemas/app.schema.json`: the field object gains `ref` (pattern `^([A-Z][A-Za-z0-9]*\.)?[A-Z][A-Za-z0-9]*$`),
  and `type` is no longer listed in `required`. The top level gains `queries` (keys `from`, `select`, `where`,
  `orderBy`, `additionalProperties: false`). The condition schema is ported from the spike into a `definitions`
  block inside `app.schema.json`. If `SchemaCheck` resolves external `$ref` files, a separate file is also fine.
  The group checks this and records the choice. Only keywords allowed by the editor-schema rule are used
  (`oneOf` and `$ref` are allowed; the forbidden list in `SchemaKeywordTests` is the check).
- "Either `type` or `ref`" and the keys a reference may not carry are C# rules in `FieldRules`, not schema
  `oneOf`, because they give one readable error at the right key (ADR-0002 notes that oneOf errors read poorly).
- A new `ReferenceRules` (ported from the spike's `ModelRules.cs`) builds a symbol table per feature (entities and
  queries), resolves `ref` and `from`, checks name uniqueness across kinds, and resolves query paths, condition
  values and `orderBy`. Did-you-mean uses edit distance ≤ 2, as in the spike.
- `deletedAt` is reserved next to `id` in `NameRules.CheckField`.
- New diagnostic codes, placed after the existing ones in `Codes.cs`:
  KARU307 ReservedFieldDeletedAt, KARU308 TypeOrRef, KARU309 NotForReference, KARU310 ReferenceUnresolved,
  KARU311 ReferenceNotEntity, KARU320 QueryPathUnresolved, KARU321 PathNotReference, KARU322 ConditionValue,
  KARU323 QueryParamNotSupported, KARU505 DuplicateElementName.
- The condition shorthand `{ <path>: value }` accepts dotted keys (`brand.name: Lumina`). The words `all`,
  `any`, `not`, `field`, `op` and `value` stay non-field keys (ADR-0002).
- `orderBy` items are a path string or `{ field: <path>, dir: asc|desc }`. We avoid a `-price` prefix because it
  would be a string mini-syntax.
- A condition on a path that ends in a reference field allows only `isNull`, because ids are data, not
  configuration.

### D3. Resolved query with joins (Karu.Data)

`ResolvedQuery` gains `RootAlias` and `Joins`. `ResolvedField` becomes `(Path, TableAlias, Column, Field,
OutputName)`, ported from the spike. The changes:

- Root alias `t0`; one join per distinct reference-path prefix, alias `j_<prefix with '.' → '_'>`
  (`j_category_parent`), `LEFT JOIN target AS alias ON parent.ref_col = alias.id`.
- **Output names are `c0, c1, ...`**, and `CompiledQuery.Select` maps them back to paths. Path aliases containing
  dots (`"brand.name"`) risk being split by SqlKata's `x as y` parsing, and short aliases avoid that for every
  dialect.
- The resolver always ANDs `t0.deleted_at IS NULL` as the first condition (ADR-0022: before any other filter;
  the future row filter goes after it). The compiler stays unaware of soft delete, so a replacement compiler
  inherits the rule.
- `QueryResolver.ListQuery(entity, request)` selects every field except `deletedAt`. For each reference field it
  also selects `<field>.<display field>` through a join, unless the target's display field is `id`. `sort=<ref>`
  sorts by that display column, then `t0.id`.
- `QueryResolver.NamedQuery(model, query, request)`: `select` paths plus `id`, plus the display join for any
  selected reference field; `sort` must be one of the select paths; `orderBy` applies when `sort` is absent.
- `QueryResolver.Lookup(entity, q, size)`: `id` and the display field, ordered by display then id. `q` becomes an
  escaped `contains` on the display field. When the display field is `id`, `q` must parse as an integer and
  becomes `id = q`; any other `q` gives no items.
- `QueryResolver.Exists(target, id)`: count of live rows with that id, used for reference checks.
- LIKE escaping (`\`, `%`, `_`) is ported from the spike and runs before the interface.

### D4. Records and endpoints (Karu.Data, Karu.Runtime)

- `Record` values for a reference are a `RefValue(long Id, string Display)` record; `RecordJson` writes
  `{ "id", "display" }` and skips `deletedAt`. Query rows are a `QueryRow` keyed by path, written with the
  terminal field's JSON format.
- `FieldRules.Validate` accepts a JSON integer for a reference (`type` error otherwise). `RecordService.Create`
  then runs one `Exists` per non-null reference inside the insert transaction and adds `reference` errors
  ("<Target label> <id> does not exist."). All errors are collected before returning 422.
- Endpoints: `GET /api/query/{feature}/{query}` and `GET /api/lookup/{feature}/{entity}` (`q`, `size`) are mapped
  before the `/api/{**rest}` catch-all. They use the same 400/404 error body as the data API.

### D5. Soft delete scope

Only the root table of a compiled read is filtered. A joined target that was deleted by SQL still shows its
display text. ADR-0022 forbids deleting referenced records once delete exists, so this case only arises from
hand-edited data, and a silent `null` would hide it. Revisit when the delete command is built (ADR-0023).

### D6. Migrations (Karu.Data, Karu.Data.Sqlite, Karu.Cli)

- Snapshot `formatVersion` 2. `SnapshotColumn` gains `references` (target table or null), and `deletedAt` appears
  as an ordinary column. `ModelSnapshot.Parse` throws a typed `SnapshotFormatException` for other versions.
  `karu migrations add` and `MigrationStatus` turn it into the regenerate-and-recreate message.
- Schema operations: `CreateTable` (columns render `REFERENCES` inline), `CreateUniqueIndex` (always partial on
  `deleted_at IS NULL`), new `CreateIndex` (`ix_<table>_<column>`, for reference columns). `ForNewEntity` emits
  table, then unique indexes, then reference indexes, in field order.
- `SnapshotDiff` orders new tables topologically by reference targets (stable: declaration order among
  independent tables). It ignores self edges and edges to tables that already exist. A cycle among new tables is
  an unsupported change: `"<A>, <B>: reference cycle"`. A field that changes from enum to reference is a changed
  column, so it is refused as before.
- Drift: `MigrationProblemKind.UnknownScript` when the journal lists a name with no file. `MigrationRunner`
  checks the same before applying anything and fails with the same message. The message names the script and
  says: "this database was built from other migration scripts; in development delete <file> and run `karu
  migrate`".
- The sample's migrations are regenerated twice on the branch: once in group 3 (still the flat Product, to keep
  every test green with snapshot v2) and once in group 8 for the catalogue (`0001_create_catalogue.sql`). Both
  times the old `migrations/` folder is deleted and `karu migrations add` is run. The golden copy in
  `tests/Karu.Data.Sqlite.Tests/Migrations/golden/` follows.

### D7. SQLite provider

- Type mapper: `Ref` → `INTEGER`, plus ` REFERENCES "<table>" ("id")`. `deleted_at` → `TEXT`.
- Value converter: `Ref` behaves like `Id` (long). `deletedAt` uses the datetime rule.
- `SqlKataQueryCompiler`: `From("table as t0")`, `LeftJoin("target as alias", "parent.col", "alias.id")`, and
  qualified column names in select, where and order. Golden files are added for the PostgreSQL and SQL Server
  compilers (join query, lookup query), and the existing product-list goldens are updated (aliases and the
  `deleted_at` filter).
- The partial index syntax `CREATE UNIQUE INDEX ... ON ... (...) WHERE "deleted_at" IS NULL` is SQLite DDL only.
  DDL has no cross-dialect golden test (ADR-0021 accepts this).

### D8. Default UI and renderer

- `UiField` gains `Lookup` (string). Type `ref` for reference fields. Columns and form fields skip platform
  fields (`IsPlatform`) instead of `FieldType.Id` only.
- Renderer: `FieldType` adds `'ref'` and `FieldMeta.lookup`. A list cell shows `value?.display ?? ''`. The form
  uses a lookup component ported from the spike: a text input with a debounced (250 ms) `GET {lookup}?q=&size=10`
  and a listbox of options. It holds `{ id, display }` and posts `id`. The required rule applies to the chosen
  value, not the typed text. The control works with mouse and Enter; arrow-key navigation is not in scope (the
  spike did not test it either).
- `renderer.spec.ts` runs against mocked metadata (`e2e/fixtures.ts`); `smoke.spec.ts` runs against the real
  runtime. The real database starts empty, so the smoke tests create a brand and a category through the data API
  before they fill the product form.

### D9. Sample model

`samples/backoffice/features/catalogue/catalogue.app.yaml` declares Product first (so the start route stays
`catalogue/product`), then Brand and Category as in the pilot model, without `aggregate`, `pattern` or
`default`. Product gains `status: { type: enum, required: true, values: [Draft, Active, Discontinued] }`. It
becomes a state field with a default in the commands slice. Queries `AllProducts` and `ActiveProducts` are copied
from the pilot model.

## Risks / Trade-offs

- [SqlKata quoting of aliased, joined columns differs per compiler] → the golden-SQL test for all three compilers
  covers the join and lookup queries; short `cN` output aliases avoid dotted aliases.
- [Recreating databases is fine only while no real data exists] → the drift message says "in development"; the
  alter-column change must land before the pilot holds real data (pilot README Q9, Q14).
- [One `Exists` query per reference on create] → at most a few references per entity; batch it later if
  profiling shows a cost.
- [Display convention may pick an unhelpful field] → it is deterministic and documented; a `display:` keyword can
  be added later without breaking models.
- [Only the root is filtered on `deletedAt`] → documented in D5; revisit with the delete command.
- [A large change for parallel subagents] → nine groups with disjoint file ownership per wave (tasks.md).

## Migration Plan

1. Merge the branch. Every developer deletes `samples/backoffice/data/backoffice.db` (and any copy) and runs
   `dotnet run --project src/Karu.Cli -- migrate samples/backoffice`.
2. A database left from the walking skeleton is refused at startup with that instruction (schema-migrations spec,
   "Database built from other scripts").
3. Rollback: check out the previous commit and recreate the database again.

## Open Questions

- Whether a deleted referenced record should show its display text or nothing (D5). Settle it with the delete
  command; no spec, approach or task changes now.
