# Design: add-conditions-audit-row-filter

## Context

See proposal.md for the why. What exists today:

- Conditions: `ConditionDef` (Karu.Metamodel) is built at load from the ADR-0002 YAML forms and checked by
  `CommandRules.CheckCondition` (KARU320–323, KARU907). The server evaluates conditions only in SQL:
  `QueryResolver.Matching` + `SavePipeline.Matches` back entity `readonlyWhen`, `availableWhen`, collection
  `readonlyWhen` and approval step `when`. There is no in-memory or browser evaluator. `ViewWhere` (Karu.Ui) renders a
  condition in the explicit JSON form for metadata.
- `_readOnly` on record JSON lists read-only collections (`RecordActions.ReadOnlyCollections`, `ApiEndpoints`).
  `PUT` replaces every declared field; a field left out becomes null.
- `SavePipeline` has four cores (create, update, delete, run) inside a caller-owned `SaveScope`; `AuditWrite` there
  writes only the approval-scoped `karu_approval_audit` for trusted completions. Platform tables come from the
  runtime-owned platform migration sequence (`0001_approvals.sql` per provider, embedded, journal
  `karu_platform_migrations`). `karu_user` rows are created only by sign-in; `karu_entity_type` holds every entity.
- `QueryResolver` builds every compiled read: `Live(entity, rest)` puts `t0.deleted_at IS NULL` first. Read methods of
  `RecordService` take no `Caller`; the endpoints check permissions and pass the caller only to writes and
  `RecordActions`. Related lists (reverse references on the detail page) do not exist.
- Contract kinds (metamodel and SDK enums): calculation, rule, commandHandler, eventHandler, approverResolver. Several
  mappings use two-way ternaries on the kind (SchemaMap, ContractMatcher, MatchProblem, KindName).
- The renderer has no unit-test runner; Playwright runs mocked and real-runtime specs, and can import plain
  TypeScript modules without a page.

## Goals / Non-Goals

**Goals:** one condition semantics in C#, TypeScript and SQL backed by one case file; server enforcement of the two
field keywords on every write path; an always-on audit trail whose values can later be erased in place; a row filter
that no compiled read of the entity can skip and that fails closed.

**Non-Goals:** the purge operation itself, audit reading (API or UI), `audit:` keywords, conditions on child-entity
fields, row filters on child or joined entities, related lists, developer `.sql` queries (pilot Q7, Phase 4).

## Decisions

### D1. Choices made for this change (please review)

The clarify round timed out, so the recommended option was taken for each question. Revisit any of them before
apply:

1. **Audit values:** each change row holds field name, old and new value (API JSON text) in `karu_audit_change`,
   separate from `karu_audit_entry`. Rejected: names only (no before/after history); a `personal: true` keyword now
   (a keyword ahead of the purge design).
2. **Related lists:** filter every read path that exists and pin in the row-filters spec that a future related list
   uses the same filtered resolver. Rejected: building reverse-reference lists here (endpoint, metadata, renderer).
3. **Audit reading:** no API or UI in this change; tests read the tables. Rejected: `GET /api/audit/...`, a History
   section.
4. **Sample:** `Customer.taxNumber requiredWhen { segment: Business }` (pilot example, migration 0005),
   `Product.price readonlyWhen { status: Active }`, `ProductsForRole` hides Draft products from callers without
   Manager. Rejected: `blockReason requiredWhen { status: Blocked }` (no migration, but `BlockCustomer` already
   requires the reason, so the keyword would never fire in the UI).

Decided here without asking (low stakes, all reversible before apply):

5. The row-filter contract declares `entity:` (as in the pilot model), not `input:`: it receives no record.
6. A read-only-now field left out of a PUT keeps its stored value (like state fields today), so the renderer can omit
   it; a different value is 409 `notAvailable` at the field, matching the collection form.
7. `requiredWhen` paths are the entity's own fields and value parts only, so the browser can evaluate them on the form;
   field `readonlyWhen` may use reference paths, because the server evaluates it in SQL on the stored record.
8. Integrity checks are not filtered (references, uniqueness, referenced-by, availability, approvals, subscribers), so
   a hidden record still blocks a delete and still counts as an existing reference.
9. The audit writer never creates `karu_user` rows (sign-in stays the only provisioning): a caller without a persisted
   user is recorded as `Unidentified`.
10. Audit is enabled wherever the runtime platform context (`ApprovalRuntimeContext`) is given to the services, which
    the runtime always does; standalone services in tests keep today's behaviour and need no platform tables.

### D2. Schema (`schemas/app.schema.json`, this change's keywords only)

- `definitions.field`: `requiredWhen` and `readonlyWhen`, each `{ "$ref": "#/definitions/condition" }`, with
  descriptions. The definition is shared by command inputs; rules refuse them there (D4).
- The entity object: `rowFilter`: `{ "type": "string", "pattern": "^[A-Z][A-Za-z0-9]*$" }` ("The rowFilter contract
  of this feature that narrows which records a caller sees.").
- `definitions.contract`: `kind` enum gains `rowFilter`; new property `entity` (same qualified-name pattern as
  `input`, "Row filters only: the entity whose reads the contract narrows."). Update the description strings.
- No `ui.schema.json` change. `SchemaCheck` needs no new branch scoring (conditions are already scored).
- `ContractSchemaTests` "Unknown kind" pins the enum list and changes with it.

### D3. Metamodel

- `FieldDef.RequiredWhen` and `FieldDef.ReadonlyWhen` (`ConditionDef?`, init-only, null when absent). The builder
  resolves them in the same post-pass as entity `readonlyWhen` (MetamodelBuilder ~line 182), because reference paths
  need every entity.
- `EntityDef.RowFilter` (`string?`, the qualified contract name, e.g. `Catalogue.ProductsForRole`).
- `ContractKind.RowFilter` in Karu.Metamodel. `ContractDef` takes the YAML `entity` in `Input` (qualified) and has no
  output or event; `HasInput` becomes false for row filters (they receive no record) and a new `FilteredEntity`
  returns `Input` for row filters and null otherwise. Group 1 adds explicit throwing arms
  (`NotSupportedException("rowFilter: add-conditions-audit-row-filter group 5")`) to every switch or ternary on the
  metamodel kind outside Karu.Model (SchemaMap, ContractMatcher, MatchProblem, ApprovalEngine if it switches), so
  nothing silently maps the new member; group 5 replaces them.
- Group 2 adds two pure files to Karu.Metamodel:
  - `ConditionEvaluator.Holds(ConditionDef, Func<string, object?> valueOf)`: Kleene three-valued logic as in SQL.
    A comparison with an empty value is unknown; `not` of unknown is unknown; `all`/`any` follow SQL; the final
    unknown is false. `isNull` is true/false, never unknown. Values are the metamodel's typed values (string for
    string and enum, long for int/ref/id, decimal, bool, DateOnly, DateTime UTC). Strings compare by Unicode code
    point (UTF-8 byte order = SQLite BINARY = PostgreSQL `COLLATE "C"`); `contains`/`startsWith` fold ASCII A–Z only
    and treat `%`, `_` and `\` literally; decimals compare numerically; datetimes as instants.
  - `ConditionJson`: parses the explicit JSON form (`{ field, op, value }`, `{ all }`, `{ any }`, `{ not }`; no
    shorthand) into a `ConditionDef` given `Func<string, FieldDef?>` for path typing; values in API JSON form (decimal
    as string or number, date `yyyy-MM-dd`, datetime ISO with `Z`); returns errors instead of throwing.
- The shared case file `tests/shared/condition-cases.json`: a fixture field list (`name` string, `qty` int,
  `price` decimal, `active` bool, `day` date, `at` datetime, `status` enum, `brand` ref) and ~40 cases
  `{ name, record, condition, expected }` covering every operator, empty values under `ne`/`not`/`all`/`any`, ASCII
  folding (`ÄBC` vs `äbc` does not fold), literal wildcards, `in` lists and code-point order (`Z` < `a` < `é`).

### D4. Diagnostics (constants by group 1, rules by group 4)

Free numbers checked in `Codes.cs`: 319, 324, 909.

| Code | Constant | Message |
| --- | --- | --- |
| KARU319 | `FieldConditionMisuse` | `requiredWhen applies to entity fields only; 'reason' is an input of command BlockCustomer.` / `'taxNumber' is already required; remove required or requiredWhen.` / `'status' is a state field and changes only through commands; it cannot declare readonlyWhen.` / `'premium' is computed and cannot declare requiredWhen.` / `CustomerAddress is a child entity; its fields cannot declare requiredWhen yet.` (keyword named as written) |
| KARU324 | `RequiredWhenPath` | `requiredWhen may use only Product's own fields; 'brand.name' goes through the reference 'brand'.` |
| KARU909 | `RowFilterTarget` | `rowFilter must name a rowFilter contract for Product in this feature; 'PremiumNeedsWarranty' is a rule.` / `... 'X' names no contract (did you mean 'Y'?).` / `... 'X' filters Brand.` / `CustomerAddress is a child entity; its rows are reached through Customer and cannot have a rowFilter.` |
| KARU901 | (existing) | `A row filter declares entity only; remove 'input'.` / `A row filter needs entity.` / `A row filter's entity is an entity of its own feature.` |
| KARU908 | (existing warning) | `Row filter ProductsForRole is not named by any entity's rowFilter.` |

Paths, types and params of both field conditions reuse `CommandRules.CheckCondition` (KARU320–323, KARU907); the
KARU324 check runs first for `requiredWhen` so errors do not cascade.

### D5. requiredWhen on the server (group 8)

- `SavePipeline.NeedsProposed` is also true when the entity has a `requiredWhen` field, so every write builds the
  proposed record (`ProposedForCreate/Update/Command`), which already merges defaults, stored state fields and stored
  calculations. Update also merges the kept read-only fields (D6).
- After `StoredCalculations` and before `CheckRules`, evaluate each `requiredWhen` with `ConditionEvaluator` on the
  proposed record (value parts read from the nested value). A field that is empty (null; blank strings are already
  null after validation; a value field with no value) while the condition holds yields
  `FieldError(field, "required", "<Label> is required.")`; all such errors return in field order and stop the write.
- After a handler's changes (step 4c) the check runs again before the rules rerun, for custom, explicit kind and
  platform-run (completion) commands alike.
- The fast path of entities without the keyword is unchanged.

### D6. Field readonlyWhen on update (group 8)

- Order in `Update`: live → entity availability (as today) → field read-only check → field validation result.
- For each field with `ReadonlyWhen`, in field order, `Matches(stored record, condition)` (one SQL query each). Those
  that hold form the kept set K.
- A field in K that is present in the body and differs from the stored value (compared in storage form; value fields
  part by part; an invalid value counts as different) → `WriteOutcome.Failed(NotAvailable, [FieldError(field,
  "notAvailable", "<Field label> of <Entity label> <display> cannot be changed now.")])` for the first such field.
- `FieldRules.Validate` gains an optional `keep` set: kept fields are skipped (no `required`, not in values), and the
  UPDATE statement leaves their columns alone.
- Create, delete, custom commands, `sets` and handler changes are not affected.
- `RecordActions.ReadOnlyNames(entity, id)`: the K fields in field order, then the read-only collections;
  `ReadOnlyCollections` stays for its callers. `ApiEndpoints.RecordWithActions` switches to `ReadOnlyNames` (that
  line only, group 8).

### D7. Row filter SDK and wire format (group 5)

- SDK (`Karu.Extensions.Sdk`): `ContractKind.RowFilter`; `IRowFilter { Condition? Filter(RowFilterContext context); }`;
  `abstract class RowFilter : IRowFilter`; `sealed record RowFilterContext(string Entity, string? User,
  IReadOnlySet<string> Roles)` with `HasRole(string)`; `abstract record Condition` with factories `Eq, Ne, Lt, Le,
  Gt, Ge, In, Contains, StartsWith, IsNull, All, Any, Not`, values string, int, long, decimal, bool, DateOnly, DateTime
  (UTC), and `ToJson()` in the explicit form of D3 (decimals as invariant strings, dates `yyyy-MM-dd`, datetimes ISO
  `Z`).
- Wire: input `{ "contract": "<Q>", "kind": "rowFilter", "entity": "Catalogue.Product", "user": "sales.dev" | null,
  "roles": ["Sales"] }` (shape aligned with the existing `WireFormat` envelope); output
  `InvocationResult.ForRowFilter(contract, JsonElement? condition)` with `Condition` (null = no restriction). An
  exception becomes the usual `Failure`.
- Explicit arms for the new kind: `InProcessInvoker`, `BoundContract`, `ContractMatcher` (base class `RowFilter`,
  interface `IRowFilter`; the existing missing/duplicate/wrong-kind diagnostics), `MatchProblem`, `SchemaMap`
  (`SdkKind.RowFilter`, no input schema), `Invocation.KindName` (`"rowFilter"`), `ExtensionTestHost`.
- Generator: `<Name>RowFilter` abstract base in the feature namespace (suffix map in `Resolution.cs`), deriving from
  `RowFilter`; typed field-name constants come from the existing entity views (`Product.Fields.Status`).
- Test host: `RowFilterOutcome Filter(string contract, string? user, params string[] roles)` with `Condition`
  (`JsonNode?`, explicit form) and `IsUnrestricted`.

### D8. Row filter in the query engine (group 9)

- `Karu.Data/RowFilters/RowFilterSource`: `ConditionDef? For(EntityDef entity, Caller caller)`. Null without
  invocation when `entity.RowFilter` is null. Otherwise it invokes the contract with the caller's name (null for none)
  and roles (empty for `Caller.Unrestricted`), parses the result with `ConditionJson` and validates it against the
  metamodel: every path resolves (reference chains and value parts allowed; `deletedAt` and computed-not-stored fields
  refused), the operator fits the type (string: every operator; int, decimal, date, datetime: `eq ne lt le gt ge in
  isNull`; enum: `eq ne in isNull` with declared values; bool: `eq ne isNull`; ref and id: `eq ne in isNull` with
  integer ids), and values convert to the field's type. Any problem, a failure outcome or a
  missing invoker throws `ExtensionFailedException(contract, ...)`, which every endpoint already maps to 500
  `extensionFailed`. No caching across calls.
- `QueryResolver`: `ListQuery`, `NamedQuery`, `Lookup` and `ById` gain an optional `ConditionDef? rowFilter = null`
  (AppModel overloads; `Lookup` gains one so reference paths can join). The WHERE becomes
  `RAll([live, <rest>, <rowFilter>])`, leaving out absent parts, so the live condition stays first and the filter is
  last at the top level. `Matching`, `Exists`, `ReferencedBy` and `ChildQueries` take no filter. With a null filter
  the resolved query, and so the SQL, is unchanged (existing goldens stay byte-identical).

### D9. Row filter wiring (group 10)

- `RecordService` builds a `RowFilterSource` from its model and invoker. `List`, `Get`, `Query` (named queries and
  `/api/list`) and `Lookup` gain overloads with `Caller caller` that pass `For(entity, caller)` to the resolver; the
  overloads without a caller stay for platform code and tests and are documented as unfiltered.
- `ApiEndpoints`: every read endpoint passes the caller (`/api/data` list and by id, `/api/list`, `/api/query`,
  `/api/lookup`). Permission checks stay first, so 403 precedes 404.
- Writes: `RecordService.Update`/`Delete` and `CommandService.Run`, inside their transaction and before the core, run
  `ById(..., rowFilter)` as a count; zero rows returns the same NotFound result as a missing record. Create is not
  checked, and the read-back of create and update stays unfiltered (the caller just wrote the record).
- Not filtered: approval services and completions, subscriber writes, `RecordActions`, reference display joins.

### D10. Audit tables (group 3)

Platform migration `0002_audit.sql` per provider (embedded by the existing `migrations/<dialect>/*.sql` globs; each
provider's `Scripts` list gains version 2). SQLite:

```sql
CREATE TABLE karu_audit_entry (
 id INTEGER PRIMARY KEY AUTOINCREMENT, entity_type_id INTEGER NOT NULL REFERENCES karu_entity_type(id),
 record_id INTEGER NOT NULL, action TEXT NOT NULL CHECK(action IN ('Created','Updated','Deleted','Command')),
 command_name TEXT NULL, actor_kind TEXT NOT NULL CHECK(actor_kind IN ('User','System','Unidentified')),
 actor_id INTEGER NULL REFERENCES karu_user(id), cause_entry_id INTEGER NULL REFERENCES karu_audit_entry(id),
 model_commit TEXT NOT NULL, occurred_at TEXT NOT NULL,
 CHECK(action <> 'Command' OR command_name IS NOT NULL),
 CHECK(actor_kind <> 'User' OR actor_id IS NOT NULL), CHECK(actor_kind <> 'Unidentified' OR actor_id IS NULL)
);
CREATE INDEX ix_karu_audit_entry_record ON karu_audit_entry(entity_type_id,record_id,id);
CREATE INDEX ix_karu_audit_entry_actor ON karu_audit_entry(actor_id);
CREATE INDEX ix_karu_audit_entry_cause ON karu_audit_entry(cause_entry_id);
CREATE TABLE karu_audit_change (
 id INTEGER PRIMARY KEY AUTOINCREMENT, entry_id INTEGER NOT NULL REFERENCES karu_audit_entry(id),
 field_name TEXT NOT NULL COLLATE BINARY, old_value TEXT NULL, new_value TEXT NULL, erased_at TEXT NULL,
 CHECK(erased_at IS NULL OR (old_value IS NULL AND new_value IS NULL)), UNIQUE(entry_id,field_name)
);
```

PostgreSQL: `BIGINT GENERATED BY DEFAULT AS IDENTITY`, `BIGINT` keys, `TIMESTAMPTZ(3)` times, `TEXT COLLATE "C"` for
`field_name`, otherwise identical. `command_name` is a deliberate snapshot (qualified, e.g.
`Catalogue.DiscontinueProduct`, as in `karu_approval_audit`); entity types go through the registry.

`Karu.Data/Audit/AuditTrailWriter`: `long Append(DbConnection, DbTransaction, AuditEntry entry,
IReadOnlyList<AuditChange> changes)` and `IReadOnlyList<AuditRecord> ReadForRecord(DbConnection, DbTransaction?,
string entity, long recordId)` (tests now, a read API later). `AuditEntry(string Entity, long RecordId, string Action,
string? Command, string ActorKind, long? ActorId, long? CauseEntryId, string ModelCommit, DateTime OccurredAt)`,
`AuditChange(string Field, string? OldValue, string? NewValue)`. It checks the closed sets and pairings like
`ApprovalAuditWriter`, resolves the entity type id by qualified name (throws if missing), and inserts through the
neutral platform SQL (`PlatformTable.AuditEntry`, `PlatformTable.AuditChange` and their `PlatformColumn` members,
with explicit arms in `PlatformSchema` and both `PlatformSql` classes). No update or delete API: erasure is a later
change.

### D11. Audit in the write pipeline (group 11)

- `SavePipeline.Audit` (`AuditTrailWriter?`) is set by `ApprovalRuntimeContext.Scope` next to `ApprovalAudit`; null
  disables the trail (D1.10). `SaveScope` gains `CauseEntryId` (long?), carried into nested scopes.
- Per core, after the record and its children are written and before `ApprovalHooks.After` and the events:
  - Create: action `Created`, command = explicit `kind: create` command or null, changes = stored fields with a value.
  - Update: `Updated`; changes = fields whose storage value differs from the row read in the transaction before the
    write (one extra by-id read, only when audit is on).
  - Delete: `Deleted`, no changes; each cascaded child gets its own `Deleted` entry caused by the root's.
  - Run (custom command, also handler-only with nothing to write): `Command` with the command's qualified name;
    changes = transition field, `sets`, handler changes and stored calculations that differ.
  - Aggregate saves: each created, updated or soft-deleted child gets an entry (child entity type and id) caused by
    the root's entry; unchanged children get none.
- Recorded fields: declared stored fields (stored computed fields included; value fields per part as `billing.city`);
  never `id`, `deletedAt` or owner fields. Values: the API JSON text of `RecordJson` (`"Active"`, `"1299.00"`, `42`,
  `true`, `"2026-11-10"`; a reference as its id), SQL NULL for empty.
- Actor: a platform-run approval completion (a trusted scope carrying an approval request, including the subscriber
  writes inside it) → `System` with `InitiatingActor?.Id`; else a persisted `InitiatingActor` → `User` (subscriber
  writes of a user's request included, as the audit-trail spec's Actors requirement says; decided during apply);
  else `Unidentified`. Time: one UTC millisecond timestamp per entry from the pipeline clock; model commit:
  `scope.ModelCommit`.
- Events fire after the entry, and `FireEvents` passes the entry id as the nested scopes' cause, so subscriber writes
  point at it. Any audit exception propagates and the scope owner rolls back.
- The approval-scoped `AuditWrite` stays as it is.

### D12. UI metadata (group 6)

`UiField` gains `RequiredWhen` (`JsonObject?`, `ViewWhere.From`), set on create, form and detail fields of an entity
field with `requiredWhen` and serialized after `required`'s slot; absent otherwise, so all other metadata stays
byte-identical. Field `readonlyWhen` adds nothing to metadata. `karu ui` uses the same code.

### D13. Renderer (group 7)

- `web/src/app/core/conditions.ts`: pure (no Angular imports) `holds(condition: ViewWhere, valueOf: (path) => unknown,
  typeOf: (path) => FieldType)` with the semantics of D3 (three-valued, code-point order, ASCII folding, decimals via
  `core/decimal.ts`, dates as text, datetimes as instants).
- `FieldMeta.requiredWhen?: ViewWhere`; `form-fields.ts` treats a field as required while `holds(...)` on the live
  form values (state and read-only fields from the record, or their default on create), shows the required marker and
  `<Label> is required.`; `form-template.ts`/`detail-template.ts` block the save as for `required`.
- `detail-template.ts`: fields in `_readOnly` get disabled controls and are left out of the PUT body.
- Tests: `web/e2e/conditions.spec.ts` imports the evaluator and `../../tests/shared/condition-cases.json` (no page);
  `web/e2e/field-conditions.spec.ts` against mocked metadata and records (own mock helpers, not `fixtures.ts`). Both
  must pass against today's backend output (the keys are optional).

### D14. Sample (group 12)

```yaml
# customers.app.yaml, after segment
      taxNumber:   { type: string, max: 30, requiredWhen: { segment: Business } }
# catalogue.app.yaml
      price:          { type: decimal, required: true, min: 0, precision: 12, scale: 2, readonlyWhen: { status: Active } }
    rowFilter: ProductsForRole            # on Product
contracts:
  ProductsForRole:      { kind: rowFilter, entity: Product }
```

```csharp
/// <summary>Managers see every product; everyone else sees no Draft products.</summary>
public sealed class ProductsForRole : ProductsForRoleRowFilter
{
    public override Condition? Filter(RowFilterContext context) =>
        context.HasRole("Manager") ? null : Condition.Ne(Product.Fields.Status, "Draft");
}
```

Migration: `dotnet run --project src/Karu.Cli -- migrations add samples/backoffice add_tax_number` writes
`0005_add_tax_number.sql` for both dialects and updates the snapshot; copy goldens where sample scripts are pinned
(`tests/*/Migrations/golden/`). admin.dev has Manager, so Admin sees drafts too.

### D15. Waves and file ownership

See tasks.md for the wave diagram. Groups of one wave touch disjoint files: wave 3 splits `SavePipeline.cs` (group
8) from `QueryResolver.cs` and `RowFilters/` (group 9); wave 4 splits `RecordService.cs`, `CommandService.cs` and
`ApiEndpoints.cs` (group 10) from `SavePipeline.cs`, `AggregateWriter.cs`, `SaveScope.cs` and
`ApprovalRuntimeContext.cs` (group 11). Only groups 7 and 12 run Playwright, each alone in its wave.

## Risks / Trade-offs

- [A read endpoint calls an unfiltered overload] → group 10 tests every endpoint (list, `/api/list`, query, lookup,
  by id, totals) and every write against a hidden record, on both providers.
- [Joined entities are not filtered: a product shows its brand's name even if a filter hid the brand; My approvals
  may show a hidden record's display text to an approver] → stated limit in the row-filters spec and the runtime
  README; the pilot has no such filter yet.
- [Server, browser and SQL drift on null, case or ordering] → one case file run by all four (D3), parity tests on
  SQLite and PostgreSQL.
- [Audit doubles the writes and adds a by-id read per update] → only with the platform context; measured against
  ADR-0019 targets later, indexes on record and actor.
- [Values in the trail are personal data until the purge exists] → values live only in `karu_audit_change`, so the
  purge is an UPDATE by entry; approval comments in `karu_approval_audit` stay outside this layout (noted for the
  purge change).
- [The row filter runs per request; a slow filter slows every list] → in-process and given no data access; documented
  in the SDK README.
- [Sample changes ripple into sample-based tests (Customer columns, Sales lists, Active price edits)] → group 12 owns
  every sample-based test and smoke test.

## Migration Plan

- Platform migration 2 runs at runtime startup in the locked platform-migration transaction (forward only; a checksum
  change of an applied script is refused as today). Rollback means restoring a backup; the tables are additive.
- Sample: `karu migrate samples/backoffice` applies `0005_add_tax_number`; the dev database needs no recreation.
- Developers with access to Draft products as Sales/Warehouse/Support lose them in the sample; sign in as manager.dev.

## Open Questions

- The purge/anonymise operation: which fields are personal, who may run it, and whether it also blanks approval
  comments.
- An audit read API and History view, retention, and an `audit:` opt-out (the pilot model's `defaults: audit: true`
  stays plan-only).
- Pilot Q7 for Phase 4: `unfiltered: true` plus named roles for `.sql` queries on filtered entities.
