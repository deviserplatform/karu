# Tutorial: your first Karu application

In this tutorial you build a small **equipment loans** application from an empty folder. Staff can lend and return laptops and cameras, and only an admin can retire an item. You:

- write the model in YAML;
- create its database;
- run it in the browser;
- give it a lifecycle;
- adjust the UI;
- test it with scenarios.

No C# is needed. It takes about 30 minutes.

You need a Karu release bundle installed so that `karu` and `karu-runtime` are on your `PATH` (see [Install Karu](install.md)), and Git. Check the install:

```bash
karu --version
karu-runtime --version
```

Both print the same version, for example `0.1.0+<commit>`.

## 1. Create the application folder

A Karu application is a folder, usually its own Git repository. Create it with a manifest, a data source and two development users:

```bash
mkdir loans && cd loans
mkdir -p features/equipment infra
git init
printf 'data/\n' > .gitignore
```

`app.yaml` is the manifest: the application's name, its features and its roles.

```yaml
# app.yaml
schemaVersion: 1
name: loans
label: Equipment loans
features: [equipment]
roles: [Staff, Admin]
```

`infra/datasources.yaml` says where the data lives. `default` is the data source used when nothing else is selected. Here it is a SQLite file under `data/`, which Git ignores.

```yaml
# infra/datasources.yaml
default: { dialect: sqlite, file: data/loans.db }
```

`infra/identity.yaml` declares users for development. They let you sign in without an identity provider. The runtime refuses to start with them outside the Development environment ([Identity and sign-in](host/identity.md) covers production).

```yaml
# infra/identity.yaml
devIdentity:
  users:
    - { name: staff.dev, roles: [Staff] }
    - { name: admin.dev, roles: [Admin, Staff] }
```

## 2. Describe the first entity

Each feature has its own folder under `features/`, with one file per model layer. The application layer is `<feature>.app.yaml`. Describe an `Item` and who may do what with it:

```yaml
# features/equipment/equipment.app.yaml
entities:
  Item:
    fields:
      tag:      { type: string, required: true, unique: true, max: 20 }
      name:     { type: string, required: true, max: 120 }
      category: { type: enum, values: [Laptop, Camera, Projector, Other], default: Other }
      status:   { type: enum, required: true, values: [Available, OnLoan, Retired], default: Available }
      borrower: { type: string, max: 120 }

permissions:
  Item: { read: [Staff], create: [Admin], update: [Admin], delete: [Admin] }
```

Check the model:

```console
$ karu validate .
model is valid
```

When something is wrong, `validate` prints one line per problem, as `file:line:column: error KARUnnn: message`. With the schemas mapped in VS Code (see [Install Karu](install.md#editor-support)), unknown keywords and wrong shapes show as you type. Errors such as a reference to a missing entity show only when you run `validate`.

## 3. Create the database

Karu never changes a database behind your back. A model change becomes a reviewed SQL migration that you commit:

```console
$ karu migrations add . create_equipment
migrations/sqlite/0001_create_equipment.sql
migrations/model-snapshot.json
```

Open `migrations/sqlite/0001_create_equipment.sql`. It creates the table `equipment_item`, with an `id`, a `deleted_at` column for soft deletes and a unique index on `tag`. `model-snapshot.json` records the model the migrations were generated from. Apply the migration:

```console
$ karu migrate .
applied 0001_create_equipment.sql
```

## 4. Run the application

Start the runtime in the Development environment:

```bash
karu-runtime --model . --environment Development --urls http://localhost:5180
```

Open <http://localhost:5180>. The runtime serves the web app from the bundle's `web/` folder:

1. Sign in as `admin.dev`.
2. Open **Items** and create an item, for example `LT-001`, *ThinkPad X1*, *Laptop*.
3. Switch to `staff.dev`. Staff can see the list but cannot create or edit items.

The list, the form and the navigation are computed from the model. You have not written any UI yet.

Stop the runtime with Ctrl+C.

## 5. Give the item a lifecycle

An item should only move from *Available* to *On loan* and back, and an admin retires it. In Karu that is a **state machine** on the `status` field and a **command** for each move. Add this to `equipment.app.yaml`. Keep the entity, add the `loanedAt` field, and replace `permissions`:

```yaml
entities:
  Item:
    fields:
      # ... the fields from step 2, plus:
      loanedAt: { type: datetime }

stateMachines:
  Item.status:
    Available: [OnLoan, Retired]
    OnLoan:    [Available]

commands:
  LendItem:
    on: Item
    transition: { from: Available, to: OnLoan }
    input: { borrower: { type: string, required: true, max: 120 } }
    sets:  { borrower: $input.borrower, loanedAt: $now }
  ReturnItem:
    on: Item
    transition: { from: OnLoan, to: Available }
  RetireItem:
    on: Item
    transition: { from: Available, to: Retired }

permissions:
  Item:       { read: [Staff], create: [Admin], update: [Admin], delete: [Admin] }
  LendItem:   [Staff]
  ReturnItem: [Staff]
  RetireItem: [Admin]
```

The state machine lists, for each state, the states it can move to. `Retired` is final, so it has no line of its own: an empty list such as `Retired: []` is error KARU206. `sets` fills fields from the command's input (`$input.<name>`), the current time (`$now`) or the signed-in user (`$user`).

The model now has a new field, so its migrations are out of date. `migrations check` says so and changes nothing. CI runs it on every change:

```console
$ karu migrations check .
migrations differ from the model:
  Equipment.Item.loanedAt: field added
  run karu migrations add <folder> to write the migration and snapshot
$ karu migrations add . add_loans
migrations/sqlite/0002_add_loans.sql
migrations/model-snapshot.json
$ karu migrate .
applied 0002_add_loans.sql
```

Restart the runtime and sign in as `staff.dev`. An available item now offers **Lend item**. It asks for the borrower and moves the item to *On loan*. An item on loan offers only **Return item**. **Retire item** appears only for `admin.dev`.

The server enforces the same rules for every client. The API refuses a second loan, and staff cannot retire an item:

```text
POST /api/command/equipment/LendItem/1  {"borrower":"Sam"}
→ {"errors":[{"field":null,"code":"notAvailable","message":"Lend item is not available for Item 1 in state OnLoan."}]}
POST /api/command/equipment/RetireItem/1
→ {"errors":[{"field":null,"code":"forbidden","message":"Your roles do not allow Retire item on Item."}]}
```

## 6. Adjust the UI

The UI layer, `<feature>.ui.yaml`, holds only what differs from the computed default. Group the items under an icon in the navigation, and ask for confirmation before retiring:

```yaml
# features/equipment/equipment.ui.yaml
navigation:
  - label: Equipment
    icon: package
    items: [Item]
actions:
  RetireItem: { intent: danger, confirm: true }
```

`karu ui . equipment --user staff.dev` prints the effective UI as one user sees it, as JSON, without starting the runtime. The browser picks up the change when you restart the runtime. See [UI](build/ui.md) for pages, views and columns.

## 7. Test the behaviour

Scenarios are YAML tests next to the feature. Each one sets up data (`given`), acts as a user or role (`when`), and checks the result (`expect`). Create `features/equipment/equipment.scenarios.yaml`:

```yaml
scenarios:
  - name: Lending an item records the borrower and the time
    now: '2026-03-02T09:30:00Z'
    given:
      Item: [{ tag: LT-001, name: ThinkPad X1, category: Laptop }]
    when: { command: LendItem, on: LT-001, input: { borrower: Priya }, as: { user: staff.dev } }
    expect:
      Item: [{ tag: LT-001, status: OnLoan, borrower: Priya, loanedAt: '2026-03-02T09:30:00Z' }]

  - name: An item on loan cannot be lent again
    given:
      Item: [{ tag: LT-001, name: ThinkPad X1, status: OnLoan, borrower: Priya }]
    when: { command: LendItem, on: LT-001, input: { borrower: Sam }, as: { user: staff.dev } }
    expect: { rejected: true, errors: [{ rule: notAvailable }] }

  - name: Only an admin can retire an item
    given:
      Item: [{ tag: LT-001, name: ThinkPad X1 }]
    when: { command: RetireItem, on: LT-001, as: { role: Staff } }
    expect: { forbidden: true }
```

`on: LT-001` finds the record by its unique `tag`. Run the scenarios:

```console
$ karu test .
PASS features/equipment/equipment.scenarios.yaml:2 Lending an item records the borrower and the time
PASS features/equipment/equipment.scenarios.yaml:10 An item on loan cannot be lent again
PASS features/equipment/equipment.scenarios.yaml:16 Only an admin can retire an item
3 scenario(s), 3 passed, 0 failed
```

Each case runs in its own temporary SQLite database with a fixed clock, so your `data/loans.db` is never touched.

## 8. Commit

Git is the record of every change: model, migrations and tests together.

```bash
git add -A
git commit -m "Equipment loans: items, lending and scenarios"
```

The runtime stamps every response with the model's commit (the `X-Karu-Model-Commit` header). The web app shows it in the status bar, and the audit trail records it, so you can always tell which model version made a change.

## Where to go next

- Add logic that YAML cannot express, such as a calculated field or a validation rule, in C#: [Extensions](build/extensions.md).
- Model references between entities, child records and value objects: [Entities and fields](build/entities-and-fields.md).
- Ask for approval before an item is retired: [Approvals](build/approvals.md).
- Run the application for real users, with PostgreSQL and an OpenID Connect provider: [Hosting overview](host/overview.md).
- A larger example with two features, extensions, approvals and reports is `samples/backoffice` in the Karu repository.
