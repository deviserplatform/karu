# Existing databases

Most Karu applications start from YAML and let Karu create the tables. This page is for the other case: the database already exists, other systems read and write it, and you want Karu to put an API and a web app on top of it without changing a table. You tell Karu where each entity lives in a small storage file. Karu then reads and writes those tables, checks them against the live database before it serves anything, and never creates, alters or drops them.

The examples come from `samples/legacy-orders`, an order system with mixed-case table names, narrow keys, a flag and a timestamp for deleted rows, and a view. Its [README](../../../samples/legacy-orders/README.md) has the commands to run it.

## When to map

Map an entity when its table exists and you cannot or should not move it. Keep an entity managed (the default) when Karu may own the table: managed tables get the platform `id` and `deletedAt` columns, migrations and a partial unique index per unique field. One feature may mix both, and a managed entity may reference a mapped one (its foreign key points at the mapped table's schema, name and key column).

A mapped entity needs a single integer key column. Text, uuid and composite keys are not supported yet.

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

Mapped entities have single integer keys. To keep Karu's own `karu_*` tables out of the legacy schema on PostgreSQL, set `platformSchema` on the data source ([Platform tables](../host/databases.md#keeping-them-in-their-own-schema)). Planned next: `karu db import`, which writes the mapping from the database; text, uuid and assigned keys; and composite keys on tables that no other table references. Until then, use a view to give such a table a single integer key, and map the view `readOnly`.

Not planned for now: tolerance for legacy value formats, and adopting a mapped table into managed mode. Declare a column with odd values as `string`, clean data with a reviewed SQL script, and keep the table mapped.
