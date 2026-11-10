# Design: add-children-and-value-objects

## Context

See proposal.md for the motivation and the delta specs for behaviour. Current anchors:

- `schemas/app.schema.json`: an entity is `{ fields, renamedFrom, readonlyWhen, rules }`. The `field` definition is
  shared by entity fields and command inputs and allows `type` or `ref`. There is no top-level `valueObjects`.
- `EntityDef` builds `Fields = [id, deletedAt, ...declared]` and `Columns` from `HasColumn`. `FieldDef.IsPlatform`
  is true for `id` and `deletedAt`, and most consumers already skip platform fields (UI, JSON, field rules).
  `FieldType` is `Id, String, Int, Decimal, Bool, Date, DateTime, Enum, Ref`. Several projects switch on it
  exhaustively (value converters and type mappers of both dialects, `RecordJson`, `Karu.Data` `FieldRules`,
  `SchemaMap`, `EffectiveUi`, `FilterOps`, `Karu.Model` `QueryRules`/`FieldRules`/`CommandRules`, `AlterDiff`,
  `Conversions`), and `TreatWarningsAsErrors` is on.
- `ModelSnapshot` (format 2) records one `SnapshotColumn` per `EntityDef.Columns` entry, keyed by field name, with
  the referenced table for references. `AlterDiff`/`ScriptWriter` add, drop, rename and convert columns, and emit
  `karu_review` placeholders (add-alter-migrations). New tables are created in reference order.
- `SavePipeline` has four write cores (Create, Update, Delete, Run) inside a caller-owned `SaveScope`: validation,
  references, the proposed record, stored calculations, rules, the write, approval hooks, then events. `Delete`
  already refuses while any live record references the target (`QueryResolver.ReferencedBy` over every entity's
  reference fields). `RecordReader` maps rows keyed by path (`brand.name`) to records. `RecordActions` computes
  `_actions`.
- Query paths resolve segment by segment through references (`QueryResolver`, `Karu.Model` `QueryRules`), and query
  rows are keyed by the whole path.
- `EffectiveUi` builds List/Create/Detail pages for every entity. Form fields come from `Map`. The renderer's
  `form-fields.ts` builds a flat `FormGroup` keyed by field name.
- The sample has one feature, catalogue, with three migration scripts per dialect. Many test projects read it
  (PilotModelTests, SampleUiTests, SampleMigrationTests, CLI tests, migration goldens, web smoke).

## Goals / Non-Goals

Goals: value objects and one level of child collections that behave the same on SQLite and PostgreSQL; root and
children always change in one transaction; storage stays plain columns, so existing alter-migration, query, filter
and SQL code is reused; existing snapshots, scripts and JSON of entities without these keywords stay byte-identical;
YAML holds no logic.

Non-goals: `requiredWhen` and field-level `readonlyWhen` (3.8); grandchildren; child reordering or a position field;
child endpoints; children in root extension inputs; restore of soft-deleted records; orders and returns features;
value objects holding references, value objects or computed parts; a JSON-column or side-table storage option; new
packages.

## Decisions

### D1. Settled with the user

The planning clarify settled four choices:

1. The sample is a new feature `customers`: Customer (aggregate, `billing: Address`, status Active/Blocked) with
   `addresses: { entity: CustomerAddress, readonlyWhen: { status: Blocked } }`, where CustomerAddress has
   `address: Address`. Rejected: Product.dimensions plus a Bundle aggregate in catalogue, which change Product's JSON
   and many tests.
2. Extensions see value fields as nested objects, and a child's contracts see the child. A root's contracts do not
   see its children yet. Rejected for now: carrying collections in the root's wire, untyped and typed records,
   which would add an SDK/generator slice.
3. Children are read and written only through the root. Child entities get no `/api/data`, list, lookup or
   command routes, and no pages. Rejected: their own endpoints as well.
4. A PUT without a collection key keeps the children. Only an explicit array replaces them. Rejected: treating an
   absent key as empty, which would let a client that does not know the collection delete every child.

Decided here (low stakes): nesting is one level; a child belongs to exactly one collection of one root in the same
feature; children are ordered by id; a child entity may have `rules` and computed fields but no `readonlyWhen` of its
own; value objects may be used across features (`Customers.Address`).

### D2. Schema (`schemas/app.schema.json`, this change's keywords only)

- Top level `valueObjects`: `additionalProperties` → `{ fields (required, minProperties 1, additionalProperties →
  #/definitions/valueObjectField) }`. `valueObjectField` is a new definition: `type` (the scalar enum), `required`,
  `min`, `max`, `values`, `precision`, `scale`, `default`, `renamedFrom`, with `additionalProperties: false`. So
  `ref`, `value`, `computed`, `stored` and `unique` are schema errors listing the allowed keys. VO names are
  PascalCase keys checked by the existing KARU305 casing rule.
- Entity: `aggregate` (boolean) and `children` (`additionalProperties` of `"type": ["string", "object"]`: a string
  matching the element-name pattern, or an object `{ entity (required, pattern), readonlyWhen ($ref condition) }`
  with `additionalProperties: false`). There is no oneOf, per the karu.md schema convention, and a test covers both
  error messages.
- Field: `value` (string, element-name pattern, optionally qualified). "Exactly one of `type`, `ref`, `value`" is
  the existing KARU308 rule, widened. The field definition is shared with command inputs, so a rule rejects `value`
  there (KARU316).
- `SchemaKeywordTests` keeps the same file set. No unknown-key fixture uses these words today (grepped `aggregate`,
  `children`, `valueObjects` under `tests/` and `web/e2e`).

### D3. Metamodel

- `ValueObjectDef(string Feature, string Name, IReadOnlyList<FieldDef> Fields)` with `QualifiedName`. It is in
  `FeatureDef.ValueObjects` and `AppModel.ValueObjects` / `FindValueObject`. Part `FieldDef`s carry
  `column = snake(part)` only as a template.
- `FieldType.Value` (new member). `FieldDef` gains `ValueObject` (qualified name) and `Parts`: per part a scalar
  `FieldDef` named as the part, with `Column = <field column>_<part column>` (`billing_line1`), labels from the
  part, and `Required` = field required AND part required. A value field has `HasColumn == false`.
  `EntityDef.Columns` replaces it in place with its parts. `FieldDef.StorageName(part)` returns the snapshot/path
  name `billing.line1`.
- `EntityDef` gains `IsAggregate`, `Children` (`ChildCollectionDef(Name, Entity (qualified), Label (key
  <feature>.<Entity>.<collection>), ConditionDef? ReadonlyWhen)`), `Owner` (`OwnerDef(Root, Collection)` or null)
  and `IsChild`. A child's owner field is a platform `FieldDef` named after the root in camel case (`customer`,
  type Ref to the root, required, read-only, column `customer_id`). It sits after `deletedAt`
  (`Fields = [id, deletedAt, customer, ...declared]`), and `IsPlatform` is true for it. Every consumer that
  already skips `id`/`deletedAt` (UI, JSON, field rules, extension records) therefore skips it, while storage
  treats it as a reference column. `EntityDef.OwnerField` exposes it.
- Group 1 adds `FieldType.Value` with an explicit arm in every exhaustive switch (the files listed in Context).
  Converters, type mappers and DDL throw `NotSupportedException("value fields are stored as their parts")`, because
  only parts reach storage. The JSON, rules, UI and extension sites get a throwing arm that their owning groups (4,
  8, 9) replace. The metamodel stays free of UI and infrastructure types.

### D4. Diagnostics (all constants added by group 1, rules by group 2)

| Code | Name | When (message pinned) |
| --- | --- | --- |
| KARU308 | TypeOrRef (widened) | `field '<f>' needs exactly one of type, ref or value` |
| KARU315 | ValueObjectUnresolved | `value object '<Name>' is not declared in <feature>; did you mean '<X>'?` |
| KARU316 | ValueFieldMisuse | `'<f>' is a value field; command inputs take scalar fields only` / `... events take scalar fields only` / `... cannot be set by sets` / `... cannot be unique` / `a value field is selected by its parts, such as '<f>.<first part>'` |
| KARU317 | ChildCollectionInvalid | `'<Entity>' declares children and needs aggregate: true` / `child '<C>' must be an entity of feature <feature>` / `child entity '<C>' cannot own children` / `'<C>' is already the child of <Root>.<collection>` / `'<C>' declares field '<owner>', which is its owner field` |
| KARU318 | ChildEntityMisuse | `'<C>' is a child of <Root>; child entities are reached through their root '<Root>'`, used at reference targets, query `from`, command and approval `on`, permission entries, state machines and child `readonlyWhen` |
| KARU410 | UiChildEntity | `'<C>' is a child of <Root> and has no pages; show its collection on <Root>'s pages` |

KARU505 (duplicate element names) also covers value-object names against entities, queries and commands.
KARU504 (storage collision) covers a flattened column that clashes with another column (`billing.city` vs
`billingCity`). Path errors inside value fields reuse KARU320 (unresolved segment, with "did you mean"). Group 1
re-checks `Codes.cs` for free numbers before adding the constants.

### D5. Record JSON, validation and the write order

- **Value field JSON:** `{ "<part>": <part JSON>, ... }` in declaration order, or `null` when the field is
  optional and every part column is NULL. An optional value field given as an object whose parts are all null is
  stored as all NULL and reads back as `null` (stated limit). Validation runs per part with the existing
  `FieldRules`. Errors are `billing.city`. A non-object is `type` (`<Label> must be an object of <ValueObject>
  fields.`), and an unknown part key is `unknownField` (`<ValueObject> has no field '<key>'.`).
- **Collections in JSON:** for a root's read-one, POST response and PUT response, each collection is an array of
  child records (record JSON without the owner), ordered by id. List rows, query rows and lookups never carry
  collections. Records of a root carry `_readOnly: [<collection>...]` only when at least one collection's
  `readonlyWhen` is true. It is computed by `RecordActions` next to `_actions` and appears wherever a single record
  carries `_actions` (read-one, create, update and command responses), not on list rows.
- **Collection input:** a non-array is `type` at the collection (`<Label> must be a list of records.`). On
  create, an item `id` is `readOnly` at `<c>[n].id`. On update, an `id` that is not a live child of this root is
  `notFound` (`<Child label> <id> is not one of this <root label>'s <collection label>.`). An id listed twice is
  `duplicateChild` at the second item (`<Child label> <id> is listed twice.`). Item errors carry
  `<c>[n].<field>[.<part>]`. A rule error without a field is `<c>[n]`.
- **Pipeline:** `SavePipeline.Create`/`Update` of a root validate the root body and every item (field rules,
  references, unknown keys, ids) and collect every error: root field errors first, then collections in
  declaration order, items in order, fields in field order. Only with no field errors do stored calculations and
  rules run, for the root and then each child in order (a child's contracts get the child record). The write
  order is: root insert/update; soft-delete of omitted children; updates; inserts in array order, each with the
  owner id. Then the root's approval hooks and events, unchanged. A unique violation in a child becomes `unique`
  at the child path, and the core returns as today, so the owner rolls back. Children have no approval hooks or
  events. A PUT without the collection key performs no child work. Root `readonlyWhen` (entity level) still
  refuses the whole update first.
- **Collection `readonlyWhen`:** evaluated with the existing `Matches` on the stored root, before the write. When
  it is true and the submitted array differs from the stored live children, the update is 409 `notAvailable` at
  the collection: `<Collection label> of <root label> <display> cannot be changed now.` "Differs" means a
  different id set, a new item, or a different normalised value of any writable field. A Create is not affected
  (no stored root).
- **Delete cascade:** after the existing availability, referenced and handler checks, the core soft-deletes the
  root and then `UPDATE <child table> SET deleted_at = @same WHERE <owner> = @id AND deleted_at IS NULL` for each
  collection, in the same scope. The referenced check is unchanged: references from live children count like any
  live record (children cannot be referenced, D3/KARU318).
- **Child routes:** `ApiEndpoints` `Find` returns a child entity, but every data, list, lookup and command route
  answers 404 for it with `<feature>/<Child> is read through <feature>/<Root>.` in the existing error shape.

### D6. Storage reads and writes

- `QueryResolver.ById` and list queries select each part column with alias `billing.line1`, the existing
  path-key convention. `RecordReader` groups the keys back into a nested `ValueRecord` (an ordered dictionary)
  under `billing`, or null when all parts are NULL. `RecordJson` writes it.
- Writes: the pipeline expands a value field into its part values keyed by part `FieldDef` before calling
  `IWriteBuilder`. The builders see only scalar columns, as today, so both dialect write builders and value
  converters are unchanged apart from D3's throwing arms.
- Children: new `src/Karu.Data/Query/ChildQueries.cs` (live children of one owner, ordered by id; owner check of a
  child id) and `src/Karu.Data/Records/AggregateWriter.cs` (diff, cascade) used by the pipeline cores.
  `RecordService.Get` adds the collections.

### D7. Snapshot and migrations

- The snapshot keeps format 2. Part columns are `SnapshotColumn`s named `billing.line1` (from
  `FieldDef.StorageName`). An owner column is a `ref` column named after the owner field with `"owner": true`
  written only on owner columns (`SnapshotColumn.Owner`, read with `TryGetProperty`). Every existing snapshot is
  therefore byte-identical, and old snapshots parse unchanged.
- `AlterDiff`: added, dropped and converted parts are ordinary column changes. A value field's `renamedFrom` maps
  each `old.part` to `new.part`. A part's `renamedFrom` (declared on the VO) maps `field.oldPart` to
  `field.newPart` in every table using the VO. Review placeholders name `<Entity>.<field>.<part>`. A snapshot table
  without an owner column whose model entity now has one is refused (`<C>: an existing entity cannot become a
  child`). So is a snapshot owner column that the model no longer has, or whose target table changed (`<C>: a child
  entity cannot leave or change its collection`).
- DDL: the owner column uses the existing reference-column path (NOT NULL, FK `<table>_<column>_fkey`, index
  `ix_<table>_<column>`). New child tables sort after their root through the existing reference ordering. PostgreSQL
  FK name lengths are checked by the existing 63-byte rule.
- Goldens in `tests/Karu.Data.Sqlite.Tests/golden` and `tests/Karu.Data.PostgreSql.Tests/golden` gain
  create/alter scripts for a code-built Customer/CustomerAddress model. Existing goldens stay unchanged.

### D8. Queries, filters and views

`QueryResolver` and `Karu.Model` `QueryRules` accept a value field segment only when exactly one part segment
follows. The path resolves to the part `FieldDef` (column `billing_city`, alias `billing.city`), also after
references (`customer.billing.city`). A path that ends at a value field is KARU316. `FilterOps.For(part)` gives the
ops. User filters (`f=billing.city:eq:Berlin`) and views go through the existing allow-list. NULL ordering and
collation follow the existing per-dialect rules, so "same results on every provider" adds parity tests only.
Lookups and display text never use parts. `from: <child>` is KARU318.

### D9. Extensions

- Wire record: a value field is a nested JSON object of parts (part formats as today) or null. Child records
  passed to child contracts omit the owner. Root records have no collections (D1.2).
- SDK: `FieldKind.Value` in `Schemas`; `EntityRecord.GetValueObject(name)` returns a read-only `ValueRecord` with
  the same typed reads and the same unknown-name message ("did you mean", list) naming the value object.
  `SchemaMap` maps parts. Handler changes and subscriber writes to a value field are whole nested objects,
  validated by the D5 rules.
- Generator: one `public sealed record <ValueObject>Value(...)` per used value object in the feature's generated
  namespace, and typed properties of that type (nullable unless required). `ExtensionTestHost` accepts nested
  dictionaries for value fields. Compiler consumer tests keep `UseSharedCompilation=false`.

### D10. UI metadata defaults

- `UiField` gains `Fields` (parts as form fields) for `type: "value"`. Part labels use key
  `<voFeature>.<ValueObject>.<part>` and text `Naming.LabelText(part)`. A value field is a form/detail field like
  any other: it can be named in declared sections, and new value fields land in the final untitled section.
- Default list columns skip value fields (`Map` with `column: true` is not called for them). Declared grids may use
  part paths, with labels by the existing path-label rule (`customers.Customer.billing.city`, `Billing city`).
  User filters on parts carry `ops` from `FilterOps.For(part)`.
- `UiPage.Children` (`UiChildCollection(Name, Label, Entity "<feature>/<Child>", Fields)`) appears on root detail
  pages (computed and declared) and on the root create page. It lists collections in declaration order and child
  form fields with computed fields `readOnly: true`. Child entities get no pages and no default navigation items
  (KARU410 forbids declaring them in UI files). `karu ui` needs no code change.

### D11. Renderer

- Types (group 10 owns them; group 11 consumes): `FieldType` adds `'value'`, `FieldMeta.fields?`,
  `PageMeta.children?: ChildCollectionMeta[]` and `RecordBase._readOnly?: string[]`.
- `form-fields.ts`: a value field is a nested `FormGroup` rendered as a `<fieldset>` with a `<legend>`. The payload
  is a nested object, or `null` when optional and every part is empty. `applyServerErrors` resolves dotted and
  indexed paths (`billing.city`, `addresses[1].address.city`) to nested controls.
- New `templates/child-grid.ts` (`ChildGrid`): a `FormArray` of child `FormGroup`s. It shows a table from `md` and
  cards below, an `Add` button that appends an empty row, a per-row `Remove`, and hidden `id` controls for kept
  rows. It is read-only when `_readOnly` lists it or the record is read-only (`isReadOnlyRecord`). Detail and form
  templates render one grid per collection after the sections and add the collections to POST/PUT bodies. A
  read-only collection is left out of the PUT, which keeps it (D1.4). A 409 at a collection shows above that grid.
- Classes come only from the existing tokens. Test ids: `value-<field>`, `field-<field>.<part>`,
  `child-grid-<collection>`, `child-row` (table) / `child-card` (phone), `child-add-<collection>`, `child-remove`,
  `child-errors-<collection>`.

### D12. Sample

`samples/backoffice/app.yaml` lists `features: [catalogue, customers]`. New
`samples/backoffice/features/customers/customers.app.yaml` (no UI file):

```yaml
valueObjects:
  Address:
    fields:
      line1:      { type: string, required: true, max: 120 }
      line2:      { type: string, max: 120 }
      city:       { type: string, required: true, max: 80 }
      postalCode: { type: string, required: true, max: 20 }
      country:    { type: string, required: true, min: 2, max: 2 }

entities:
  Customer:
    aggregate: true
    fields:
      number:      { type: string, required: true, unique: true, max: 20 }
      name:        { type: string, required: true, max: 200 }
      email:       { type: string, required: true, unique: true, max: 200 }
      segment:     { type: enum, values: [Consumer, Business], default: Consumer }
      billing:     { value: Address, required: true }
      status:      { type: enum, required: true, values: [Active, Blocked], default: Active }
      blockReason: { type: string, max: 200 }
    children:
      addresses: { entity: CustomerAddress, readonlyWhen: { status: Blocked } }

  CustomerAddress:
    fields:
      label:     { type: string, required: true, max: 40 }
      address:   { value: Address, required: true }
      preferred: { type: bool }

stateMachines:
  Customer.status:
    Active:  [Blocked]
    Blocked: [Active]

commands:
  BlockCustomer:
    on: Customer
    transition: { from: Active, to: Blocked }
    input: { reason: { type: string, required: true, max: 200 } }
    sets:  { blockReason: $input.reason }
  UnblockCustomer:
    on: Customer
    transition: { from: Blocked, to: Active }

permissions:
  Customer:        { read: [Sales, Support, Manager], create: [Sales, Support, Manager], update: [Sales, Support, Manager], delete: [Admin] }
  BlockCustomer:   [Manager]
  UnblockCustomer: [Manager]
```

`preferred` avoids the SQL keyword `default` that the pilot draft uses. Migrations: `karu migrations add
samples/backoffice add_customers` writes `0004_add_customers.sql` for both dialects (two new tables, no alter) and
the snapshot. Existing scripts are untouched, so the dev database only needs `karu migrate`. Warehouse and Finance
cannot read customers, so their metadata and every warehouse scenario stay as they are. Manager metadata gains a
`Customers` group between Catalogue and Approvals.

### D13. Waves and file ownership

Thirteen groups, listed in tasks.md. Wave 1: schema/metamodel (1) and, against mocks, the renderer's
value-object fields (10). Wave 2: rules (2), migrations (3), value storage (4), UI metadata (9) and child grids (11).
Wave 3: aggregates (5), queries (7) and extensions (8). Wave 4: readonly and cascade (6). Wave 5: the sample (12).
Wave 6: integration (13). Parallel groups own disjoint files. `ApiEndpoints.cs` belongs to group 5. `QueryResolver.cs` is edited by
group 4 (part selection in `ById` and list queries) and then by group 7 (paths), in different waves; group 5 uses its
own `ChildQueries.cs`.

## Risks / Trade-offs

- [Wide tables from flattened value objects] → the decided storage (Q3); queries and migrations stay plain SQL.
- [An optional value object with all parts empty reads as null] → stated in D5; a "present but empty" value object
  is not representable.
- [PUT replaces a collection and can soft-delete children a client did not mean to drop] → the absent key keeps
  children (D1.4); the renderer always sends the whole grid.
- [N+1 child writes on large collections] → small collections expected; batching is a later optimisation with
  the same contract.
- [`FieldType.Value` breaks exhaustive switches] → group 1 adds explicit arms everywhere in one commit, so
  every project still compiles.
- [Root rules cannot see children] → D1.2; `HasAtLeastOneLine`-style rules wait for the follow-up change.
- [Sample second feature breaks sample-based assertions] → group 12 owns them and greps every main spec scenario
  that counts features, groups or pages.
- [Owner column marker in the snapshot] → written only on owner columns, so format 2 snapshots stay readable and
  byte-identical.

## Migration Plan

1. Existing databases: no change until a model uses the keywords. The sample's dev database gets
   `0004_add_customers.sql` through `karu migrate`; it only creates tables.
2. Models that add value fields or collections to existing entities follow the add-alter-migrations flow:
   `karu migrations add`, review placeholders where a required part meets existing rows, then `karu migrate`.
3. Making an existing entity a child is refused. Recreate the development database, or keep the entity
   standalone.
4. Rollback: back up first. Before 0004 is applied, redeploying the previous binaries is enough. After it, restore
   the backup or recreate the development database, since the previous build's migration check does not know the
   script.

## Open Questions

None that change the specs or groups. Deferred: children in root extension inputs, child ordering, restore.
