# Proposal: add-conditions-audit-row-filter

## Why

ADR-0023 promises `readonlyWhen` "on an entity, child collection or field" and the pilot model uses `requiredWhen`
(`taxNumber` for business customers, `shipTo` once an order leaves Draft), but only the entity and collection forms are
built. ADR-0018 puts an audit trail and a row-level filter hook in the MVP because both are expensive to retrofit, and
neither exists: the only audit today is the approval-scoped `karu_approval_audit`, and every compiled query returns
every live row to every reader. Phase 3 stage 3.8 builds all three before the pilot holds real data.

## What Changes

- **`requiredWhen` on fields.** An entity field may declare `requiredWhen: <ADR-0002 condition>` on the entity's own
  fields (value-object parts included, no reference paths). While the condition holds for the record as it would be
  stored, the field is required: create, update, custom commands (after `sets`, the transition and handler changes)
  and explicit kind commands are refused with 422 `required` at the field. Checked at load like `availableWhen`.
- **`readonlyWhen` on fields.** An entity field may declare `readonlyWhen: <condition>` (same paths as the entity
  form, reference paths allowed), evaluated on the stored record. While it holds, a plain update that changes the
  field is 409 `notAvailable` at the field; leaving the field out of the PUT keeps its stored value. Create, delete
  and commands (their `sets` and handlers) are not affected. Records list the field in `_readOnly`.
- Neither keyword is allowed on command inputs, computed fields, state fields (`readonlyWhen`), child entities or
  together with `required: true` (`requiredWhen`); new codes KARU319 and KARU324.
- **UI reflection (no UI keyword).** Form and detail field metadata carry `requiredWhen` in the explicit condition
  form. The renderer evaluates it on the current form values (a new browser evaluator with the same ADR-0002 null and
  case rules as SQL, checked against one shared case file by C#, TypeScript and both SQL dialects), marks the field
  required and blocks the save. Fields listed in `_readOnly` are disabled and left out of the PUT body.
- **Audit trail.** A new runtime platform migration (`0002_audit.sql` for SQLite and PostgreSQL) adds
  `karu_audit_entry` (entity type, record id, action, command, actor kind and user, cause entry, model commit, UTC
  time) and `karu_audit_change` (field name, old and new value in API JSON form, erasure time). The write pipeline
  appends one entry per record it writes in the command's transaction: create, update, delete, custom and explicit
  commands, aggregate children and cascades, subscriber writes and approval completions (actor `System`). A failed
  or refused write leaves none. Entry rows hold no record values, so a later purge can blank the values of a record
  in `karu_audit_change` and leave no personal value in the trail. There is no audit read API or UI yet.
- **Row filter hook.** A contract `{ kind: rowFilter, entity: Product }` implemented in C# returns an ADR-0002
  condition or none for the caller (user name and roles); an entity names it with `rowFilter: <Contract>`. The query
  engine ANDs it after the soft-delete condition and after the definition, view and user filters into entity lists,
  `/api/list` pages, named queries, lookups, their counts and the read by id, so no request parameter can widen it.
  Update, delete and commands on a hidden record answer 404 for that caller. Integrity checks (references, uniqueness,
  referenced-by, availability) and platform/subscriber writes are not filtered. An invalid condition or a throwing
  filter fails the request with 500 `extensionFailed`, never unfiltered. Related lists (reverse references on the
  detail page) are not built yet; the spec pins that they must use the same filtered resolver.
- **Extension SDK:** `RowFilter` base class, a `Condition` builder, `RowFilterContext`, the generated typed base
  `<Name>RowFilter`, and `ExtensionTestHost.Filter(...)`.
- **Sample:** `Customer.taxNumber` (string, max 30) `requiredWhen: { segment: Business }` with migration
  `0005_add_tax_number` for both dialects; `Product.price` `readonlyWhen: { status: Active }` (repricing goes through
  `RepriceProduct`); `ProductsForRole` in `Catalogue.Extensions`: callers without the Manager role do not see Draft
  products. **BREAKING (sample):** a fifth migration script, a new Customer column, Sales/Warehouse/Support no longer
  see Draft products, and Active product prices can no longer be edited with PUT. Sample-based tests and the dev
  database follow (`karu migrate` applies the script; the platform migration runs at startup).
- **Pilot-model question 7** is only noted: compiled queries are always filtered; developer `.sql` queries (Phase 4)
  must still settle `unfiltered: true` and role restriction.
- No new NuGet or npm package. Not included: the purge or anonymise operation itself, an audit read API or History
  view, `audit:` keywords (the trail is always on), related lists, `.sql` queries, conditions on child entity fields,
  filtering of joined (referenced) entities, and row filters on child entities.

## Capabilities

### New Capabilities

- `field-conditions`: `requiredWhen` and field-level `readonlyWhen`: declaration and load checks, server
  enforcement on every write path, `_readOnly` fields, and the shared condition semantics of server and browser.
- `audit-trail`: the platform audit tables, which writes append entries and changes, actor kinds, the transaction
  rule, and the erasure-ready layout.
- `row-filters`: the `rowFilter` contract and entity keyword, the SDK surface, which query paths apply it and in what
  order, hidden records on writes, and failure behaviour.

### Modified Capabilities

- `extension-loading`: the contract kinds include `rowFilter`, which declares `entity` instead of `input`.
- `data-api`: an update keeps the stored value of a field that is read-only now and left out of the body.
- `ui-metadata`: the sample's Customer list gains the `taxNumber` column; form and detail fields carry `requiredWhen`.
- `web-renderer`: requiredWhen in the browser and read-only fields on the detail page.

## Impact

Relies on ADR-0002 (condition grammar, null and ASCII case rules in SQL and in the browser), ADR-0018 (audit trail and
row-level filter hook: ANDed at the top level after the definition and user filters, validated against the
metamodel, `.sql` queries not filtered), ADR-0022 (the soft-delete condition comes before the row filter; erasure needs
a separate purge, and the trail must not keep erased values) and ADR-0023 (`readonlyWhen` on fields enforced on the
server, the UI only reflects it). Follows ADR-0004/0005 (C# contracts in process), ADR-0021 (both dialects),
ADR-0025 and platform-tables.md (`karu_` tables, registries, transaction rule).

Models touched: the application model (`requiredWhen`, field `readonlyWhen`, entity `rowFilter`, contract kind
`rowFilter` with `entity`) and the platform tables (`karu_audit_entry`, `karu_audit_change`). No UI-model keyword, no
infrastructure change.

Affected code: `schemas/app.schema.json`; `src/Karu.Metamodel` (fields, entities, contracts, condition evaluator);
`src/Karu.Model` (builder, rules, codes); `src/Karu.Data` (query resolver, row filters, save pipeline, aggregate
writer, audit writer, platform tables, record and command services); both providers' platform migrations;
`src/Karu.Extensions*` (SDK, matcher, invoker, generator, test host); `src/Karu.Ui`; `src/Karu.Runtime`;
`web/src/app` and `web/e2e`; `samples/backoffice`; docs (ADR-0018/0022/0023 amendments, platform-tables.md, pilot-model
README, phase-3 plan status, runtime and SDK READMEs).
