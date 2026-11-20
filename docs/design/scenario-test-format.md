# Scenario test format

A listed feature may include `features/<folder>/<folder>.scenarios.yaml`. Only that exact filename is loaded; a file for another feature is ignored with KARU604. No file means no scenarios. Scenario data is separate from the application, UI and infrastructure models and migration snapshots.

## Shared editor schema

The distributed schema is `schemas/scenarios.schema.json` in the Karu source distribution, the same file embedded by Karu.Model. With the YAML extension in VS Code, an author can associate that file using this workspace setting (relative to the Karu checkout):

```json
{
  "yaml.schemas": {
    "./schemas/scenarios.schema.json": "**/*.scenarios.yaml"
  },
  "yaml.yamlVersion": "1.2",
  "yaml.schemaStore.enable": false
}
```

For a model repository elsewhere, point the schema key to the actual installed distribution's `schemas/scenarios.schema.json`. This document does not install a workspace kit or change the root editor settings. The schema uses the shared draft-07 subset; literal refusal flags use `enum: [true]`, not `const`.

## Cases and data

A file has one `scenarios` list. Each case requires `name`, `given`, `when` and `expect`. Names must be nonempty and unique within the file. Optional `now` is an ISO-8601 timestamp with an explicit timezone (for example `'2026-01-01T09:00:00+02:00'`); execution normalises it to UTC. Without it the business clock is fixed at `2026-01-01T00:00:00Z`. Timestamp validity, case-name uniqueness and contextual names are semantic checks, not expressions in the schema.

```yaml
scenarios:
  - name: A rule refusal
    now: '2026-01-01T09:00:00Z'
    given:
      Brand: [{ name: Lumina }]
      Category: [{ name: Televisions }]
    when:
      create:
        entity: Product
        set: { sku: TV-1, name: Television, brand: Lumina, category: Televisions, price: '1500.00', warrantyMonths: 0 }
      as: { user: manager.dev }
    expect:
      rejected: true
      errors: [{ rule: PremiumNeedsWarranty }]
```

Entity keys are local names or `Feature.Element` names, not folder slugs. Rows contain field values, nested value-object maps and owned-child row lists. Scalar references select a unique field value, not a generated id. `given` inserts stored fixtures directly; it does not invoke create, rules, calculations, handlers, events, approvals, audit or notifications. Platform Approval/Notification fixtures and standalone child fixtures are not allowed. Create or transition in `when` to start approvals.

YAML follows 1.2: `on` and `yes` are text, not booleans. Quoted decimals and date strings retain their original text; nested maps, lists, null and scalar types retain source locations. Use quoted decimal values to avoid authoring ambiguity. Do not put real secrets or personal data in fixtures: expected/actual field values may be printed.

An empty suite and empty `given` are supported. Empty expectation maps and empty partial rows are not.

```yaml
# No examples in this feature yet.
scenarios: []
```

```yaml
scenarios:
  - name: Required field refusal
    given: {}
    when: { create: { entity: Product, set: {} }, as: { user: manager.dev } }
    expect: { rejected: true, errors: [{ field: sku }] }
```

## Exactly six action shapes

`when` takes a single step or a nonempty list in execution order. Each step has exactly one action discriminator and exactly one identity: `as: { user: <dev user> }` or `as: { role: <ordinary role> }`. System cannot be impersonated. These are the exact action forms (the full example below demonstrates the grammar, not a runnable suite for an arbitrary model):

```yaml
scenarios:
  - name: Action grammar
    given: {}
    when:
      - command: RepriceProduct
        on: TV-1
        input: { percent: '10.00' }
        as: { role: Manager }
      - create:
          entity: Product
          set: { sku: TV-1, name: Television, brand: Lumina, category: Televisions, price: '100.00', warrantyMonths: 12 }
        as: { user: manager.dev }
      - update: C-1
        entity: Customers.Customer
        set: { name: Ada Lovelace }
        as: { role: Support }
      - delete: TV-1
        entity: Product
        as: { user: admin.dev }
      - approve: { record: TV-1, step: ManagerReview, comment: Ready }
        as: { user: manager.dev }
      - reject: { record: TV-1, step: FinanceReview, comment: Not ready }
        as: { user: finance.dev }
    expect:
      Approval: [{ record: TV-1, step: FinanceReview, state: Rejected }]
```

Custom command `input` is optional and defaults to `{}`; `on` is required. Explicit `kind` commands use their matching CRUD form, not `command`. Create/update require `set` (which may be empty for a negative case). Update/delete place the scalar record selector directly in the action value. Approve/reject require `record` and `step`; an omitted `comment` is the engine's empty string, never null. Each action uses ordinary authorization and its normal root transaction; setup privilege does not apply.

## Expectations

Each partial business row must match exactly one live record on the listed fields. Omitted fields and unrelated rows are ignored; nested children remain scoped to their owner. Duplicate expected rows are independent assertions, not a distinct-count check. An empty row list is vacuous, not proof that no rows exist. No count, absence, live/deleted, query, generated-id alias, expression, per-step `results`, error-code key or message-regex syntax is supported.

Only the final step may match `rejected: true` with a nonempty `errors` list, or `forbidden: true`. They are mutually exclusive. Error entries are exactly `{ rule: <applicable rule> }` or `{ field: <field path> }`. Reserved rule selectors `notAvailable` and `referenced` match their actual built-in engine codes; `readonlyWhen` is not a rule contract. Refusal selectors may be combined with row postconditions. Exceptions, missing selectors and preparation failures cannot satisfy an expected refusal; an earlier failing step stops that case.

Approval assertions require `record`, `step` and `state`. States are Waiting, Requested, Approved, Rejected, Cancelled and Skipped; Requested projects Active storage, and Rejected projects the rejecting decision even when its stored step is Cancelled. Multiple assignments do not make one step ambiguous; multiple applicable request histories do.

Notification assertions require `to` and exact rendered `message`. The recipient is an exact dev-user name or `{ role: X }` for the synthetic user of a role used in this case's steps, not everyone with that role. Durable in-app notification rows are observed without polling or external delivery.

```yaml
scenarios:
  - name: Notification and partial rows
    given: {}
    when: { create: { entity: Product, set: {} }, as: { role: Manager } }
    expect:
      Product: [{ sku: TV-1, status: Draft }]
      Approval: [{ record: TV-1, step: ManagerReview, state: Requested }]
      Notification:
        - { to: manager.dev, message: 'Product TV-1 (Television) awaits approval' }
        - { to: { role: Manager }, message: 'Product TV-1 (Television) awaits approval' }
```

## Structural diagnostics

Unknown keys, missing keys, wrong types and malformed action/identity alternatives use the existing KARU1xx/KARU2xx diagnostics with model-relative file, line and column. Anchors, aliases, merges, duplicate keys and multiple YAML documents are refused by the shared YAML reader. No partial suite is exposed for a malformed document. Unsupported schemaVersion is reported before scenario I/O. Contextual name diagnostics are a separate validation layer; a structurally valid grammar example is not proof that its declarations exist or its business flow will pass.

## Semantic validation and KARU328

`karu validate <model-folder>` resolves scenario names without running steps or resolving row selectors against a database. Unqualified entities, commands and rule contracts are local to the owning feature; another feature's element must use `Feature.Element` (for example `Customers.Customer`, not `customers.Customer`). Scenario references never create application dependency edges. Invalid declarations are diagnosed before scenario contexts are trusted, avoiding cascades from a malformed application or identity file.

Every given/expected entity, create/update field, nested value part, child collection, command input, rule and expected field path is checked in its operation's declaration context. An explicit `kind: create/update/delete` command is not a custom-command step. A child entity is accessible only through its root collection. Given rows reject platform projections; qualified business entities named Approval or Notification still use normal entity lookup.

KARU328 points to the exact source key or value and enumerates legal field names in declaration order. Existing close-name suggestions are retained, and an unqualified cross-feature name receives a qualification hint. For example:

```text
features/catalogue/catalogue.scenarios.yaml:4:22: error KARU328: scenario 'Example': command 'PublshProduct' was not found in Catalogue; did you mean 'PublishProduct'?
scenario 'Example': entity 'Product' has no field 'skuu'; fields: sku, name, price, quantity, flag, day, stamp, status, brand, premium
scenario 'Example': user 'managr.dev' is not a devIdentity user
scenario 'Example': role 'System' is not a declared ordinary role
```

Case names must be nonblank and unique per file. `now` uses the platform's ISO date-time forms with `Z` or a numeric offset, not a local date or relative time. Given scalar literals must fit storage types, decimal precision/scale and enum members; omitted required storage fields and reference existence are preparation concerns. Strings such as `on` and `yes`, quoted decimals and logical dates retain their YAML types. Given references may point forward to other fixtures, and action inputs may refer to records created by earlier steps: validation does not demand that those records already exist.

Action input/set values remain runtime data so negative cases may omit required fields or submit invalid values for ordinary engine refusal. This includes empty child action maps for testing missing required child fields; it does not permit empty partial expectation rows. Supplied field names are still checked. Expected enum values must name declared members. Rule selectors must resolve to a rule contract whose input is the final operation's entity or an owned descendant, or to reserved `notAvailable`/`referenced`; merely naming a calculation is not valid. Indexed error paths validate each collection and value part (quote paths containing brackets inside YAML flow maps). Approval decision error selectors may name the engine's `comment` or `decision` fields, target entity fields, and inputs of that decision's applicable `onApproved`/`onRejected` completion command (for example `reason` bound to `$comment`); completion inputs resolve in the command's declaration feature.

Approval step names resolve only within the owning feature's approval definitions; public state names are checked independently of stored statuses. Notification recipients must be configured dev users or a synthetic ordinary role actually used by a step in that case. `errors` requires `rejected: true`; rejected/forbidden cannot coexist. These checks do not grant execution privileges or prove that an expected refusal will occur.
