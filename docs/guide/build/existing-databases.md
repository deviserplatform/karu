# Existing databases

Most Karu applications start from YAML and let Karu create the tables. This page is for the other case: the database already exists, other systems read and write it, and you want Karu to put an API and a web app on top of it without changing a table. You tell Karu where each entity lives in a small storage file. Karu then reads and writes those tables, checks them against the live database before it serves anything, and never creates, alters or drops them.

The examples come from `samples/legacy-orders`, an order system with mixed-case table names, narrow keys, a flag and a timestamp for deleted rows, and a view. Its [README](../../../samples/legacy-orders/README.md) has the commands to run it.

## When to map

Map an entity when its table exists and you cannot or should not move it. Keep an entity managed (the default) when Karu may own the table: managed tables get the platform `id` and `deletedAt` columns, migrations and a partial unique index per unique field. One feature may mix both, and a managed entity may reference a mapped one (its foreign key points at the mapped table's schema, name and key column).

A mapped entity needs a single integer key column. Text, uuid and composite keys are not supported yet.

## Import the model

You do not have to write the storage file by hand. `karu db import` reads the live schema and writes the feature file and the storage file for you. It only reads the database. This walkthrough imports the SQLite database of `samples/legacy-orders` into a new feature `sales`.

Start from a model folder with an `app.yaml` and an `infra/datasources.yaml` that declares the data source. The feature does not exist yet; the command adds it.

```yaml
# app.yaml
schemaVersion: 1
name: shop
features: []
```

```yaml
# infra/datasources.yaml
default: { dialect: sqlite, file: data/shop.db }
```

For PostgreSQL, declare the data source with `connectionEnv` instead of a file and set that environment variable; the connection string never goes into a model file and the command never prints it. To import from a schema other than the connection's default (`--schema`), the model must declare no SQLite data source: storage files then carry `schema:`, which a model with a SQLite data source refuses (KARU720).

```yaml
postgres: { dialect: postgresql, connectionEnv: SHOP_CONNECTION }
```

### Look first, then write

`--dry-run` prints what the command would write and changes nothing. It starts with the findings (the first lines below), then each file as `--- <path>` followed by its text. This is the run on the sample, with the files cut to their first lines:

```console
$ karu db import . --datasource default --feature sales --dry-run
warning: product_sales.product_id: view is read-only; column 'product_id' is its id, confirm that it identifies one row
warning: product_sales.units_sold: column 'units_sold' has no declared type; it is ignored
warning: products.unit_price: column 'unit_price' has type 'REAL' and holds floating-point values; imported as decimal(15, 2)
--- features/sales/sales.app.yaml
entities:
  Customers:
    fields:
      companyName: { type: string, required: true, max: 40 }
      contactName: { type: string, max: 30 }
...
--- infra/storage/sales.yaml
dialect: sqlite
entities:
  Customers:
    mode: mapped
    table: Customers
    id: { column: CustomerID, generate: identity }
...
--- app.yaml
schemaVersion: 1
name: shop
features: [sales]
```

(The `...` lines are cut here; the command prints every file in full.) Run it again without `--dry-run` to write the files:

```console
$ karu db import . --datasource default --feature sales
warning: product_sales.product_id: view is read-only; column 'product_id' is its id, confirm that it identifies one row
warning: product_sales.units_sold: column 'units_sold' has no declared type; it is ignored
warning: products.unit_price: column 'unit_price' has type 'REAL' and holds floating-point values; imported as decimal(15, 2)
wrote features/sales/sales.app.yaml
wrote infra/storage/sales.yaml
wrote app.yaml
imported 7 of 7 tables and views into feature sales
```

The command refuses to replace a feature it already wrote, before it connects to the database. Pass `--force` to overwrite both files:

```console
$ karu db import . --datasource default --feature sales
features/sales/sales.app.yaml already exists; use --force to overwrite it
infra/storage/sales.yaml already exists; use --force to overwrite it
```

Before it writes anything, the command builds the result in a scratch copy of the model. When the imported model has errors it prints them, then `the imported model has errors; nothing was written`, and your folder stays as it was.

### Read the warnings

Every line before `wrote` is a finding about the database, not about the model, so it has no `KARU` code. A `warning` is something to look at; a `note` is information. Tables and views are listed in table-name order, each finding names the table and, when it applies, the column.

- A **view** is imported `readOnly`, keyed by the column the import takes for its id. The warning asks you to confirm that the column is unique in the view.
- A **column with a type Karu does not map**, or no declared type, goes to `ignore` and is named in a warning. On SQLite only declared integer names (`INTEGER`, `INT`, `BIGINT`, ...) become `int` and only `NUMERIC`, `DECIMAL`, `NUMBER` and `MONEY` become `decimal`; a type such as `DATETIME2`, `TIME` or `POINT` is ignored, because SQLite keeps such values as text.
- A PostgreSQL **`bigint` column** that is not a key or reference becomes an `int` field with a warning: Karu's `int` is 32 bits, so reading a larger value fails.
- A **floating-point column** becomes a decimal (`decimal(15, 2)` here). Check the precision and scale against your data.
- A **table name or column name** that is not a usable entity or field name is changed, with a warning that says what it was changed to (a leading digit, a name already taken, the reserved names `id` and `deletedAt`).
- `--tables <pattern>` limits the import to matching tables and views (`*` and `?`, case-sensitive; repeat the option to add patterns). A pattern that matches nothing is a warning: `warning: invoice*: no table or view matches this pattern`. When nothing at all is selected the command prints `no table or view was selected from data source 'default'`, writes nothing and exits 1.

### What import writes

- **Names.** Entities and fields are named from the table and column names (`order_items` becomes `OrderItems`, `CompanyName` becomes `companyName`, `CustomerID` becomes the reference `customer`). The physical names stay in the storage file, with their letter case.
- **Keys and references.** The one integer key becomes `id`, with `generate: identity` for an identity, serial or rowid column and `generate: default` when its default calls a function (a sequence or an expression); a key with a constant default, or none, is assigned by the application, so the entity is `readOnly` with a warning. a foreign key to an imported table becomes a reference (`customer: Customers`, `employee: Employees?` when the column is nullable).
- **A table whose key Karu cannot use** (a composite, uuid or text key, or no column that identifies one row) is left out and a warning says why, for example `composite primary key (...) needs add-composite-keys; the table is left out`. Such a table is still counted in the `m` of `imported <n> of <m> tables and views`. Text, uuid and composite keys come later (see [What later changes add](#what-later-changes-add)).
- **`app.yaml`** gains the feature in `features`. On PostgreSQL, `infra/datasources.yaml` gains `platformSchema: karu_platform` on the data source you imported from, so that Karu's own `karu_*` tables do not land in the legacy schema ([Platform tables](../host/databases.md#keeping-them-in-their-own-schema)). The name is `karu_platform` and not `karu` because a database role named `karu` is common, and PostgreSQL's default `search_path` resolves `"$user"` to a schema of that name; Karu then refuses to start. You can rename the schema to any name you like; an entry that already has `platformSchema` is left alone, and SQLite data sources never get one. Both files keep their comments and the rest of their text.

### Edit the result

The import gives you a model that loads and matches the database. It cannot know your intent, so the next edits are yours:

- **Rename entities and fields.** `Customers` becomes `Customer`: change the key in the feature file and in the storage file, and every reference that names it. A reference left behind is an error from `karu validate`:

  ```console
  $ karu validate .
  features/sales/sales.app.yaml:30:14: error KARU329: field 'order' names 'Orders', but that is not a built-in type, a named type, an entity or a value object of feature 'Sales'; did you mean 'Order'?
  1 error(s), 0 warning(s)
  ```

- **Soft delete.** The import maps a deletion marker as an ordinary field (`cancelledAt`, `isDeleted`). Remove the field and its `columns` entry and give the entity a `softDelete` entry instead (see [Delete strategies](#delete-strategies)): `softDelete: { column: CancelledAt, kind: timestamp }`.
- **`ignore`.** Drop a field you do not want (`rowVersion`) from the feature file and move its column from `columns` to `ignore: [RowVersion]`. A field you remove from the feature file but leave in `columns` is an error (KARU715).
- **Value objects.** Fields such as `city` and `country` can be grouped into a value object (`place: { city: City, country: Country }` in the storage file), as in the storage file shown below.
- **Permissions and the rest.** The import writes no roles, permissions, labels or rules. Add them to the feature file as for any entity, and give a view's key a second look.

Then check the model and the database:

```console
$ karu validate .
model is valid
$ karu db verify .
mapped tables match the model
```

`karu db import` exits 0 on success, 1 for a database, model or refusal problem and 2 for a usage error. Every option is in the [CLI reference](../reference/cli.md#db-import).

## The storage file

`infra/storage/<feature>.yaml` describes the entities of one feature, named after the feature folder. An entity without an entry is managed. This is the whole file of the sample for two entities; every key is explained in [Model files](../reference/model-files.md#the-storage-file).

```yaml
dialect: postgresql
entities:
  Customer:
    mode: mapped
    table: Customers
    id: { column: CustomerID, generate: identity }
    columns:
      companyName: CompanyName
      contactName: ContactName
      place: { city: City, country: Country }
    ignore: [RowVersion]
  Order:
    mode: mapped
    table: Orders
    id: { column: OrderID, generate: identity }
    columns:
      customer: CustomerID
      employee: EmployeeID
      orderDate: { column: OrderDate, type: timestamp }
      shipCity: ShipCity
    softDelete: { column: CancelledAt, kind: timestamp, type: timestamp }
```

The entity itself stays in the feature file, as for any entity (`features/sales/sales.app.yaml`): its fields, labels, references and rules. The storage file only says where each field is stored.

- Names keep their letter case. `Customers` and `CustomerID` are quoted in every statement, so mixed-case names work on both databases.
- `schema` (PostgreSQL only) names a schema other than the connection's default.
- A column's physical `type` (for example `smallint`, or `timestamp` for a PostgreSQL column without time zone) is optional. `dialect` says which database the types describe.
- A `char(n)` (or `character(n)`) column of a mapped entity on PostgreSQL is read without its trailing spaces: the database pads a short value to `n` characters, and Karu hands back the value that was stored, so `ALFKI` stays `ALFKI` in the API, in display text, in filters, in the audit trail and in scenarios. Values are written as they are; the database pads them. This applies to mapped entities only and to PostgreSQL only (SQLite does not pad), and only to `char(n)` and `character(n)`, not to `varchar(n)` or `text`. A named SQL query reads the raw column, so it still returns the padding.

### Complete mappings

Every stored field, every part of a value-object field and every reference needs a column entry. Karu derives no column name for a mapped entity, so a field you forget is a load error (KARU716) naming it, and a typo is an error too. `karu validate` prints them. Columns you do not map stay out of Karu's way: list them under `ignore` and the check accepts them. An unmapped column that is `NOT NULL` and has no default is an error from the check, because Karu's inserts could never succeed.

### Keys

`id` is the one key column. The entity gets a field named `id` on it, so a record is `{ "id": 4, ... }` and the API is `/api/data/sales/Customer/4`.

| `generate` | Meaning |
|---|---|
| `identity` (default) | The column is an identity, serial or SQLite rowid. Karu leaves it out of the INSERT and reads the new key back. |
| `default` | The column has a default expression that fills it. The same in the INSERT. |
| `sequence: <name>` | PostgreSQL only: the key comes from `nextval` of that sequence. |
| `none` | Only for `readOnly` entities (KARU721), such as views. |

Keys and references are `long` inside Karu. Reads widen `smallint` and `integer` columns. Declare `type: smallint` or `type: integer` on an `id`, a reference or an `int` field when the column is narrow: Karu then refuses a value outside the range with 422 `outOfRange` before the database does, on both databases. Without a declared type the check warns when the live column is narrower than 64 bits.

### Uniqueness

A unique field of a mapped entity is checked by Karu before every insert and update: another live row with the same value gives 422 `unique`. Karu creates no index on a mapped table. A concurrent writer outside Karu can still slip a duplicate in between the check and the insert; the database's own unique constraint is the last guard, and its violation shows as a server error.

## Delete strategies

What a delete does depends on the entry. The same answers come from the API, scenarios and the UI.

| Entry | Delete does | Live rows |
|---|---|---|
| `softDelete: { column: is_deleted, kind: flag }` | Sets the flag to true; the row stays. | Flag is false **or null** (`IS NOT TRUE`), so a legacy null counts as live. |
| `softDelete: { column: CancelledAt, kind: timestamp }` | Stores the current time; the row stays. | Column is null. |
| `delete: hard` | Removes the row (children first for an aggregate, in one transaction). | All rows. |
| none (default) | 405 `deleteDisabled`; nothing is written. | All rows. |

Reads, joins, uniqueness checks, reference lookups and approvals all see only live rows. A hard delete that a database foreign key still blocks gives 409 `referenced`, and the audit trail records a hard delete with the values the row had. A soft delete of a record that live rows still reference is refused the same way as for managed entities. `hard` and `softDelete` cannot be combined (KARU724).

A `timestamp` column of a PostgreSQL table without time zone needs `type: timestamp` (on the soft-delete entry and on `datetime` fields): Karu then writes and reads UTC wall time. Karu does not convert local times, so if the legacy system stores local time the values show as UTC.

## Read-only entities and views

`readOnly: true` makes an entity read-only: the API answers a create, update or delete with 405 `readOnlyEntity` before it looks at permissions, nothing in the UI offers them, and loading fails (KARU723) if a command, handler, permission or form page tries to write it. Other entities can still reference it and show its display text. Use it for reference data such as `Employee`, and for every view.

Map a view like a table. Give it a key column that is unique in the view (`product_id` for `product_sales`); with a duplicated key the check warns and records are indistinguishable. The view's own filter is the view's business: Karu adds no live condition to an entity without a soft-delete entry.

## The check

Karu compares the mapping with the live schema in three places, all with the same rules:

- **`karu db verify <folder> [--datasource <name>]`** reads the schema and prints one line per finding. Use it in a deploy script or CI. Without errors it prints `mapped tables match the model`.
- **Startup** of the runtime. Errors stop the start with exit code 3 and print every error; warnings and notes go to the log.
- **`karu test`**, which builds the mapped tables of the model in a private SQLite database from the mapping (a fixture only) and runs the same check.

A broken copy of the sample prints:

```text
error Sales.Order Orders.ShipCity: Sales.Order: column ShipCity of Orders (field shipCity) does not exist
warning Sales.OrderItem order_items.order_id: Sales.OrderItem: reference order on column order_id of order_items has no foreign key to Orders
1 error(s) in the mapped tables of data source 'default'
```

Errors are a missing table, view or column, a column whose type family does not fit the field, a declared physical type that differs from the column, a missing key or soft-delete column, and an unmapped required column. Warnings are a column narrower than the model, a reference without a foreign key and a view key that may not be unique.

Text sorts by the column's own collation: SQLite compares bytes and a PostgreSQL column follows its collation. Declare `COLLATE "C"` on the PostgreSQL columns when the same order matters on both ([Databases](../host/databases.md#mapped-tables)).

## Migrations and mapped entities

Mapped tables are not in the migration snapshot and `karu migrate` never touches them. A model with only mapped entities needs no `migrations/` folder. A model that also has managed entities keeps its migrations as before. A table Karu created cannot become mapped by editing the entry: `karu migrations add` and `karu migrations check` refuse and name the entity. Change the table in the legacy database with that database's own tools, then update the mapping and run `karu db verify`.

## Development and sign-in

The sample declares the role `Clerk` and a development user, so start its runtime with `--environment Development` and sign in as `clerk.dev` with `POST /api/session` (see the sample README). A production deployment declares an identity provider as for any model ([Identity and sign-in](../host/identity.md)).

## What later changes add

`karu db import` is here (see [Import the model](#import-the-model)). Mapped entities still have single integer keys, so a table with a uuid, text or composite key is left out of the import. To keep Karu's own `karu_*` tables out of the legacy schema on PostgreSQL, set `platformSchema` on the data source ([Platform tables](../host/databases.md#keeping-them-in-their-own-schema)); the import does it for you. Planned next: text, uuid and assigned keys, and composite keys on tables that no other table references. When they arrive, the tables the import now leaves out are imported too. Until then, use a view to give such a table a single integer key, and map the view `readOnly`.

Not planned for now: tolerance for legacy value formats, and adopting a mapped table into managed mode. Declare a column with odd values as `string`, clean data with a reviewed SQL script, and keep the table mapped.
