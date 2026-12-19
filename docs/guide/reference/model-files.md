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
    storage/<feature>.yaml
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
| `features/<f>/<f>.app.yaml` | application | `app.schema.json` | Named types, entities (with an optional `id:`: `int`, `uuid` or `string`), value objects, state machines, commands, rules, approvals, events, queries, contracts, ports, permissions | [Entities and fields](../build/entities-and-fields.md), [Commands and states](../build/commands-and-states.md), [Approvals](../build/approvals.md), [Events and notifications](../build/events-and-notifications.md), [Queries and reports](../build/queries-and-reports.md) |
| `features/<f>/<f>.ui.yaml` | UI | `ui.schema.json` | Overrides of the computed UI: pages, views, navigation, actions | [UI](../build/ui.md) |
| `features/<f>/<f>.scenarios.yaml` | tests | `scenarios.schema.json` | Scenario cases: `given`, `when`, `expect` | [Scenario tests](../build/scenario-tests.md) |
| `infra/datasources.yaml` | infrastructure | `datasources.schema.json` | Named data sources (`default` and others): dialect, SQLite file or connection-string variable, and for PostgreSQL the optional `platformSchema` (a lower-case schema name for the platform tables; KARU725 on SQLite or a `pg_` name, KARU726 warning when a mapped model leaves it out) | [Databases](../host/databases.md) |
| `infra/identity.yaml` | infrastructure | `identity.schema.json` | Development users and the OpenID Connect provider | [Identity and sign-in](../host/identity.md) |
| `infra/connectors.yaml` | infrastructure | `connectors.schema.json` | Adapters bound to the application's ports, with their settings and secrets | [Connectors and jobs](../build/connectors-and-jobs.md) |
| `infra/jobs.yaml` | infrastructure | `jobs.schema.json` | Scheduled jobs | [Connectors and jobs](../build/connectors-and-jobs.md) |
| `infra/notifications.yaml` | infrastructure | `notifications.schema.json` | Notification channels | [Events and notifications](../build/events-and-notifications.md) |
| `infra/storage/<f>.yaml` | infrastructure | `storage.schema.json` | Where the entities of feature `<f>` live in an existing database | [The storage file](#the-storage-file) |

Only the exact names above are loaded. For example, a scenarios file must be named after its own feature folder. `infra/datasources.yaml` is required and must declare a `default` data source; without it, validation fails with KARU701. The other `infra/` files are optional. `infra/storage/` holds one `<feature>.yaml` per feature; `<feature>` must be listed in `app.yaml` (KARU714), and any other file in that folder is ignored with a KARU604 warning.

Model files are YAML 1.2. `on`, `yes` and `no` are plain text, not booleans. Quote decimals (`'19.90'`) and timestamps so they keep their exact text.

## The storage file

`infra/storage/<feature>.yaml` says where the entities of one feature are stored. An entity without an entry, or with `mode: managed`, is managed: Karu derives its table and column names, creates its table and keeps its `id` and `deletedAt` columns. An entity with `mode: mapped` uses an existing table or view; Karu reads and writes its rows and never creates or changes the table. The file is checked against `storage.schema.json`, and `karu fmt` formats it like the other infrastructure files (one `columns` entry per line; `id`, `softDelete` and `{ column, type }` entries on one line).

```yaml
# infra/storage/sales.yaml
dialect: postgresql
entities:
  Order:
    mode: mapped
    schema: sales
    table: Orders
    id: { column: OrderID, generate: identity, type: integer }
    owner: OrderID
    columns:
      customer: CustomerID
      orderDate: { column: OrderDate, type: timestamp }
      shipTo: { line1: ShipAddress, city: ShipCity }
    softDelete: { column: CancelledAt, kind: timestamp, type: timestamp }
    readOnly: true
    ignore: [RowVersion]
```

| Key | Values | Meaning | Added by |
|---|---|---|---|
| `dialect` | a dialect that `infra/datasources.yaml` declares | The dialect the physical `type` values describe. Needed only when a `type` is given. | `add-storage-mapping` |
| `entities` | entity name (PascalCase, without the feature) to entry | The entities of this feature whose storage is described. A name the feature does not declare is KARU715. | `add-storage-mapping` |
| `mode` | `managed` (default), `mapped` | Managed entries hold no other key (KARU722). | `add-storage-mapping` |
| `schema` | database name | The schema of the table. PostgreSQL and SQL Server only; absent means the connection's current schema. | `add-storage-mapping` |
| `table` | database name | The table or view of a mapped entity. | `add-storage-mapping` |
| `id` | `{ column, generate, type }` | The single key column. `generate` is `identity`, `default`, `none` or `{ sequence: <name> }` (PostgreSQL and SQL Server only); left out, it follows the entity's `id:` (see below). `type` is an optional physical type such as `smallint`, `uuid` or `varchar(20)`. | `add-storage-mapping`, `add-record-keys` (composite keys come with a later change) |
| `owner` | column name | The column that holds the owner's key. Child entities only. | `add-storage-mapping` |
| `columns` | field name to a column name, `{ column, type }`, or for a value-object field a map of its parts to column names | One entry for every stored field and every value-object part. Nothing falls back to a derived name (KARU716). | `add-storage-mapping` |
| `softDelete` | `{ column, kind, type }`; `kind` is `timestamp` or `flag` | The column that marks a deleted row. A timestamp is null for a live row. A flag is live unless it is true, so a null flag is live. Absent means none. | `add-storage-mapping` |
| `delete` | `disabled` (default), `hard` | What deleting does without a `softDelete` column: refuse, or remove the row. | `add-storage-mapping` |
| `readOnly` | `true`, `false` | The entity is never written. Use it for reference data and views. | `add-storage-mapping` |
| `ignore` | list of column names | Columns of the table that Karu knows and does not map. | `add-storage-mapping` |

**`id:` and `generate`.** The application file's `id:` (`int`, `uuid` or `string`, plain or `{ type, assigned, max }`) says what kind of key the entity has; the storage `id` says where it lives. Without `id:` the key is a generated integer. An absent `generate` follows the application id: `identity` for an integer id, `default` for a generated uuid id and `none` for an assigned id. An explicit value that does not fit is KARU721, reported at the value (a read-only entity's `generate` is not checked):

| Application `id:` | `generate` that fits | KARU721 message for the others |
|---|---|---|
| generated `int` (or none) | `identity`, `default`, `sequence` | `none`: `generate: none means the application assigns the key; declare id: { type: <t>, assigned: true } on <Entity>.` |
| generated `uuid` | `default` | `none`: the message above; `identity` or `sequence`: `A uuid key is generated by a database default; use generate: default.` |
| `assigned: true` (any type) | `none`, or left out | `identity`, `default` or `sequence`: `<Entity>'s id is assigned in the application model; use generate: none or leave generate out.` |

```yaml
# features/sales/sales.app.yaml
entities:
  Territory:
    id: { type: string, assigned: true, max: 20 }
    fields:
      name: { type: string, required: true, max: 100 }
  Shipper:
    id: uuid
    fields:
      name: { type: string, required: true, max: 100 }
```

```yaml
# infra/storage/sales.yaml
dialect: postgresql
entities:
  Territory:
    mode: mapped
    table: Territories
    id: { column: TerritoryCode, type: varchar(20) }
    columns:
      name: TerritoryName
  Shipper:
    mode: mapped
    table: shippers
    id: { column: shipper_id, generate: default, type: uuid }
    columns:
      name: company_name
```

See [Ids](../build/entities-and-fields.md#ids) for the forms and their rules. A uuid key is a `uuid` column on PostgreSQL and lower-case text on SQLite.

A `char(n)` or `character(n)` column type on a mapped field makes Karu read the value without trailing spaces on PostgreSQL, where the database pads it to `n` characters; writes are unchanged (see [Existing databases](../build/existing-databases.md#the-storage-file)). `karu db import` writes the feature file and this storage file from a live schema ([CLI reference](cli.md#db-import)).

Mapped names match `^[A-Za-z_][A-Za-z0-9_$]*$`, have at most 63 bytes and never start with `karu_` in any letter case (KARU717). A dot is not allowed; the schema goes in `schema`. Mapped names keep their letter case in every statement.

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
