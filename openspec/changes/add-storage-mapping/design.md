# Design: add-storage-mapping

## Context

See proposal.md for the why, and [docs/design/karu-brownfield-plan.md](../../../docs/design/karu-brownfield-plan.md)
(Design sections 1 and 4, decisions B1, B2, B3, B8, B9 and B11) for the settled decisions. This design confirms them and
does not reopen them. It settles how they land in today's code.

What the code does today (read for this design):

- **Names.** `Naming.Table/Column/ReferenceColumn` (`src/Karu.Metamodel/Naming.cs`) derive every name and enforce
  `^[a-z][a-z0-9_]*$` and the `karu_` prefix in `EnsureStorageName`. `EntityDef` sets `Table` in its constructor and
  `FieldDef` validates `Column` and `Target.Table` in its constructor. Value-object part columns must start with
  `<field column>_` (`FieldDef` constructor). `ReferenceTarget(QualifiedName, Table)` carries no schema or key column.
- **Platform fields.** `EntityDef.Fields` is `[PlatformId, PlatformDeletedAt, (owner), ..declared]`; `Id` and `DeletedAt`
  are `Fields[0]` and `Fields[1]`. `FieldDef.PlatformId` and `PlatformDeletedAt` are static singletons (columns `id`,
  `deleted_at`). Many places compare by name (`FieldDef.PlatformId.Name`), which stays valid.
- **Reads.** `QueryResolver.Live()` adds `deleted_at IS NULL` to every query (`ById`, `ListQuery`, `Lookup`,
  `ReferencedBy`, `Matching`, `InIds`); joins use `targetEntity.Id.Column`; `ChildQueries.Live`; `ScenarioRecordResolver`
  builds its own `deletedAt` condition. `SqlKataQueryCompiler` builds `new Query($"{rq.Table} as {alias}")`, which SqlKata
  splits on `.` and quotes per part. `PlatformQueryCompiler` writes the pending-approval EXISTS with literal `b.id` and
  `b.deleted_at`.
- **Writes.** `SqliteWriteBuilder` and `PostgreSqlWriteBuilder` quote `entity.Table` as one identifier, return
  `entity.Id.Column`, filter updates and soft deletes with `DeletedAt.Column IS NULL`. `SavePipeline.Delete` checks
  references, soft-deletes and cascades through `AggregateWriter.Cascade`. Uniqueness is enforced only by the partial
  unique index and `IDbErrorMapper.TryMapUnique`, which parses `ux_<table>_<column>`.
- **Values.** The PostgreSQL converter reads id and reference values as `long` or `int` and throws on `short`. SQLite
  always returns `long`. Datetimes are bound as `timestamptz` UTC.
- **DDL.** Both type mappers write `REFERENCES "<Target.Table>" ("id")`. `SchemaOperation.CreateTable(EntityDef)` is
  the only table DDL entry, rendered by `IDdlGenerator.Render`.
- **Migrations.** `ModelSnapshot.From(entities)` emits every entity; `MigrationStatus.Check` compares journal and
  snapshot text and is called by `RuntimeHost` (exit 3) and `ScenarioContext`. No catalog query exists anywhere in
  `src/`; `SqlColumnCheck` only prepares statements.
- **Loading.** `ModelLoader` reads fixed infra file names and never enumerates `infra/`, so `infra/storage/*.yaml` is
  silently ignored today. `ModelFormatter.KindOf` formats only `infra/<file>.yaml` (two path parts).
- **API and UI.** `ApiEndpoints` write routes run `Find`, `ChildRoute`, `Refused` (403), id, body. No 405 exists.
  `EffectiveUi.CreateActions` and `RecordActions` and `Karu.Data/Commands/RecordActions` (row `_actions`) call
  `Access.Allows`. The renderer already hides create, edit and delete when metadata and `_actions` omit them
  (`list-template.ts`, `record-actions.ts`, `isReadOnlyRecord`), so it needs no change.

## Goals / Non-Goals

**Goals:**
- Mapped entities with single integer keys work end to end on SQLite and PostgreSQL: load, build, read, write, delete,
  check, scenarios, API, UI and browser.
- Greenfield output is byte-identical: `samples/backoffice` snapshot and scripts, every golden SQL, DDL and JSON file.
- Every mapping problem is found at load (YAML shape and binding) or before serving (live database).

**Non-Goals:**
- Typed, assigned, string, uuid or composite keys (C4, C5); `generate: uuidv7` (C4).
- `platformSchema` and moving `karu_*` tables (C2). Platform tables still go to the connection's current schema.
- `karu db import` (C3), legacy value tolerance (C6), `karu db adopt` and snapshot format 3 (C7).
- Name overrides on managed entities (B9). SQL Server.
- Writing through stored procedures, triggers beyond "read-only", or two-way schema sync.

## Decisions

### D1. Choices made for this change (please review)

The brownfield plan leaves these to this change. Each is decided here; the rejected options are listed.

1. **Live condition of a flag column: `IS NOT TRUE`** (SQLite `IS NOT 1`), so a null flag is live, and deleting sets it
   to true. Rejected: `= false` (hides rows whose legacy flag is null); making a nullable flag a check error (too strict
   for legacy tables).
2. **Flag column types.** A flag is `boolean` on PostgreSQL and an integer 0/1 or `BOOLEAN`-declared column on SQLite.
   Integer flags on PostgreSQL wait for C6 (integer booleans). Rejected: guessing the family at write time.
3. **Uniqueness of mapped entities: a platform pre-check.** Before an insert or update of a unique field, the pipeline
   counts live rows with the same value (excluding the record) in the same transaction and refuses with 422 `unique`.
   Karu creates no index on a mapped table. A database unique violation that the pre-check missed (a concurrent writer
   outside Karu) stays a server error, as today for unmapped violations. Rejected: mapping arbitrary existing index
   names to fields (needs introspection on every write).
4. **Integer widths.** Ids and references stay `long` in the engine. Reads widen `short` and `int`. A declared
   `type: smallint` or `integer` (on `id`, a reference or an `int` field) sets a write range check (422 `outOfRange`),
   applied on every dialect, because the type describes the logical domain of the column. Without a declared type the
   engine assumes 64 bits and the check warns when the live column is narrower. Rejected: reading widths from the live
   schema into the metamodel at startup (the metamodel is immutable and built before the database is opened).
5. **`generate` defaults to `identity`.** `default` means "the database fills the column" (a default expression,
   serial, or SQLite rowid); `identity` requires an identity, serial or rowid column. Both omit the key from the INSERT.
   `sequence: <name>` inserts `nextval(CAST(@seq AS regclass))` with the name bound as a parameter. `none` is legal
   only on read-only entities in this change (KARU721 otherwise), so the schema keeps its final shape for C4.
6. **Read-only entities: 405 before 403.** The storage flags are static and the same for every caller, so the API
   answers 405 `readOnlyEntity` or `deleteDisabled` right after `Find` and `ChildRoute`, before `Refused`. A read-only
   entity has no `<Entity>Create` page.
7. **What counts as writing a read-only entity (KARU723):** any command `on:` it (custom, transition, sets, handler,
   collection, or `kind`), a handler `data.creates` entry naming it, a `create`, `update` or `delete` permission entry,
   and a UI override page of template `form` on it. For delete-disabled entities: a `kind: delete` command or a
   `delete` permission entry. Approvals need commands, and jobs run commands, so both are covered transitively.
8. **Aggregates.** All members are managed or all mapped; mapped members share one delete behaviour (all soft, all hard
   or all disabled); `readOnly` only on roots. A hard delete of a root deletes children first, then the root, in one
   transaction. With deletes disabled, an update that removes a child is refused with 422 `deleteDisabled` on the
   collection. Rejected: per-member delete behaviour (cascade semantics become ambiguous).
9. **PostgreSQL `timestamp without time zone`.** A datetime field or timestamp soft-delete column on such a column must
   declare `type: timestamp`; the converter then binds UTC wall time with `DateTimeKind.Unspecified` and reads it back
   as UTC. Rejected: inferring from the live schema at write time; relying on the session time zone.
10. **`dialect` in the storage file** is optional and only needed with physical `type`s; it must be a declared dialect.
    `schema` and `sequence` are refused when any SQLite data source is declared (the strictest declared dialect wins,
    as for decimal precision). Physical types are compared only when the active data source has the file's dialect;
    integer range checks from them apply everywhere (item 4).
11. **Mapped entities have no `deletedAt` field.** Their soft-delete column is a storage property, not a field. This
    keeps record JSON, UI and conditions free of it without new hiding rules. `EntityDef.DeletedAt` keeps its type and
    throws for mapped entities, so every call site that still assumes it fails loudly in tests rather than silently
    reading `deleted_at`; groups 5, 6 and 10 move their call sites to `EntityDef.SoftDelete`.
12. **The e2e fixture database is built with `python3`'s `sqlite3` module** in `web/e2e/serve.sh` and CI, because no
    `sqlite3` CLI is installed and no new package is allowed. Rejected: a hidden `karu` command that runs SQL files.
13. **The sample declares one role, `Clerk`, and the dev user `clerk.dev`** (amended during apply, approved by the
    decision-maker): scenario steps need an `as:` identity, so the sample has `infra/identity.yaml` and a `permissions`
    block that grants no write the storage file forbids. Scenarios select a mapped record that has no unique field by
    its key. Role interplay (403 vs 405, KARU723 on permissions) is still tested on fixture models.
14. **Error messages** (pinned): 405 `readOnlyEntity` "`<Entity label>` is read-only.", 405 `deleteDisabled`
    "`<Entity label>` cannot be deleted.", 409 `referenced` from a hard-delete foreign key "This record is referenced by
    other rows in the database.", 422 `outOfRange` "`<Field label>` must be between `<min>` and `<max>`.", 422
    `deleteDisabled` on a collection "`<Child label>` rows cannot be removed.".

### D2. Storage file shape (group 1)

```yaml
# infra/storage/sales.yaml
dialect: postgresql                         # optional; needed only with physical `type`s
entities:
  Order:
    mode: mapped                            # managed (default) | mapped
    schema: sales                           # PostgreSQL only
    table: Orders
    id: { column: OrderID, generate: identity, type: integer }   # generate: identity | default | none | { sequence: <name> }
    owner: OrderID                          # child entities only
    columns:
      customer: CustomerID                  # a column name
      orderDate: { column: OrderDate, type: timestamp }          # or { column, type }
      shipTo: { line1: ShipAddress, city: ShipCity }             # value-object parts
    softDelete: { column: CancelledAt, kind: timestamp, type: timestamp }   # or { column, kind: flag }; absent = none
    delete: hard                            # disabled (default) | hard; only without softDelete
    readOnly: true
    ignore: [RowVersion]
```

- `schemas/storage.schema.json`, draft-07, `definitions` (not `$defs`), `additionalProperties: false` everywhere. Entity
  keys use `patternProperties` `^[A-Z][A-Za-z0-9]*$` with `additionalProperties: false` at the `entities` level, so a
  wrong key reads as an unknown key; the binding to declared entities is a C# rule (KARU715).
- A column entry is `"type": ["string", "object"]` with `pattern` (strings) and `properties` `column`, `type` or
  value-object part names (objects); no `oneOf`. The part-map vs `{column, type}` distinction is a C# rule.
- `generate` is `"type": ["string", "object"]`: enum `identity`, `default`, `none`, or `{ sequence: <name> }`.
- Name pattern `^[A-Za-z_][A-Za-z0-9_$]*$` in the schema for `schema`, `table`, columns, `owner`, `ignore` items; byte
  length and the `karu_` prefix are KARU717 in C#.
- `SchemaCheck.Containers` gets labels for `entities` ("entity") and `columns` ("column").

### D3. Loading and formatting (group 1)

- `ModelLoader` enumerates `infra/storage/*.yaml` (sorted, ordinal), schema-checks each through `ValidateFile` with the
  new `SchemaCheck.Storage`, and adds `LoadedModel.Storage` (a list of `YamlFile`). Other files in `infra/storage/` are
  KARU604 warnings; subfolders are ignored like other `infra/` subfolders.
- `ModelFormatter`: new `ModelFileKind.Storage` for `infra/storage/<name>.yaml`; sections are `entities` and each
  entity; `id`, `softDelete` and `{ column, type }` entries stay flow maps on one line; `columns` holds one entry per
  line. `FormatCommand.Files`, `Trees` and `Difference` include storage files.
- `ModelRules.Apply` registers `StorageRules.Check` and `StorageWriteRules.Check` (empty bodies here; group 4 fills them)
  and a KARU714 check in `StorageRules.CheckFileNames` that group 1 implements.
- `SchemaKeywordTests` pin 10 schema files.

### D4. Diagnostics (group 1 adds every constant with its doc comment)

| Code | Name | Message (pinned start) |
| --- | --- | --- |
| KARU714 | `StorageFile` | "`<name>` is not a feature listed in app.yaml" |
| KARU715 | `StorageBinding` | "the `<feature>` feature declares no entity `<E>`" / "`<E>` has no field `<f>`" / "field `<f>` is computed and has no column" |
| KARU716 | `StorageIncomplete` | "mapped entity `<E>`: `<item>` has no column" / "...: `table` is missing" / "...: `id` is missing" / "...: the owner column is missing" |
| KARU717 | `MappedName` | "`<name>` is not a valid mapped name" / "the `karu_` prefix is reserved for the platform" / "`<name>` has more than 63 bytes" / "a dot is not allowed; the schema goes in `schema`" |
| KARU718 | `ColumnTwice` | "column `<C>` is already mapped to `<field>`" |
| KARU719 | `TableTwice` | "table `<T>` is already mapped by `<E>`" / "table `<T>` is the table of managed entity `<E>`" |
| KARU720 | `StorageDialect` | "SQLite has no schemas" / "sequences need PostgreSQL" / "physical types need the file's `dialect`" / "`<d>` is not a dialect that infra/datasources.yaml declares" |
| KARU721 | `KeyGeneration` | "the application model's id is generated; `generate: none` needs an assigned id" |
| KARU722 | `ManagedOverride` | "a managed entity keeps its derived names; `<key>` needs `mode: mapped`" |
| KARU723 | `ReadOnlyWrite` | "`<E>` is read-only in infra/storage/`<f>`.yaml" / "deletes of `<E>` are disabled in infra/storage/`<f>`.yaml" |
| KARU724 | `DeleteStrategy` | "hard delete needs soft delete none" / "the members of the `<Root>` aggregate must share one delete behaviour" / "an aggregate must be all managed or all mapped" / "`readOnly` is set on the aggregate root only" |

Errors at the YAML node; KARU716 at the entity key. All are errors. Check `Codes.cs` again before adding; 714 and up
were free on 2026-12-03.

### D5. Metamodel and builder (group 3)

- `src/Karu.Metamodel/EntityStorage.cs` (new): `EntityStorage(Mode, Schema, KeyGeneration, Sequence, SoftDelete,
  DeleteMode, ReadOnly, Ignore, Dialect)` with `StorageMode { Managed, Mapped }`, `KeyGeneration { Identity, Default,
  None, Sequence }`, `SoftDeleteDef(Kind, Column, PhysicalType)` with `SoftDeleteKind { Platform, None, Timestamp,
  Flag }`, `DeleteMode { Soft, Hard, Disabled }`, and `EntityStorage.Managed` (the default). These are metamodel types
  in `Karu.Metamodel`, not `Karu.Metamodel.Infra`, like `Table` today; the layer boundary test stays green.
- `EntityDef` gains an optional last constructor parameter `EntityStorage? storage`, `Storage`, `IsMapped`, `Schema`,
  `SoftDelete` (Platform for managed), `ReadOnly`, `DeleteAllowed`, and `Allows(StandardAction)` (create, update,
  delete per the storage flags). `Table` is the mapped name for mapped entities. Mapped `Fields` are
  `[id, (owner), ..declared]`; `Id` is a per-entity `FieldDef` named `id` with the mapped column. `DeletedAt` throws
  `InvalidOperationException` for mapped entities (D1 item 11); `HasDeletedAt` tells callers.
- `FieldDef` gains `PhysicalType` (string?) and `IntegerWidth` (16, 32 or 64; from `smallint`/`int2`, `integer`/
  `int`/`int4`, else 64) and a `mapped` constructor flag that validates names with `Naming.EnsureMappedName` and lifts
  the part-column prefix rule. `ReferenceTarget` gains optional `Schema` and `KeyColumn` (default `id`) so DDL and
  joins never assume `id`.
- `Naming.EnsureMappedName(name, what)`: pattern, 63 UTF-8 bytes, no `karu_` in any case, no dot.
- `MetamodelBuilder.Storage.cs` (new partial): `ReadStorage(loaded)` returns a lenient lookup
  `entity qualified name → (EntityStorage, column map, physical types, owner)` that never throws (rules report errors).
  `BuildEntity` and `BuildField`/`BuildValueField` in `MetamodelBuilder.cs` take names from it when the entity is mapped.
  Reference targets get the target's schema, table and key column; references are resolved after every entity's
  storage is known.

### D6. Storage rules (group 4)

`Rules/StorageRules.cs`: KARU715 to KARU722 and KARU724 on the loaded trees (feature app files plus storage files),
skipped for a file with structural errors (`CommandRules.HasStructuralErrors`). Order: binding, names, completeness,
columns once, tables once, dialect, generation, managed overrides, delete strategy, aggregates. `Rules/
StorageWriteRules.cs`: KARU723 per D1 item 7, reading commands, contracts' `data.creates`, `permissions` and UI pages.
Group 4 also writes the `samples/legacy-orders` model (D15) and a test that it loads with no diagnostics.

### D7. Reads (group 5)

- `src/Karu.Data/Query/LiveCondition.cs` (new): `For(EntityDef, alias)` returns the resolved live condition: `IS NULL`
  on `deleted_at` (managed) or the timestamp column, `NOT TRUE` on a flag column, or none. A new resolved condition kind
  `RNotTrue` compiles to `IS NOT TRUE` (PostgreSQL) and `IS NOT 1` (SQLite) in `SqlKataQueryCompiler`.
- `QueryResolver.Live`, `ChildQueries.Live`, `ScenarioRecordResolver`, `UserFilters` and `Scope.Field` use it; the
  `deletedAt` path step stays valid only where the entity has the field.
- `ResolvedQuery` and `ResolvedJoin` carry an optional schema; the compiler writes `schema.table as alias`, which
  SqlKata quotes per part. Joins use the target's key column. The id tie-break sort uses `entity.Id.Column`.
- `PlatformQueryCompiler` pending-approval EXISTS: `b.<key column>` and the target's live condition.
- Goldens: new `MappedGoldenSqlTests.cs` in both data test projects (`mapped_*.{sqlite,postgresql}.sql`) for list,
  get, join, lookup, flag, timestamp and none live conditions, schema qualification, and the EXISTS. Existing goldens
  stay byte-identical.

### D8. Writes, values and error mapping (group 6)

- `src/Karu.Data/Dialect/SqlIdentifiers.cs` (new): `Table(schema, table, quote)` renders `"schema"."table"` or
  `"table"`. Both write builders, `PlatformContracts` untouched (platform tables stay unqualified until C2).
- `IWriteBuilder`: `Insert` omits the key for identity/default, adds `nextval(CAST(@seq AS regclass))` for sequences;
  `Update` uses the entity's live condition; `SoftDelete` sets the timestamp column or `TRUE`/`1` for a flag; new
  `HardDelete(entity, id)` with a default body that throws. `IDbErrorMapper.TryMapForeignKey(DbException)` (default
  false): SQLite extended code 787, PostgreSQL SQLSTATE 23503.
- Converters: PostgreSQL reads `short`, `int`, `long` for id, reference and int fields (int fields range-checked to
  32 bits); `timestamp` physical type binds `DateTime` with `Kind = Unspecified` holding UTC and reads as UTC.
- Goldens: new `MappedWriteGoldenSqlTests.cs` in both data test projects. Existing `soft_delete_product`,
  `update_product` and insert goldens stay byte-identical.

### D9. DDL for mapped entities and references (group 7)

- Type mappers write `REFERENCES <SqlIdentifiers.Table(target schema, target table)> ("<target key column>")`; for a
  managed target this is exactly today's text.
- DDL generators render `CreateTable` of a mapped entity for fixtures only (D14): qualified name, key column typed by
  its declared type (else `bigint` / `INTEGER`) with `GENERATED BY DEFAULT AS IDENTITY` or `INTEGER PRIMARY KEY`, the
  soft-delete column (`boolean NOT NULL DEFAULT false` / `INTEGER NOT NULL DEFAULT 0`, or a nullable timestamp), and no
  `deleted_at` or partial indexes. PostgreSQL emits `CREATE SCHEMA IF NOT EXISTS` first when a schema is set.
- Goldens: new `MappedDdlTests.cs` in both data test projects; existing DDL goldens unchanged.

### D10. Save pipeline (group 10)

- `SavePipeline.Delete`: disabled → `DeleteStatus.Disabled` (the API already answered 405; this guards other callers);
  soft (any kind) → `SoftDelete`; hard → children first, then `HardDelete`, a foreign-key violation rolls back and
  returns `Referenced` with the D1 message. The referenced check uses each referencing entity's live condition.
- Unique pre-check for mapped entities (D1 item 3) and the integer range check (D1 item 4) run with the other field
  rules, before SQL.
- `AggregateWriter`: cascade per strategy; child removal on delete-disabled aggregates → 422 `deleteDisabled`.
- `RecordService`, `CollectionActionStep`: key column and live condition from the entity.

### D11. API and UI metadata (group 8)

- `ApiEndpoints`: POST, PUT and DELETE answer 405 per D1 item 6 using `EntityDef.Allows`; the error envelope is the
  existing `Errors(405, ...)`.
- `EffectiveUi`: no create action and no `<Entity>Create` page for read-only entities; `RecordActions` drops `update`
  and `delete` per `Allows`. `Karu.Data/Commands/RecordActions` drops them from `_actions`. Metadata of entities that
  are not mapped is byte-identical (`golden/product-metadata.json`).

### D12. Schema reader (group 2)

- `src/Karu.Data/Schema/DatabaseSchema.cs` (new): `DatabaseSchema(Tables)`, `SchemaTable(Schema, Name, IsView,
  Columns, PrimaryKey, ForeignKeys, Indexes, Checks, HasTriggers)`, `SchemaColumn(Name, NativeType, Family, Length,
  Precision, Scale, Nullable, Default, IsIdentity, Collation)`, `SchemaForeignKey(Name, Columns, TargetSchema,
  TargetTable, TargetColumns)`, `SchemaIndex(Name, Columns, Unique, Predicate)`, `TypeFamily` enum, and
  `SchemaFilter(Schemas, Tables)`. Sequences: `DatabaseSchema.Sequences` (PostgreSQL only).
- `ISchemaIntrospector.Read(DbConnection, SchemaFilter)`; `IDialectProvider.Introspector` with a default body that
  throws `NotSupportedException`.
- PostgreSQL: `pg_class`, `pg_namespace`, `pg_attribute` with `format_type`, `attidentity`, `pg_attrdef`, `pg_index`
  key order (`unnest(indkey) WITH ORDINALITY`), `pg_constraint` (p, f, u, c), `pg_trigger` (not internal), `pg_sequence`;
  the current schema from `current_schema()`. Names bound as `text[]` parameters.
- SQLite: `sqlite_schema`, `pragma_table_xinfo(?)`, `pragma_foreign_key_list(?)`, `pragma_index_list(?)`,
  `pragma_index_info(?)` as table-valued functions with bound names. `INTEGER PRIMARY KEY` is the rowid identity.
  Families by declared-type affinity with the D-spec exceptions (`BOOLEAN`, `DATE`, `DATETIME`, `TIMESTAMP`).
- Group 2 also writes `samples/legacy-orders/fixtures/{sqlite,postgresql}.sql` (D15) and tests both readers on them.

### D13. Mapped schema check (group 9)

`src/Karu.Data/Migrations/MappedSchemaCheck.cs`: `Check(AppModel, IDialectProvider, DbConnection, string dialect)`
returns `MappedSchemaFinding(Severity, Entity, Table, Column, Message)` with `Severity { Error, Warning, Note }`, one
row per item of the mapped-schema-check spec. Field type to family:

| Field type | SQLite family | PostgreSQL family |
| --- | --- | --- |
| id, ref, int | integer | integer |
| decimal | real, decimal, integer | decimal |
| string, enum | text | text |
| bool | boolean, integer | boolean |
| date | date, text | date |
| datetime | datetime, text | datetime |

Native type comparison normalises PostgreSQL aliases (`int4` = `integer`, `int8` = `bigint`, `int2` = `smallint`,
`varchar` = `character varying`, `timestamp` = `timestamp without time zone`, `timestamptz` = `timestamp with time
zone`, `bool` = `boolean`) and ignores case and spaces.

### D14. Migrations, startup and `karu db verify` (group 11); scenario databases (group 12)

- `ModelSnapshot.From` skips mapped entities. `SnapshotDiff.CreationOrder` ignores references to tables not in the
  snapshot; `AlterDiff.OldField` resolves a reference whose target is not in the snapshot from the current model.
- `src/Karu.Data/Migrations/MappedEntities.cs` (new): `InSnapshot(snapshot, model)` lists mapped entities whose table is
  in the snapshot; `migrations add` and `migrations check` refuse with exit 1 (message "`<E>` is in
  migrations/model-snapshot.json and cannot become mapped; a table Karu created stays managed").
- A missing `migrations/` folder or dialect folder means no scripts and an empty snapshot in `MigrationStatus`,
  `MigrationRunner` and `karu migrate`, but only when the model has no managed entity; otherwise today's messages.
- `MigrationStatus.Check` gains an optional `AppModel? model` and an optional findings list: when connected and the
  model has mapped entities, it runs `MappedSchemaCheck`; errors become `MigrationProblem(MappedSchema, ...)`,
  warnings and notes go to the list. `RuntimeHost` (group 11 is its only owner) logs them with the app logger after the
  app is built.
- `src/Karu.Cli/DbCommand.cs` (new) for `karu db verify`; `Program.cs` adds `case "db"` and the usage line. Data source
  selection reuses `DataSources.Select`; unreachable sources print only the data source name.
- Group 12: `src/Karu.Data/Migrations/MappedFixture.cs` renders `CreateTable` for every mapped entity in reference order
  through the provider's DDL; `ScenarioContext` runs it before the app migrations, then the migration status check with
  the model (which runs the mapped check), and allows a missing `migrations/` folder per above.

### D15. Sample `samples/legacy-orders` (groups 2, 4, 12, 13)

Fixture schema (same logical schema in both scripts; PostgreSQL text columns `COLLATE "C"`, mixed-case names quoted,
no schema prefix so `Search Path` decides; SQLite datetimes in Karu's text form `yyyy-MM-dd HH:mm:ss.fff`):

| Table | Key | Columns | Notes |
| --- | --- | --- | --- |
| `categories` | `category_id` smallint identity (SQLite rowid) | `name` varchar(60) not null unique, `description` text | |
| `Customers` | `CustomerID` integer identity | `CompanyName` varchar(40) not null, `ContactName` varchar(30), `City` varchar(30), `Country` varchar(15), `RowVersion` integer not null default 1 | mixed case; `RowVersion` ignored |
| `employees` | `employee_id` serial (SQLite rowid) | `first_name`, `last_name` not null, `hired_on` date | read-only in the model |
| `products` | `product_id` bigint identity | `product_name` varchar(40) not null, `category_id` smallint FK, `unit_price` numeric(10,2) not null default 0 (SQLite REAL), `discontinued` boolean not null default false, `is_deleted` boolean not null default false | flag soft delete |
| `Orders` | `OrderID` integer identity | `CustomerID` integer not null FK, `EmployeeID` integer FK, `OrderDate` timestamp not null (SQLite `TIMESTAMP`), `ShipCity` varchar(30), `CancelledAt` timestamp | timestamp soft delete |
| `order_items` | `order_item_id` integer identity | `order_id` integer not null FK, `product_id` bigint not null FK, `quantity` smallint not null | hard delete |
| `product_sales` (view) | `product_id` | `product_name`, `units_sold` (sum of live order items of live orders, 0 when none) | read-only |

Rows: 3 categories, 4 customers, 3 employees, 6 products (one with `is_deleted` true), 4 orders (one cancelled), 8
order items. Model: `app.yaml` (`features: [sales]`, no roles), `features/sales/sales.app.yaml` (value object `Place {
city, country }`; entities `Category`, `Customer` with `place: Place?`, `Employee`, `Product`, `Order`, `OrderItem`,
`ProductSales`), `infra/datasources.yaml` (`default` sqlite `data/legacy-orders.db`, `postgres` with
`connectionEnv: KARU_POSTGRES_CONNECTION`), `infra/storage/sales.yaml` (`dialect: postgresql`; `category` reference and
category key `type: smallint`; `OrderDate` and `CancelledAt` `type: timestamp`). Group 13 adds `README.md` (build
the database from the fixture, verify, run). `data/` is already git-ignored (`samples/*/data/`). Scenarios (group 12): a flagged product is not listed, a cancelled
order is not found, deleting an order item removes it, creating an order with a customer.

### D16. Browser test (group 14)

`web/e2e/serve.sh` builds `$TMP/legacy-orders/data/legacy-orders.db` from `fixtures/sqlite.sql` with
`python3 -c "import sqlite3,sys; ..."`, runs `karu db verify`, and starts a third runtime on port 5182.
`web/e2e/brownfield.spec.ts` uses absolute `http://localhost:5182` URLs: order list with customer names, product detail,
`ProductSales` list without a create button and a detail without Save, `Customer` detail without Delete, and a hard
delete of an order item the test created itself (both viewport projects share the database).

### D17. Parity hazards (same results on SQLite and PostgreSQL)

| Hazard | Fix | Test |
| --- | --- | --- |
| Flag semantics (boolean vs 0/1, nulls) | `IS NOT TRUE` / `IS NOT 1` | golden + behaviour test with a null flag |
| Text order (`varchar` default collation vs SQLite BINARY) | fixture columns `COLLATE "C"`; guide says mapped tables sort by their own collation | sort by `companyName` in the behaviour test |
| NULL ordering | existing compiler `NULLS FIRST` / `DESC NULLS LAST` | sort by nullable `shipCity` |
| `timestamp` vs `timestamptz` | D1 item 9 | UTC round trip on PostgreSQL |
| smallint/integer widths | widen on read, range check on write | category id read; `outOfRange` |
| Identifier case | every mapped name quoted | mixed-case `Orders`/`OrderDate` queries |
| Decimal storage (REAL on SQLite) | prices with exact sums | list `unitPrice` |

### D18. Waves and file ownership

See tasks.md. One owner per wave for: `Codes.cs`, `ModelRules.cs`, `SchemaCheck.cs` (group 1); `MetamodelBuilder.cs`
(group 3); `Contracts.cs` (group 2 in wave 1, group 6 in wave 3); `QueryResolver.cs` (group 5); `SavePipeline.cs`
(group 10); `ApiEndpoints.cs` (group 8); `RuntimeHost.cs`, `MigrationStatus.cs`, `Program.cs` (group 11);
`ScenarioContext.cs` (group 12); `samples/legacy-orders` model files (group 4, then group 12 for scenarios, group 13
for the README); fixture SQL (group 2); `web/` (group 14).

## Risks / Trade-offs

- [`EntityDef.DeletedAt` throws for mapped entities; a missed call site fails at run time] → it fails in tests first;
  group 13's behaviour tests exercise every endpoint on mapped entities, and the review prompt lists the places.
- [Schema and mixed-case names in raw SqlKata fragments] → golden SQL per dialect for every mapped query shape.
- [Uniqueness pre-check races a writer outside Karu] → the database's own constraint is the last guard; documented.
- [PostgreSQL varchar collation differs from SQLite order] → fixture uses `COLLATE "C"`; the guide documents it.
- [Hard delete leaves no trace of the row] → the audit trail still records `Deleted` with the values.
- [A mapped view's key is not unique] → the check warns; the guide says to map views with a unique key column.
- [The e2e step needs `python3`] → present on the dev host and GitHub's Ubuntu runner; serve.sh fails with a clear
  message otherwise.

## Migration Plan

Nothing to migrate: existing models have no storage files and behave as before. Rollback is reverting the change; no
data or platform table changes. Operators adopting an existing database run `karu db verify` before starting the runtime.

## Open Questions

None that change specs or tasks. ADR-0042 must be accepted before apply starts.
