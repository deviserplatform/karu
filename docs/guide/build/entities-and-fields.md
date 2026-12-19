# Entities and fields

Entities are the records your application stores: products, customers, orders. You declare them in the feature's
`<feature>.app.yaml` file under `entities:`, each with its fields. From this the platform creates the database
tables, the HTTP API and the default screens. This page covers field types and rules, references between entities,
value objects, child collections, computed fields and fields that are required or read-only only in some states. It
also explains the condition syntax that many other keys use.

## Declare an entity

An entity has a PascalCase name and a `fields` map. This is the `Brand` entity of the sample:

```yaml
entities:
  Brand:
    fields:
      name: { type: string, required: true, unique: true, max: 100 }
```

And the sample's `Product`, which shows most field kinds:

```yaml
entities:
  Product:
    fields:
      sku:            { type: string, required: true, unique: true, max: 32 }
      name:           { type: string, required: true, max: 200 }
      brand:          { ref: Brand, required: true }
      category:       { ref: Category, required: true }
      price:          { type: decimal, required: true, min: 0, precision: 12, scale: 2, readonlyWhen: { status: Active } }
      warrantyMonths: { type: int, required: true, min: 0, max: 120 }
      status:         { type: enum, required: true, values: [Draft, Active, Discontinued], default: Draft }
      premium:        { type: bool, computed: IsPremium, stored: true }
```

Every entity also gets two platform fields that you never declare:

- `id`, a 64-bit number the database generates, unless you declare another kind of id (see [Ids](#ids)). Declaring a field
  named `id` is an error.
- `deletedAt`, the time the record was deleted. Every delete is a soft delete: the row stays and is hidden from every
  list, query and lookup. Declaring a field named `deletedAt` is an error. See
  [ADR 0022](../../adr/0022-soft-delete.md).

The table is named `<feature>_<entity in snake_case>` and each column `<field in snake_case>`: `Product` in the
`catalogue` feature is the table `catalogue_product`, and `warrantyMonths` is the column `warranty_months`. You need
these names only when you write SQL queries (see [Queries and reports](queries-and-reports.md)).

Labels come from the names: `warrantyMonths` is shown as "Warranty months", and the list page of `Product` is titled
"Products". The model files have no keyword to override a label.

## Ids

Without an `id:` key an entity's id is a 64-bit number that the database generates, starting at 1. Add `id:` to the entity
to choose another kind. It sits next to `fields`, not inside it:

```yaml
entities:
  Shipper:
    id: uuid
    fields:
      name: { type: string, required: true, max: 100 }
  Region:
    id: { type: int, assigned: true }
    fields:
      name: { type: string, required: true, max: 100 }
  Territory:
    id: { type: string, assigned: true, max: 20 }
    fields:
      name: { type: string, required: true, max: 100 }
  Voucher:
    id: { type: uuid, assigned: true }
    fields:
      note: { type: string, max: 100 }
```

| Form | Id | Who gives it |
| --- | --- | --- |
| no `id:`, `id: int` or `id: { type: int }` | a whole number, 1 or more | the database (an identity column) |
| `id: uuid` | a uuid | the database, from a column default |
| `id: { type: uuid, assigned: true }` | a uuid | the client, on create |
| `id: { type: int, assigned: true }` | a whole number, 1 or more | the client, on create |
| `id: { type: string, assigned: true, max: 20 }` | non-empty text of at most `max` characters | the client, on create |

`id: int` is the same as leaving `id:` out: the model, the migrations and the API do not change. A string id must be
assigned and must declare `max`; `max` is allowed on a string id only. Karu does not make uuids itself. A generated uuid
comes from the database (`gen_random_uuid()` on PostgreSQL; on SQLite a version 4 uuid written by the column default).

**Assigned ids.** A client creates a record with an assigned id by sending the id in the body, for example
`POST /api/data/shop/Territory` with `{ "id": "EU/WEST,2", "name": "Western Europe" }`. The id is required and checked
like any other value: a wrong kind or a string longer than `max` is 422, and an id that already exists, deleted records
included, is 422 `unique` ("Territory EU/WEST,2 already exists."). An assigned id cannot be changed afterwards: an update
may repeat the stored id, and a different one is 422 `readOnly`. For a generated id, sending `id` is 422 `readOnly` as
before.

**JSON and URLs.** An integer id is a JSON number, as it always was. A uuid or string id is a JSON string, and so is every
reference to it. Uuids are lower case with hyphens (`3f2504e0-4f89-41d3-9a0c-0305e82c3301`); an upper-case uuid is 422 in a
body and 404 in a URL. An integer id has one spelling, so `/Product/007` is a 404, not product 7. Strings are used exactly as
written, with no trimming or case folding, so `b` and `B` are different records; escape `/`, `%` and `?` in a URL as `%2F`,
`%25` and `%3F`. Lists sort by id in byte order of the text on SQLite and PostgreSQL. SQL Server gives the same order, except that characters above U+FFFF sort before U+E000 to U+FFFF (see [Databases](../host/databases.md#sql-server)).

**References and conditions.** A reference to an entity with a uuid or string id holds that kind of id; its column has the
matching type. In a condition, an id or the id of a referenced entity takes a quoted literal of the same kind:

```yaml
entities:
  Shipper:
    id: uuid
    fields:
      name: { type: string, required: true, max: 100 }
  Territory:
    id: { type: string, assigned: true, max: 20 }
    fields:
      name: { type: string, required: true, max: 100 }
  Parcel:
    fields:
      shipper: { ref: Shipper, required: true }
      territory: { ref: Territory }
queries:
  ForShipper:
    from: Parcel
    select: [id]
    where: { shipper.id: "3f2504e0-4f89-41d3-9a0c-0305e82c3301" }
  ForTerritory:
    from: Parcel
    select: [id]
    where: { territory.id: "EU/WEST,2" }
```

An integer literal on a uuid or string id, a uuid that is not lower case, or text on an integer id is KARU322, as for any
other field of the wrong type.

**Child entities.** A child entity of an aggregate may declare `id: int` or `id: uuid`, but not an assigned id; see
[Children: aggregates](#children-aggregates).

**Not supported.** Ids of another type (`id: long` is a schema error that lists `int`, `uuid` and `string`), a key of
several fields, zero or negative integer ids, and changing the id of an entity that already has a table: the migration
tool refuses it, because converting the data needs a reviewed migration that Karu does not generate.

| Code | Message | At |
| --- | --- | --- |
| KARU341 | `A string id needs max, for example id: { type: string, assigned: true, max: 20 }.` | `id` |
| KARU341 | `A string id must be assigned: add assigned: true.` | `id`, or `assigned: false` |
| KARU341 | `max applies only to a string id.` | `max` |
| KARU341 | `Child entities cannot have assigned ids yet.` | `assigned` |

An entity that maps an existing table also declares its key column in the [storage file](../reference/model-files.md#the-storage-file);
the `generate` there has to fit the id declared here.

## Field types

Each field declares exactly one of `type`, `ref` or `value`.

| Type | Holds | Notes |
| --- | --- | --- |
| `string` | text | `min` and `max` are lengths. |
| `int` | whole number | `min` and `max` are values. |
| `decimal` | exact decimal number | `precision` (total digits, 1 to 28, default 15) and `scale` (digits after the point, default 2). |
| `bool` | true or false | |
| `date` | calendar date | |
| `datetime` | date and time, in UTC | |
| `enum` | one of a fixed list of values | needs `values`; may have a `default`. |
| `ref: <Entity>` | a link to another record | see [References](#references). |
| `value: <ValueObject>` | a group of fields such as an address | see [Value objects](#value-objects). |

## Field keys

| Key | Applies to | Meaning |
| --- | --- | --- |
| `required` | all | The field must have a value. Default `false`. |
| `unique` | typed fields | No two live records share the value. Deleted records do not count. Not for `ref` or `value` fields. |
| `min`, `max` | string, int, decimal | Length for strings, value for numbers. |
| `values` | enum | The allowed values, PascalCase. |
| `default` | enum | The value of a new record; one of `values`. Other types take no default. |
| `precision`, `scale` | decimal | Digits in total and after the point. |
| `computed`, `stored` | typed fields | The value is calculated by C# code. See [Computed fields](#computed-fields). |
| `requiredWhen` | entity fields | Required only while a condition holds. See [Field conditions](#field-conditions). |
| `readonlyWhen` | entity fields | Cannot be changed while a condition holds. See [Field conditions](#field-conditions). |
| `renamedFrom` | typed, ref and value fields | The field's previous name, so the migration renames the column and keeps the data. See [Migrations](migrations.md). |

A misspelt key is an error (KARU201) at that key that lists the allowed keys. For example `maxLength: 32` is refused,
and the list in the message shows that the key is `max`.

## Named types and short fields

When the same kind of field appears again and again, such as an amount of money or a tax class, declare it once
under `types:` and use it by name. Simple fields can also be written on one line, as just a name.

```yaml
types:
  Money:    { type: decimal, precision: 12, scale: 2, min: 0 }
  Quantity: { type: int, min: 1, max: 1000000 }

entities:
  Order:
    fields:
      customer: Customers.Customer       # a required reference
      shipping: Customers.Address        # a required value field
      placedAt: datetime                 # a required datetime
      total:    Money                    # a required decimal(12, 2), at least 0
      discount: Money?                   # the same, optional
      taxClass: { type: Tax.TaxClass, default: Reduced }
      replaces: Order?                   # an optional reference
```

**Types.** A type has a PascalCase name, a built-in `type` and the keys of that type: `min`, `max`, `values`,
`precision`, `scale`, and `default` for enums. It cannot be a reference, a value object or another type, and it holds
no per-field keys such as `required` or `unique`. Use a type of another feature with its feature name:
`type: Tax.TaxClass`.

**Application-wide types.** A type that belongs to no feature, such as money, goes under `types:` in `app.yaml`, with
the same keys. Every feature uses it by its bare name (`total: Money`), with no feature prefix. A bare name is looked
up in the feature's own types first, then in `app.yaml`; a feature may not declare a type, entity or value object
with the name of an application type (KARU331). See [Model style](model-style.md#application-wide-types).

**Using a type.** `type: Money` gives the field every key of the type. At the field you may:

- add per-field keys: `required`, `unique`, `renamedFrom`, `computed`, `stored`, `requiredWhen`, `readonlyWhen`;
- narrow `min` or `max`, for example `{ type: Money, min: 0.01 }`;
- choose another enum `default`.

`values`, `precision` and `scale` are fixed by the type, so declaring them at the field is an error (KARU330), even
with the same value. A `min` below or a `max` above the type's is also KARU330.

**Short fields.** A field, command input or value-object part may be a single name:

| Short field | Means |
| --- | --- |
| `string`, `int`, `decimal`, `bool`, `date`, `datetime` | `{ type: <name>, required: true }` |
| `Money` (a type) | `{ type: Money, required: true }` |
| `Customer`, `Customers.Customer` (an entity) | `{ ref: <name>, required: true }` |
| `Address`, `Customers.Address` (a value object) | `{ value: <name>, required: true }` |

A short field is **required**. Add `?` to make it optional: `order: Order?`. The long form keeps `required: false` as
its default, so `{ type: string }` is still optional. `enum` has no short form, because an enum needs its values: use
a type or the long form. Value-object parts take built-in types and types only.

The platform turns short and typed fields into the long form before checking anything else. The tables, the API and
the screens are the same either way, so you can switch a model between the forms without a migration. `karu fmt`
writes every field that can be short in the short form ([Model style](model-style.md)).

| Code | Error |
| --- | --- |
| KARU329 | The name is not a built-in type, a type, an entity or a value object of the feature. The message suggests a close name. |
| KARU330 | A field changes a key its type fixes, or widens the type's `min` or `max`. |
| KARU331 | A type has the name of an entity or value object of the same feature, or a feature type, entity or value object has the name of an application type in `app.yaml`, so a short field could mean either. |

## References

A reference field points to a record of another entity. Write `ref:` with the entity's name instead of `type:`:

```yaml
  Category:
    fields:
      name:   { type: string, required: true, unique: true, max: 100 }
      parent: { ref: Category }
```

- A plain name means an entity of the same feature. For an entity of another feature, qualify it:
  `customer: { ref: Customers.Customer, required: true }`.
- An entity may refer to itself, as `parent` does above.
- A reference field takes only `required` (and `renamedFrom`). `unique`, `min`, `max` and the other typed keys are
  errors.
- The column is `<field>_id` (`brand_id`) with a foreign key to the target table.
- The API sends a reference as the target's id and returns it as `{ "id": 3, "display": "Lumina" }`.
- The server checks that the id belongs to a live record of the target entity.
- A record that live records still refer to cannot be deleted: the delete is refused with a message such as
  "Brand Lumina is used by 1 Products."

The display text of a record is the value of its `name` field if the entity has a string field `name`, otherwise its
first string field (a computed field that is not stored is skipped), otherwise its id. Pickers, lists and links show
this text. There is no keyword to choose another field, so put the field you want shown first, or call it `name`.

Query paths follow references with a dot: `brand.name` is the name of the product's brand. See
[Queries and reports](queries-and-reports.md).

### Reference conditions

`refWhen` restricts which records a reference may be set to. It is a condition on the target's fields and reference
paths, written like a query's `where` ([Writing conditions](#writing-conditions)):

```yaml
  CartLine:
    fields:
      product:  { ref: Catalogue.Product, required: true, refWhen: { status: Active } }
      quantity: { type: int, required: true, min: 1 }
```

- The condition is checked when the reference is set or changed: on a create, on an update that changes it, on a new
  or re-linked child item, on the item a collection command adds, and on a handler's change. A reference that stays
  the same is not checked again, so a product discontinued after it was put in a cart does not block the cart.
- The checks run in this order: the target is live, the caller may see it (for an owned target), then `refWhen`.
- A target that does not match is 422 `reference` at the field (`lines[1].product` for an item, `product` for a
  collection command's input): "Product 4 is not available.". The message names the id only, never the record.
- Trusted platform code is checked too, because the condition is a business rule. A handler's nested create of a line
  for a discontinued product fails the request with a `handler` error carrying the same message. A handler's own change
  of a reference is answered as 422 `reference` at the field.
- A null reference is not checked; `required` covers it.
- The condition takes no parameters, and it is not available on command inputs.

| Code | Error |
| --- | --- |
| KARU340 | `refWhen` is on a field that is not a reference, on a snapshot or on a command input; it uses a parameter; or a path or value does not fit the target. |

## Snapshots

A snapshot field copies a value from a referenced record when the reference is set, and keeps it after that. An
order line keeps the product's SKU, name, price and tax class as they were when it was ordered, so later catalogue
changes do not rewrite past orders:

```yaml
  OrderLine:
    fields:
      product:   { ref: Catalogue.Product, required: true, refWhen: { status: Active } }
      quantity:  { type: int, required: true, min: 1 }
      sku:       { snapshot: product.sku }
      name:      { snapshot: product.name }
      unitPrice: { snapshot: product.price }
      taxClass:  { snapshot: product.category.taxClass }
```

- The path starts at a reference field of the same entity (not a child's owner reference), may follow further
  references, and ends at a stored field or a value-object part (`customer.billing.city`). It cannot end at a
  reference, a whole value field, `id`, `deletedAt` or a computed field that is not stored.
- The field takes the type and constraints of the field at the end of the path: `max`, `min`, `values`, `precision`
  and `scale`, and the named type, so `taxClass` above is a `Tax.TaxClass`. It does not take `unique`, `default` or
  conditions. It is required when the first reference, every reference on the path and the source field are required.
- A snapshot field takes only `renamedFrom`. `type`, `required` or any other key is an error.
- It is an ordinary column. Turning `sku: { type: string, max: 40, required: true }` into `sku: { snapshot: product.sku }`
  needs no migration when the source has the same type.

**When the value is copied.** The platform copies the value in the save transaction, right after the reference
checks and before stored calculations, `requiredWhen`, rules and the handler, so they all see it:
- on a create (a null reference gives null);
- on an update that changes the reference;
- for a new child item, or one whose reference changes, in a submitted collection, a collection command or a
  handler's replaced collection;
- when a handler changes the reference; the record is then recalculated as usual.

Every other save keeps the stored value, and that is what rules and handlers see. A product whose price changes later
leaves the order lines as they are. The value is not copied again when the source changes; use a query path
(`product.price`) for the current value.

**Read-only.** A body that sends a snapshot field gets 422 `readOnly`: "Unit price is copied from Product and cannot
be set.". Trusted platform code (a handler's nested write and its own changes, a subscriber, a completion) may send a
snapshot value in the same write that sets the reference. That value is checked with the field's rules and kept
instead of the copy, per field. This is how a replacement order keeps the old order's prices. Trusted code that
sends a snapshot without changing its reference must send the stored value: an equal value is ignored, so a handler
may send its lines back unchanged, and any other value fails the handler.

In UI metadata a snapshot field is read-only on detail pages and in child grids, and left out of create pages.
Generated typed accessors use the source field's C# type, and a snapshot of an enum shares the source's enum.

Use a handler instead when the value depends on more than the reference, such as a tax rate that depends on the
shipping country as well as the product's tax class.

| Code | Error |
| --- | --- |
| KARU339 | A snapshot path does not start at a reference of the entity, goes through a field that is not a reference, or does not end at a stored field or value-object part (the message suggests a close name); a snapshot declares a key other than `renamedFrom`; it is a command input, a `sets` target, an ownership `field` or a collection `key`; or snapshots lead back to themselves. |

## Value objects

A value object is a named group of fields that several entities can hold as one field, such as an address. Declare
it under `valueObjects:` in the same file and use it with `value:`:

```yaml
valueObjects:
  Address:
    fields:
      line1:      { type: string, required: true, max: 120 }
      line2:      { type: string, max: 120 }
      city:       { type: string, required: true, max: 80 }
      postalCode: { type: string, required: true, max: 20 }
      country:    { type: string, required: true, min: 2, max: 2 }

entities:
  Customer:
    fields:
      billing: { value: Address, required: true }
```

- Parts are plain typed fields: `type`, `required`, `min`, `max`, `values`, `precision`, `scale`, an enum `default`
  and `renamedFrom`. A part cannot be a reference, another value object, computed or unique.
- A part's `required` applies when the value field holds a value. If the value field itself is optional, it may be
  left empty as a whole.
- Each part is stored as its own column, `<field>_<part>`: `billing_line1`, `billing_city`, and so on.
- The API sends and returns the value field as a nested object: `"billing": { "line1": "Main St 1", "city": "Berlin", ... }`.
- In queries, grid columns, filters and views, use a part path such as `billing.city`. A path that ends at
  `billing` itself is an error.
- A value field cannot be `unique`, cannot be a command input or event field, and is never a record's display text.
- Use a value object of another feature with `value: Customers.Address`.

## Children: aggregates

Some records belong to one parent and make no sense alone, such as the addresses of a customer or the lines of an
order. Mark the parent with `aggregate: true` and list its child collections under `children`:

```yaml
entities:
  Customer:
    aggregate: true
    fields:
      number:      { type: string, required: true, unique: true, max: 20 }
      name:        { type: string, required: true, max: 200 }
      status:      { type: enum, required: true, values: [Active, Blocked], default: Active }
    children:
      addresses: { entity: CustomerAddress, readonlyWhen: { status: Blocked } }

  CustomerAddress:
    fields:
      label:     { type: string, required: true, max: 40 }
      address:   { value: Address, required: true }
      preferred: { type: bool }
```

A collection is either the child entity's name (`addresses: CustomerAddress`) or `{ entity, readonlyWhen, key }`. The
`readonlyWhen` condition is on the parent's fields: while it holds, the collection cannot be changed.

`key` names the child field that identifies an item in its collection, such as the product of an order line:

```yaml
    children:
      lines: { entity: OrderLine, key: product }
```

Two live items of one parent never share a key value. Every save that proposes the collection refuses a second item
with a key that is already used, with 422 `duplicateKey` at that item (`lines[1].product`): a create or update through
the data API, a handler's `SetChildren` (there it is an extension failure) and a collection command. The key must be a
required, non-computed field of type `ref`, `string`, `int`, `enum` or `date`, and not the owner field (KARU337). There
is no database index: the check runs on the whole proposed collection before the write. A key lets
[collection commands](commands-and-states.md#collection-commands) find an item.

How children behave:

- They are read and saved only with their parent. Reading a customer returns its `addresses` array; saving a
  customer with an `addresses` array replaces the collection: items with an `id` are updated, items without an `id`
  are added, and children left out are deleted. Leaving the `addresses` key out keeps the children unchanged.
- The parent and all its children are checked first and written in one transaction. An error anywhere stores nothing.
- Deleting the parent deletes its children too.
- The child table gets an owner column named after the parent (`customer_id`).
- The web UI shows the collection as a grid on the parent's form. Child entities get no pages of their own.

Restrictions: the child must be an entity of the same feature, belong to one collection only, and not be an
aggregate itself. A child cannot be the target of a `ref`, the `from` of a query, the entity of a command, approval,
state machine, permission entry or UI page, and cannot declare its own `readonlyWhen`. Its fields cannot use
`requiredWhen` or `readonlyWhen` (KARU319). A child may declare `rules` and computed fields.

Command handlers work with children through the root. The handler's record carries every collection:
`record.Children("addresses")`. A handler replaces a collection with
`HandlerResult.Ok.SetChildren("addresses", items)`, using the same replace semantics as a save. Handler data creates a
root together with its collections. See [Extensions: Child collections in handlers](extensions.md#child-collections-in-handlers).

## Computed fields

A computed field holds a value calculated by C# code. You declare it in YAML and a developer implements the
calculation (see [Extensions](extensions.md)). The calculation is a contract of kind `calculation`; its `input` is the
entity and its `output` must equal the field's type:

```yaml
entities:
  Product:
    fields:
      premium: { type: bool, computed: IsPremium, stored: true }

contracts:
  IsPremium: { kind: calculation, input: Product, output: bool }
```

| | `stored: true` | not stored |
| --- | --- | --- |
| Column | yes | no |
| Calculated | on every save of the record (create, update, any command) | each time the record is read |
| Usable in queries, conditions, user filters, views, grid columns | yes | no (KARU907) |

Points to know:

- A computed field is read-only and never required. It may declare only `type`, `computed`, `stored`, `precision`
  and `scale` for decimals, and `renamedFrom` when stored. Anything else is KARU903.
- `computed` must name a calculation whose input is this entity and whose output is the field's type (KARU902).
- A stored value changes only when its own record is saved. If the calculation reads another record (for example the
  brand) and that record changes, the stored value stays as it was until the product is saved again.
- When you add a stored field to an entity that already has rows, those rows hold no value until they are next
  saved. A scheduled job can save them for you; the sample's nightly `RefreshPremiumFlags` job does this (see
  [Connectors and jobs](connectors-and-jobs.md)).
- Clients cannot send a computed field. The API refuses it with "Premium is calculated and cannot be set."

## Field conditions

`requiredWhen` makes a field required only while a condition holds. `readonlyWhen` on a field stops it from being
changed while a condition holds. The server enforces both on every write; the web UI only reflects them.

```yaml
  Customer:
    fields:
      segment:   { type: enum, values: [Consumer, Business], default: Consumer }
      taxNumber: { type: string, max: 30, requiredWhen: { segment: Business } }

  Product:
    fields:
      price: { type: decimal, required: true, min: 0, precision: 12, scale: 2, readonlyWhen: { status: Active } }
```

- `requiredWhen` is evaluated on the record as it would be stored, on create, update and after a command. It may use
  the entity's own fields and value-object parts only, not paths through references (KARU324).
- A field `readonlyWhen` is evaluated on the stored record and affects plain updates only. Sending the stored value or
  leaving the field out is fine; a different value is refused with "Price of Product OLED TV cannot be changed now."
  Commands may still change the field: the sample's `RepriceProduct` changes the price of an active product.
- Neither key is allowed on command inputs, computed fields or fields of child entities, `requiredWhen` is not
  allowed next to `required: true`, and `readonlyWhen` is not allowed on a state field (KARU319). A state field
  already changes only through commands.

To make a whole record read-only, put `readonlyWhen` on the entity instead (see
[Commands and states](commands-and-states.md#read-only-records)).

## Writing conditions

Conditions appear in `requiredWhen`, `readonlyWhen`, a command's `availableWhen`, a query's `where`, an approval
step's `when` and a list page's views. They all use the same structured form; there are no expressions or scripts
(see [ADR 0002](../../adr/0002-structured-conditions.md)).

| Form | Example | Meaning |
| --- | --- | --- |
| Shorthand | `{ status: Draft }` | `status` equals `Draft`. |
| Shorthand list | `{ status: [Draft, Submitted] }` | `status` is one of the values. |
| Shorthand, several keys | `{ status: Active, premium: true }` | All must hold. |
| Comparison | `{ field: price, op: ge, value: 1000 }` | Compare a field with a value. |
| List | `{ field: status, op: in, value: [Draft, Active] }` | Same as the shorthand list. |
| Empty | `{ field: shipTo, op: isNull }` | The field has no value. |
| `all` | `{ all: [ <condition>, <condition> ] }` | Every condition holds. |
| `any` | `{ any: [ <condition>, <condition> ] }` | At least one holds. |
| `not` | `{ not: <condition> }` | The condition does not hold. |

Operators: `eq`, `ne`, `lt`, `le`, `gt`, `ge`, `contains`, `startsWith`, `in` and `isNull`. `contains` and
`startsWith` ignore the case of ASCII letters. `ne` and `not` never match an empty field. A value cannot be `null`;
use `op: isNull`, and wrap it in `not:` for "has a value". Fields may be paths through references (`brand.name`)
where the key allows it.

Values are checked when the model loads: an enum value must be one of the declared values, numbers must be numbers,
and a misspelt field gets a "did you mean" hint. For example:

```yaml
    where:
      all:
        - { status: [Draft, Submitted] }
        - not: { field: shipTo, op: isNull }
        - any:
            - { field: number, op: startsWith, value: 'WEB-' }
            - { field: total, op: gt, value: 100 }
```

## Next steps

- Add lifecycles, commands and permissions: [Commands and states](commands-and-states.md).
- List and report on your records: [Queries and reports](queries-and-reports.md).
- Write the C# for calculations and rules: [Extensions](extensions.md).
- Turn model changes into database changes: [Migrations](migrations.md).
