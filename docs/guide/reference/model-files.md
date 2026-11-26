# Model files

A model folder is everything `karu` and `karu-runtime` read. This page lists every file kind, the schema that describes it and the page that explains it. The schemas are in the `schemas/` folder of every release bundle; see [Install Karu](../install.md#editor-support) to use them in your editor.

```text
my-app/
  app.yaml
  features/<feature>/
    <feature>.app.yaml
    <feature>.ui.yaml
    <feature>.scenarios.yaml
    <Query>.sqlite.sql  <Query>.postgresql.sql
  infra/
    datasources.yaml  identity.yaml  connectors.yaml  jobs.yaml  notifications.yaml
  themes/<theme>/theme.css
  migrations/
    model-snapshot.json
    sqlite/NNNN_<name>.sql  postgresql/NNNN_<name>.sql
  extensions/<Project>/   (C# projects; Karu loads their build output)
```

## YAML files

| File | Layer | Schema | Holds | Guide |
|---|---|---|---|---|
| `app.yaml` | manifest | `manifest.schema.json` | `schemaVersion`, `name`, `label`, `features`, `roles`, `theme`, `types` | [Tutorial](../tutorial.md), [The application repository](../build/app-repository.md), [Model style](../build/model-style.md) |
| `features/<f>/<f>.app.yaml` | application | `app.schema.json` | Named types, entities, value objects, state machines, commands, rules, approvals, events, queries, contracts, ports, permissions | [Entities and fields](../build/entities-and-fields.md), [Commands and states](../build/commands-and-states.md), [Approvals](../build/approvals.md), [Events and notifications](../build/events-and-notifications.md), [Queries and reports](../build/queries-and-reports.md) |
| `features/<f>/<f>.ui.yaml` | UI | `ui.schema.json` | Overrides of the computed UI: pages, views, navigation, actions | [UI](../build/ui.md) |
| `features/<f>/<f>.scenarios.yaml` | tests | `scenarios.schema.json` | Scenario cases: `given`, `when`, `expect` | [Scenario tests](../build/scenario-tests.md) |
| `infra/datasources.yaml` | infrastructure | `datasources.schema.json` | Named data sources (`default` and others): dialect, SQLite file or connection-string variable | [Databases](../host/databases.md) |
| `infra/identity.yaml` | infrastructure | `identity.schema.json` | Development users and the OpenID Connect provider | [Identity and sign-in](../host/identity.md) |
| `infra/connectors.yaml` | infrastructure | `connectors.schema.json` | Adapters bound to the application's ports, with their settings and secrets | [Connectors and jobs](../build/connectors-and-jobs.md) |
| `infra/jobs.yaml` | infrastructure | `jobs.schema.json` | Scheduled jobs | [Connectors and jobs](../build/connectors-and-jobs.md) |
| `infra/notifications.yaml` | infrastructure | `notifications.schema.json` | Notification channels | [Events and notifications](../build/events-and-notifications.md) |

Only the exact names above are loaded. For example, a scenarios file must be named after its own feature folder. `infra/datasources.yaml` is required and must declare a `default` data source; without it, validation fails with KARU701. The other `infra/` files are optional.

Model files are YAML 1.2. `on`, `yes` and `no` are plain text, not booleans. Quote decimals (`'19.90'`) and timestamps so they keep their exact text.

## Other files

| File | Written by | Purpose | Guide |
|---|---|---|---|
| `features/<f>/<Query>.<dialect>.sql` | you | The SQL of a declared `sql` query, one file per dialect | [Queries and reports](../build/queries-and-reports.md) |
| `themes/<theme>/theme.css` | designer | CSS custom properties that restyle the web app. It is selected by `theme` in `app.yaml`. | [Themes](../build/themes.md) |
| `migrations/model-snapshot.json` | `karu migrations add` | The model the last migration was generated from. Commit it and never edit it by hand. | [Migrations](../build/migrations.md) |
| `migrations/<dialect>/NNNN_<name>.sql` | `karu migrations add`, reviewed by you | Schema changes, applied in order by `karu migrate` | [Migrations](../build/migrations.md) |
| `extensions/<Project>/` | developer | C# class libraries implementing the model's contracts | [Extensions](../build/extensions.md) |
| `data/` | the runtime and `karu migrate` | SQLite database files. Keep them out of Git. | [Databases](../host/databases.md) |

## Names

The schemas enforce PascalCase for roles and element names, camelCase for fields and lower case for theme names. Lower-case feature names are a convention that the sample follows.

| Element | Style | Example |
|---|---|---|
| Feature (folder, manifest entry) | lower case | `catalogue` |
| Entity, value object, command, query, contract, port, page, view | PascalCase | `Product`, `RepriceProduct`, `BrandSummary` |
| Field, command input | camelCase | `warrantyMonths`, `taxNumber` |
| Role | PascalCase | `Manager` |
| Reference to another feature's element | `Feature.Element` | `Catalogue.Product` |
