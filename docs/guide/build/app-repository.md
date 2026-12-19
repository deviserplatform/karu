# The app repository

A Karu application is a Git repository of small YAML files, plus optional C# extensions, SQL query files and a theme.
This page shows where each file goes, how to name things, who usually owns which folder, and how to set up VS Code so
the editor checks your YAML as you type. The layout is the one the `samples/backoffice` sample uses; copy it when you
start a new app. For why the files are split this way, see [ADR 0001](../../adr/0001-feature-file-layout.md).

## Layout

```
my-app/
  app.yaml                          the manifest: name, features, roles, theme
  features/
    catalogue/
      catalogue.app.yaml            application model: entities, commands, queries, approvals ...
      catalogue.ui.yaml             optional UI overrides: pages, views, navigation, action hints
      catalogue.scenarios.yaml      optional scenario tests
      BrandSummary.sqlite.sql       optional SQL query files, one per database dialect
      BrandSummary.postgresql.sql
      BrandSummary.sqlserver.sql
    customers/
      customers.app.yaml
      customers.ui.yaml
  infra/
    datasources.yaml                databases (required)
    identity.yaml                   sign-in: development users and the OpenID Connect provider
    notifications.yaml              optional notification channels
    connectors.yaml                 optional adapters for outside services
    jobs.yaml                       optional scheduled jobs
  themes/
    backoffice/theme.css            optional brand colours and fonts
  extensions/
    Catalogue.Extensions/           C# extensions (one project per feature is usual)
    Catalogue.Extensions.Tests/     their unit tests
  migrations/
    model-snapshot.json             generated; never edit by hand
    sqlite/0001_create_catalogue.sql
    postgresql/0001_create_catalogue.sql
    sqlserver/0001_create_catalogue.sql
  data/                             local databases; keep it out of Git
  .vscode/                          editor settings (see below)
```

The manifest lists the features. A feature exists only when `app.yaml` lists it:

```yaml
schemaVersion: 1
name: backoffice
label: Back office
features: [catalogue, customers]
roles: [Sales, Warehouse, Support, Manager, Finance, Admin]
theme: backoffice
```

| Key | Meaning |
| --- | --- |
| `schemaVersion` | Model format version. Write the number `1`, without quotes. |
| `name` | Application name. |
| `label` | Display name shown in the web UI. |
| `features` | Feature folder names under `features/`, in the order the navigation shows them. |
| `roles` | Role names. Declaring roles turns access checks on (see [Commands and states](commands-and-states.md#access-control)). |
| `theme` | Optional theme name; selects `themes/<name>/theme.css` (see [Themes](themes.md)). |

Rules the validator applies to the layout:

- A listed feature must have its folder and its `<feature>.app.yaml` file. A missing one is an error.
- A feature folder that `app.yaml` does not list is ignored with a warning (KARU602).
- A feature folder holds only `<feature>.app.yaml`, `<feature>.ui.yaml`, `<feature>.scenarios.yaml` and
  `<Query>.<dialect>.sql` files. Any other file there, such as `orders.ui.yaml` inside `features/catalogue/`, is
  ignored with a warning (KARU604).
- Most features need no UI file: the platform computes a default UI from the application model (see [The UI](ui.md)).

Each layer stays in its own file. The application model (`*.app.yaml`) never refers to UI pages or to anything in
`infra/`; the UI file and the `infra/` files refer to the application model.

Keep `data/`, `bin/` and `obj/` out of Git, for example with this `.gitignore`:

```
bin/
obj/
data/
```

## Naming

| Element | Style | Example |
| --- | --- | --- |
| Feature folder | lowercase | `catalogue` |
| Entity, value object, command, query, event, contract, approval, notification rule, page, view | PascalCase | `Product`, `RepriceProduct`, `DraftProducts` |
| Field, command input, query parameter, child collection | camelCase | `unitPrice`, `warrantyMonths` |
| Enum value, state | PascalCase | `Draft`, `Active` |
| Role | PascalCase | `Manager` |
| Theme | lowercase letters, digits and `-` | `backoffice` |

Names inside one feature must be unique across kinds: you cannot have an entity `Product` and a command or query
`Product` in the same feature.

Refer to another element by its name. Inside a feature use the plain name (`Brand`). To refer to an element of
another feature, qualify it with that feature's folder name in PascalCase: `Customers.Customer` for the entity
`Customer` in `features/customers/`. The validator suggests the qualified name when you forget it. See
[ADR 0015](../../adr/0015-references-by-name.md).

## Who owns what

A typical team splits the folders like this:

| Folder | Usual owner |
| --- | --- |
| `features/` | business analysts |
| `themes/` | designers |
| `extensions/` | developers |
| `migrations/` | developers |

The sample ships `CODEOWNERS.example` with placeholder teams:

```
# Copy this file to .github/CODEOWNERS and replace the placeholder teams with your own.
/features/ @your-org/business-analysts
/themes/ @your-org/designers
/extensions/ @your-org/developers
/migrations/ @your-org/developers
```

Copy it to `.github/CODEOWNERS` and put in your own team names. Git hosts that support CODEOWNERS then ask the right
people to review each change.

Two rules keep the repository healthy:

- YAML holds configuration only. Loops, branching and calculations go into C# extensions under `extensions/` (see
  [Extensions](extensions.md)).
- Never hand-edit a generated migration or `migrations/model-snapshot.json`. Change the model and run
  `karu migrations add` (see [Migrations](migrations.md)). Commit each model change together with its migration.

The sample also ships an `AGENTS.md` that tells coding agents the same layout, naming rules and commands. Copy and
adapt it if agents work in your repository.

## Set up VS Code

VS Code with the Red Hat YAML extension gives you completion, hover help and inline errors from the Karu JSON
Schemas. The platform's `karu validate` uses the same schemas, so the editor and the CLI agree on the file shape.

You need three files in `.vscode/`.

**`extensions.json`** recommends the YAML extension, so VS Code offers to install it:

```json
{
  "recommendations": ["redhat.vscode-yaml"]
}
```

**`settings.json`** maps every model file to its schema. The schemas are in the `schemas/` folder of the Karu
release bundle you downloaded. Either point at that folder, or copy it into your repository (for example as
`schemas/`) so everyone uses the same version; update the copy when you upgrade Karu. Paths are relative to the
folder you open in VS Code. With a copy in `schemas/`:

```json
{
  "yaml.schemas": {
    "schemas/manifest.schema.json": ["**/app.yaml"],
    "schemas/app.schema.json": ["**/*.app.yaml"],
    "schemas/ui.schema.json": ["**/*.ui.yaml"],
    "schemas/scenarios.schema.json": ["**/*.scenarios.yaml"],
    "schemas/connectors.schema.json": ["infra/connectors.yaml"],
    "schemas/datasources.schema.json": ["infra/datasources.yaml"],
    "schemas/identity.schema.json": ["infra/identity.yaml"],
    "schemas/jobs.schema.json": ["infra/jobs.yaml"],
    "schemas/notifications.schema.json": ["infra/notifications.yaml"],
    "schemas/storage.schema.json": ["infra/storage/*.yaml"]
  },
  "yaml.yamlVersion": "1.2",
  "yaml.validate": true,
  "yaml.completion": true,
  "yaml.hover": true,
  "yaml.schemaStore.enable": false,
  "yaml.kubernetesCRDStore.enable": false,
  "files.exclude": { "**/bin": true, "**/obj": true, "data": true }
}
```

Keep `yaml.yamlVersion` at `1.2`: Karu reads YAML 1.2, where `yes` and `on` are plain text. Turning off the schema
store and the Kubernetes store makes sure only the Karu schemas apply and nothing is looked up over the network.

**`tasks.json`** adds a "Karu: validate model" build task. Its problem matcher turns each line that `karu validate`
prints (`<file>:<line>:<col>: <error|warning> KARU<nnn>: <message>`) into an entry in the Problems panel. This version
assumes the bundle's `bin/` folder is on your `PATH`; otherwise put the full path to `karu` in `command`:

```json
{
  "version": "2.0.0",
  "tasks": [
    {
      "label": "Karu: validate model",
      "type": "process",
      "command": "karu",
      "args": ["validate", "${workspaceFolder}"],
      "group": { "kind": "build", "isDefault": true },
      "presentation": { "reveal": "always", "clear": true },
      "problemMatcher": {
        "owner": "karu",
        "source": "karu",
        "fileLocation": ["relative", "${workspaceFolder}"],
        "pattern": {
          "regexp": "^(.+):(\\d+):(\\d+): (error|warning) (KARU\\d+): (.*)$",
          "file": 1, "line": 2, "column": 3, "severity": 4, "code": 5, "message": 6
        }
      }
    },
    {
      "label": "Karu: format model",
      "type": "process",
      "command": "karu",
      "args": ["fmt", "${workspaceFolder}"],
      "presentation": { "reveal": "always", "clear": true },
      "problemMatcher": []
    }
  ]
}
```

The second task, "Karu: format model", runs `karu fmt` (see [Model style](model-style.md)); run it with
**Terminal > Run Task** before committing.

Run the validate task with **Terminal > Run Build Task** (Ctrl+Shift+B). The schemas catch wrong keys and values while you type.
Checks that need the whole model, such as a reference to an entity that does not exist, appear only when you run the
task.

None of these files change the model: the loader never reads `.vscode/`, `AGENTS.md` or `CODEOWNERS`.

## Everyday commands

Run them from the repository root:

```
karu validate .
karu test .
karu ui . catalogue
karu migrations add . add-orders
karu migrations check .
karu migrate .
karu fmt .
```

See the [CLI reference](../reference/cli.md) for every option, and [Model files](../reference/model-files.md) for the
full list of keys.
