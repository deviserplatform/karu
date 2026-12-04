# Scenario tests

A scenario test describes one piece of business behaviour in YAML: some records exist, a user does something, and this is what should be true afterwards. Business analysts can write them next to the feature they describe, and `karu test` runs them against the real engine, with rules, handlers, approvals and notifications, in a private database. They are the place to pin down behaviour that spans the model and the C# extensions. For the logic of a single extension, use [unit tests](extensions.md#unit-tests) instead.

## Where scenarios live

A feature may have one scenario file: `features/<folder>/<folder>.scenarios.yaml`, for example `features/catalogue/catalogue.scenarios.yaml`. Karu loads only that exact name. A scenario file named after another feature is ignored with the warning KARU604.

For editor completion, map `schemas/scenarios.schema.json` from your Karu bundle to `**/*.scenarios.yaml` in the YAML extension's settings (see [Install Karu](../install.md)).

## A first scenario

From the sample's catalogue feature:

```yaml
scenarios:
  - name: Premium products require twelve warranty months
    given:
      Brand: [{ name: Lumina }]
      Category: [{ name: Televisions }]
    when:
      create:
        entity: Product
        set: { sku: PREMIUM, name: Premium television, brand: Lumina, category: Televisions, price: '1299.00', warrantyMonths: 6 }
      as: { user: manager.dev }
    expect: { rejected: true, errors: [{ rule: PremiumNeedsWarranty }] }
```

Every case has these keys:

| Key | Required | Meaning |
| --- | --- | --- |
| `name` | yes | A unique, non-empty name within the file. It is printed in the results. |
| `now` | no | The fixed time of the case, an ISO 8601 timestamp with a time zone, such as `'2026-03-02T09:30:00Z'`. Default `2026-01-01T00:00:00Z`. |
| `given` | yes | Records that exist before the case starts, by entity. May be `{}`. |
| `when` | yes | One action, or a list of actions run in order. |
| `expect` | yes | What must be true at the end. |

## given: the starting data

```yaml
given:
  Brand: [{ name: Lumina }]
  Category: [{ name: Televisions }]
  Product: [{ sku: RETIRE, name: Television, brand: Lumina, category: Televisions, price: '100.00', warrantyMonths: 12, status: Active }]
```

- Entities are named as in the model: `Product` in the same feature, `Catalogue.Product` from another feature.
- A reference names the target by one of its unique field values (`brand: Lumina`), never by id.
- Value fields are nested maps (`billing: { city: Zurich, ... }`). Child records are nested lists under their collection (`addresses: [...]`).
- `given` writes the rows directly. It does not run rules, calculations, handlers, events, approvals, audit or notifications. To start an approval, create the record in `when`.
- Quote decimals (`'100.00'`) so YAML keeps them exact.

## when: the actions

Each step has exactly one action and exactly one identity: `as: { user: <dev user> }` from `infra/identity.yaml`, or `as: { role: <role> }`. `System` cannot be used.

| Action | Example |
| --- | --- |
| create | `create: { entity: Product, set: { sku: TV-1, ... } }` |
| update | `update: C-1`, `entity: Customers.Customer`, `set: { name: Ada Lovelace }` |
| delete | `delete: TV-1`, `entity: Product` |
| custom command | `command: RepriceProduct`, `on: TV-1`, `input: { percent: '10.00' }` |
| approve | `approve: { record: TV-1, step: ManagerReview, comment: Ready }` |
| reject | `reject: { record: TV-1, step: FinanceReview, comment: Not ready }` |

`on`, `update`, `delete` and `record` pick the record by a unique field value, like references in `given`. A record created by an earlier step can be used by a later one. Every action goes through normal permissions, exactly as a request from the web app would.

Several steps, from the sample:

```yaml
  - name: Finance approval completes publication
    given:
      Brand: [{ name: Lumina }]
      Category: [{ name: Televisions }]
    when:
      - { create: { entity: Product, set: { sku: PUBLISH, name: Television, brand: Lumina, category: Televisions, price: '100.00', warrantyMonths: 12 } }, as: { user: manager.dev } }
      - { approve: { record: PUBLISH, step: ManagerReview }, as: { user: manager.dev } }
      - { approve: { record: PUBLISH, step: FinanceReview }, as: { user: finance.dev } }
    expect:
      Product: [{ sku: PUBLISH, status: Active }]
      Approval: [{ record: PUBLISH, step: ManagerReview, state: Approved }, { record: PUBLISH, step: FinanceReview, state: Approved }]
```

If a step fails unexpectedly, the case stops there.

## expect: the result

| Expectation | Meaning |
| --- | --- |
| `<Entity>: [<row>, ...]` | Each row must match exactly one live record on the fields it lists. Other fields and other records are ignored. |
| `rejected: true` with `errors:` | The last step was refused. Each error is `{ rule: <rule contract> }` or `{ field: <field path> }`. `notAvailable` and `referenced` are built-in rule names. |
| `forbidden: true` | The last step was refused because the user lacks permission. |
| `Approval: [{ record, step, state }]` | An approval step is in `state`: `Waiting`, `Requested`, `Approved`, `Rejected`, `Cancelled` or `Skipped`. |
| `Notification: [{ to, message }]` | A stored notification with this exact text went to a dev user, or to `{ role: X }` when a step acted as that role. |
| `count: { <Entity>: <n>, ... }` | Exactly `n` live records of each entity exist after the steps. Use it to prove that a step created nothing, for example a replayed [idempotent command](commands-and-states.md#idempotent-commands). |

You can combine a refusal with rows, for example `{ forbidden: true, Product: [{ sku: DIRECT, status: Draft }] }` to prove that nothing changed.

Not supported: proving that one particular row does *not* exist (use `count`), checking query results, and checking the result of a step other than the last. An empty row list (`Product: []`) checks nothing.

## Run them

```bash
karu test .              # every feature
karu test . catalogue    # one feature, by its folder name
```

```console
$ karu test . catalogue
PASS features/catalogue/catalogue.scenarios.yaml:3 Premium products require twelve warranty months
FAIL features/catalogue/catalogue.scenarios.yaml:20 An active product can be discontinued
  features/catalogue/catalogue.scenarios.yaml:20
    expected: exactly one live Catalogue.Product matching { sku: "RETIRE", status: "Active" }
    actual: Matched 0 records; candidates: [{"sku":"RETIRE","name":"Television", ... ,"status":"Discontinued","premium":false}]
PASS features/catalogue/catalogue.scenarios.yaml:22 Managers cannot bypass approval with the System publication command
...
7 scenario(s), 6 passed, 1 failed
```

Each line names the file and line of the case, or of the expectation that failed. The exit code is 0 when every case passes (or there are none), 1 when a case fails or the model has errors, and 2 for wrong arguments or an unknown feature. A failing case does not stop the others. The whole model is validated first, even when you run one feature, and `karu validate` already checks every name in your scenarios (KARU328).

## How a case runs

- **Its own database.** Each case gets a new, temporary SQLite database, with your committed SQLite migrations applied. Your `data/` database is never touched. The model therefore needs a `sqlite` data source and its reviewed scripts (see [Migrations](migrations.md)).
- **Mapped tables.** Entities mapped (`mode: mapped`) onto existing tables get those tables built first, from their mapping, in reference order and empty, before your migrations run. Your real tables, views and data are never read. A model with only mapped entities needs no `migrations/` folder. The mapped schema check runs on the case database, so a mapping the scenario database cannot hold fails setup. A mapped entity without a unique field is picked by its key (`delete: 1`): keys of a fresh database start at 1. A view is built as a plain table, and a mapped entity with soft delete or `delete: hard` follows its own delete rules.
- **A fixed clock.** The clock stays at `now` for the whole case, so `$now` and timestamps are predictable.
- **Dev users.** Every user of `infra/identity.yaml` exists. No sign-in provider is used.
- **Built extensions.** `karu test` loads your extensions like the runtime, and never builds them. Run `dotnet build` first, or the run fails with KARU912.
- **Real connector bindings.** Port calls go to the adapter bound in `infra/connectors.yaml`, with development settings. Bind a fake adapter for tests: a real one has outside effects the temporary database cannot undo.
- **No background work.** Scheduled jobs, approval escalation and external notification delivery do not run. Stored notifications can still be checked.

## Tips

- Use made-up data. A failure prints field values.
- Write one behaviour per case, and name it as a sentence a business reader understands.
- Run `karu test .` in CI after `dotnet build` and `karu validate .`. [ADR 0017](../../adr/0017-testing-model-logic.md) explains how scenarios and unit tests share the work.
