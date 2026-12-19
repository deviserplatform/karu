# Existing databases

Most Karu applications start from YAML and let Karu create the tables. This page is for the other case: the database already exists, other systems read and write it, and you want Karu to put an API and a web app on top of it without changing a table. You tell Karu where each entity lives in a small storage file. Karu then reads and writes those tables, checks them against the live database before it serves anything, and never creates, alters or drops them.

The examples come from `samples/legacy-orders`, an order system with mixed-case table names, narrow keys, a flag and a timestamp for deleted rows, and a view. Its [README](../../../samples/legacy-orders/README.md) has the commands to run it.

## When to map

Map an entity when its table exists and you cannot or should not move it. Keep an entity managed (the default) when Karu may own the table: managed tables get the platform `id` and `deletedAt` columns, migrations and a partial unique index per unique field. One feature may mix both, and a managed entity may reference a mapped one (its foreign key points at the mapped table's schema, name and key column).

A mapped entity needs a key: one column holding an integer, a uuid or text, or two or more columns on a table that no other table references (see [Keys](#keys)).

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
warning: shippers.shipper_id: review max of the string key shipper_id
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
warning: shippers.shipper_id: review max of the string key shipper_id
wrote features/sales/sales.app.yaml
wrote infra/storage/sales.yaml
wrote app.yaml
imported 9 of 9 tables and views into feature sales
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
- A **text key without a length** (`TEXT`, `text`) becomes a string key with `max: 255` and a warning, `review max of the string key tag`: the database has no limit to copy, so check the number against your data. A key with a length (`varchar(20)`, `char(2)`) takes it as `max`.
- A **table whose key is a timestamp** (or another type Karu cannot use as a key) is left out with a warning, for example `warning: ticks.at: timestamp key 'at' (type 'TIMESTAMP') cannot be mapped; the table is left out`.
- A **floating-point column** becomes a decimal (`decimal(15, 2)` here). Check the precision and scale against your data.
- A **table name or column name** that is not a usable entity or field name is changed, with a warning that says what it was changed to (a leading digit, a name already taken, the reserved names `id` and `deletedAt`).
- `--tables <pattern>` limits the import to matching tables and views (`*` and `?`, case-sensitive; repeat the option to add patterns). A pattern that matches nothing is a warning: `warning: invoice*: no table or view matches this pattern`. When nothing at all is selected the command prints `no table or view was selected from data source 'default'`, writes nothing and exits 1.

### What import writes

- **Names.** Entities and fields are named from the table and column names (`order_items` becomes `OrderItems`, `CompanyName` becomes `companyName`, `CustomerID` becomes the reference `customer`). The physical names stay in the storage file, with their letter case.
- **Keys and references.** The one key column becomes `id:` on the entity, and its generation goes to the storage file. These are the mappings:

  | Key column | Entity `id:` | Storage `id` |
  |---|---|---|
  | integer, identity, serial or rowid | (none: the default integer id) | `generate: identity` |
  | integer whose default calls a function (a sequence, an expression) | (none) | `generate: default` |
  | integer with a constant default or none | `id: { type: int, assigned: true }` | no `generate` |
  | uuid (PostgreSQL) whose default calls a function, such as `gen_random_uuid()` | `id: uuid` | `generate: default` |
  | uuid (PostgreSQL) without such a default | `id: { type: uuid, assigned: true }` | no `generate` |
  | text (`text`, `varchar(n)`, `char(n)`; SQLite `TEXT`, `VARCHAR(n)`, `CHAR(n)`) | `id: { type: string, assigned: true, max: <n> }` | no `generate` |

  An assigned key is writable: a client sends it on create (see [Keys](#keys)). A foreign key to an imported table becomes a reference of the target's key type (`customer: Customers`, `employee: Employees?` when the column is nullable, `shipper: Shippers?` for a uuid key). A table that has no primary key but a unique, non-null integer column uses that column and is imported `readOnly`, with a warning.
- **A composite primary key.** A table whose primary key has several columns is imported with `key: [...]` on the entity, in the order of the key columns, and no `id` entry in the storage file; each key column is an ordinary field and column. A foreign key among the key columns becomes a reference (`key: [order, product]` for `order_details`), any other key column a plain field (`key: [orderId, productId]` when the targets are not imported). A key part must be an integer, a uuid or text column; a table with another kind of key part is left out with a warning. See [Keys](#composite-keys).
  - **Referenced composite keys.** A composite key that another imported table's foreign key points at cannot be referenced yet. The table is imported `readOnly` with a warning, and the referencing table gets plain fields instead of a reference.
- **A table whose key Karu cannot use** (a key of another type such as a timestamp or a decimal, or no column that identifies one row) is left out and a warning says why, for example `warning: ticks.at: timestamp key 'at' (type 'TIMESTAMP') cannot be mapped; the table is left out`. Such a table is still counted in the `m` of `imported <n> of <m> tables and views`.
- **SQLite has no uuid column type.** A `TEXT` key is imported as a string key, even when its default writes a uuid, so the `shippers` table of the sample imports as `id: { type: string, assigned: true, max: 255 }` on SQLite and as `id: uuid` with `generate: default` on PostgreSQL. To get the uuid key on SQLite, change the entity to `id: uuid` and the storage entry to `generate: default` by hand, as `samples/legacy-orders` does.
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

- Names keep their letter case. `Customers` and `CustomerID` are quoted in every statement, so mixed-case names work on every database.
- `schema` (PostgreSQL and SQL Server) names a schema other than the connection's default.
- A column's physical `type` (for example `smallint`, or `timestamp` for a PostgreSQL column without time zone) is optional. `dialect` says which database the types describe.
- A `char(n)` (or `character(n)`) column of a mapped entity on PostgreSQL is read without its trailing spaces: the database pads a short value to `n` characters, and Karu hands back the value that was stored, so `ALFKI` stays `ALFKI` in the API, in display text, in filters, in the audit trail and in scenarios. Values are written as they are; the database pads them. This applies to mapped entities only and to PostgreSQL only (SQLite does not pad), and only to `char(n)` and `character(n)`, not to `varchar(n)` or `text`. A named SQL query reads the raw column, so it still returns the padding.

### Complete mappings

Every stored field, every part of a value-object field and every reference needs a column entry. Karu derives no column name for a mapped entity, so a field you forget is a load error (KARU716) naming it, and a typo is an error too. `karu validate` prints them. Columns you do not map stay out of Karu's way: list them under `ignore` and the check accepts them. An unmapped column that is `NOT NULL` and has no default is an error from the check, because Karu's inserts could never succeed.

### Keys

`id` is the one key column. The entity gets a field named `id` on it, so a record is `{ "id": 4, ... }` and the API is `/api/data/sales/Customer/4`. What kind of key it is comes from the entity's `id:` in the feature file; where it lives and who generates it comes from `id` in the storage file. Without `id:` the key is an integer.

```yaml
# features/sales/sales.app.yaml
entities:
  Shipper:
    id: uuid
    fields:
      companyName: { type: string, required: true, max: 40 }
      phone: { type: string, max: 24 }

  Territory:
    id: { type: string, assigned: true, max: 20 }
    fields:
      description: { type: string, required: true, max: 60 }
      shipper: Shipper?
```

```yaml
# infra/storage/sales.yaml
  Shipper:
    mode: mapped
    table: shippers
    id: { column: shipper_id, generate: default }
    columns:
      companyName: company_name
      phone: phone
    delete: hard
  Territory:
    mode: mapped
    table: territories
    id: { column: TerritoryCode, generate: none }
    columns:
      description: description
      shipper: shipper_id
    delete: hard
```

| `generate` | Meaning |
|---|---|
| `identity` (default for an integer id) | The column is an identity, serial or SQLite rowid. Karu leaves it out of the INSERT and reads the new key back. |
| `default` (default for a generated uuid id) | The column has a default expression that fills it. The same in the INSERT. |
| `sequence: <name>` | PostgreSQL and SQL Server: the key comes from that sequence (`nextval` on PostgreSQL, `NEXT VALUE FOR` on SQL Server). |
| `none` (default for an assigned id) | The application gives the key. The form for an `id:` with `assigned: true`, and for a `readOnly` entity such as a view (KARU721 otherwise). |

The pairing is checked when the model loads: an assigned id with `generate: default`, or a generated one with `generate: none`, is KARU721 with the message of [Model files](../reference/model-files.md#the-storage-file).

- **Integer keys** are `long` inside Karu and a JSON number in the API. Reads widen `smallint` and `integer` columns. Declare `type: smallint` or `type: integer` on an `id`, a reference or an `int` field when the column is narrow: Karu then refuses a value outside the range with 422 `outOfRange` before the database does, on both databases. Without a declared type the check warns when the live column is narrower than 64 bits. An assigned integer key must be 1 or more.
- **Uuid keys** are a JSON string in lower case with hyphens. On PostgreSQL the column is `uuid`. On SQLite it is `TEXT`, and Karu writes and reads the lower-case text. A generated uuid on SQLite needs a column default that fills it (the fixture uses the expression Karu writes for managed tables). SQLite compares text exactly: a legacy row that stores the uuid in upper case is listed in lower case, but it cannot be opened by its key, so store uuids in lower case.
- **String keys** are used exactly as written: no trimming and no case folding, so `b` and `B` are two records. `max` is a number of characters and is checked on create (422 `maxLength`). A key may hold `/`, `,`, `+` and `%` (`EU/WEST,2`, `A+B %` in the sample); a client escapes them in a URL (`/api/data/sales/Territory/EU%2FWEST%2C2`). Lists sort in byte order on both databases: Karu sorts string keys with `COLLATE "C"` on PostgreSQL, and SQLite compares bytes.
- **`char(n)` keys** (`character(n)` on PostgreSQL) are read without the padding the database adds, as `char(n)` fields are, so a `char(8)` key stored as `ALFKI   ` is `ALFKI` in the API and in references. The import writes `max: n` for it.
- **Assigned keys** are sent in the create body (`{ "id": "N/1,X", "description": "North one" }`) and cannot be changed afterwards. A key that already exists is 422 `unique`. A generated key sent in a body is 422 `readOnly`. [Entities and fields](entities-and-fields.md#ids) lists every message.
- **References** to a uuid or string key hold that kind of key, and their column must have the same type as the target's key.
- **Composite keys** are described [below](#composite-keys).

#### Composite keys

A table whose primary key has two or more columns, such as `order_details (order_id, product_id)`, is mapped with `key:` instead of `id:`. The key fields are ordinary fields of the entity, listed in the order of the key; the storage file has no `id` entry, and each key field has a normal column entry. The sample's `OrderDetail` is a child of `Order`:

```yaml
# features/sales/sales.app.yaml
entities:
  Order:
    aggregate: true
    fields:
      customer: Customer
      employee: Employee?
      orderDate: datetime
      shipCity: { type: string, max: 30 }
    children:
      details: OrderDetail

  OrderDetail:
    key: [order, product]
    fields:
      order: Order
      product: Product
      quantity: { type: int, required: true, min: 1 }
```

```yaml
# infra/storage/sales.yaml
  OrderDetail:
    mode: mapped
    table: order_details
    columns:
      order: order_id
      product: product_id
      quantity: quantity
    softDelete: { column: removed_at, kind: timestamp, type: timestamp }
```

- **Key parts** are integer, uuid or string fields, or references to an entity with a single key. Every part is given by the client on create and cannot be changed afterwards (422 `readOnly`). An entity declares `id:` or `key:`, not both (KARU342).
- **A composite-keyed entity is a leaf.** No other entity references it, it owns no children, and it takes no approval rules. It is either a root of its own or, as here, a child of a single-key root, where the key part that references the root is the owner.
- **In the API** a record has no `id`. A child such as `OrderDetail` is saved and read through its root: `GET /api/data/sales/Order/1` answers `"details":[{"product":{"id":1,"display":"Chai"},"quantity":2},{"product":{"id":2,"display":"Chang"},"quantity":1}]`, and a `PUT` of the order with a `details` array adds the lines it names, updates the ones it repeats and removes the ones it leaves out, each line matched by both key columns. Asking for `/api/data/sales/OrderDetail/1,2` directly answers 404 `sales/OrderDetail is read through sales/Order.`
- **The check** requires the table's primary key, or a unique index, to cover exactly the key columns in the key's order. With the primary key dropped from `order_details`, `karu db verify` prints:

  ```text
  error Sales.OrderDetail order_details.order_id: Sales.OrderDetail: key columns (order_id, product_id) of order_details do not identify one row; they are neither the primary key nor covered by a unique index in that order; the table has no primary key and no unique index
  1 error(s) in the mapped tables of data source 'default'
  ```

- **Import.** A composite primary key that no other table references is imported as `key:`. Importing only `order_details` from the sample fixture (`karu db import <folder> --datasource default --feature sales --tables order_details`) prints

  ```text
  warning: order_details.order_id: foreign key is not a reference: target `Orders` is not imported
  warning: order_details.product_id: foreign key is not a reference: target `products` is not imported
  wrote features/sales/sales.app.yaml
  wrote infra/storage/sales.yaml
  wrote app.yaml
  imported 1 of 10 tables and views into feature sales
  ```

  and writes

  ```yaml
  # features/sales/sales.app.yaml
  entities:
    OrderDetails:
      key: [orderId, productId]
      fields:
        orderId: int
        productId: int
        quantity: int
        removedAt: datetime?
  ```

  Import all of the fixture and the foreign keys become references: `key: [order, product]` with `order: Orders` and `product: Products`. When another table has a foreign key to a composite key (here a `detail_notes` table with a foreign key to `order_details (order_id, product_id)`), the import cannot make that a reference and says so:

  ```text
  warning: detail_notes.order_id: foreign key is not a reference: target `order_details` has the composite key (order_id, product_id), which cannot be referenced yet
  warning: detail_notes.product_id: foreign key is not a reference: target `order_details` has the composite key (order_id, product_id), which cannot be referenced yet
  warning: order_details: composite key (order_id, product_id) cannot be referenced yet and is referenced by detail_notes; the entity is read-only
  ```

  The referenced table is written with `readOnly: true`, and `detail_notes` keeps `orderId` and `productId` as plain `int` fields.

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

`karu db import` is here (see [Import the model](#import-the-model)), and mapped entities may have integer, uuid and text keys, generated or assigned, or a composite key (see [Keys](#keys)). To keep Karu's own `karu_*` tables out of the legacy schema on PostgreSQL, set `platformSchema` on the data source ([Platform tables](../host/databases.md#keeping-them-in-their-own-schema)); the import does it for you. Composite keys on tables that no other table references are mapped too (see [Composite keys](#composite-keys)). A composite key that another table references cannot be referenced yet: use a view that gives the table a single key and map the view `readOnly`.

Not planned for now: tolerance for legacy value formats (for example upper-case uuids on SQLite), and adopting a mapped table into managed mode. Declare a column with odd values as `string`, clean data with a reviewed SQL script, and keep the table mapped.
