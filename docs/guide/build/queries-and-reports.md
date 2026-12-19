# Queries and reports

A named query is a read-only list of records that you declare in YAML: which entity, which fields, which rows and in
what order. List pages show queries, scheduled jobs read them, and clients can call them over the API. When YAML is
not enough (grouping, counting, sums), a developer writes a SQL query in a `.sql` file per database, and a report page
shows the result. Both kinds live under `queries:` in the feature's `.app.yaml` file.

## A YAML query

```yaml
queries:
  ActiveProducts:
    from: Product
    select: [sku, name, brand.name, category.name, price, status]
    where: { status: Active }
    orderBy: [name]
```

| Key | Meaning |
| --- | --- |
| `from` | The entity to read: `Product`, or `Feature.Entity`. Not a child entity. |
| `select` | The field paths to return. At least one. |
| `where` | Optional condition on the rows; see [Writing conditions](entities-and-fields.md#writing-conditions). |
| `orderBy` | Optional sort: a path (ascending) or `{ field: <path>, dir: asc \| desc }`. |
| `params` | Optional typed parameters the caller supplies; see below. |

**Paths.** A path is a field of the `from` entity (`price`), a reference followed by a field of the referenced entity
(`brand.name`, to any depth such as `category.parent.name`), or a value-object part (`billing.city`). Every path is
checked when the model loads, with a "did you mean" hint for typos. A computed field that is not stored cannot be
used (KARU907).

**Order.** Rows are sorted by `orderBy`, then by `id`. Without `orderBy` they are sorted by `id`. Sort newest first
with `{ field: orderedOn, dir: desc }`.

**What you get.** Each row holds the record's `id` and one value per `select` path, keyed by the path text
(`"brand.name": "Lumina"`). A path through an empty reference gives `null`. Results are paged. Deleted records are
never returned, and the entity's row filter always applies (see
[Row filters](commands-and-states.md#row-filters)).

**Who may run it.** A YAML query is read with the `read` permission of its `from` entity. It takes no entry under
`permissions`; adding one is an error.

## Parameters

Parameters let the caller narrow a query. Declare them under `params` and use them in `where` as `{ param: <name> }`:

```yaml
queries:
  AllProducts:
    from: Product
    select: [sku, name, brand.name, category.name, price, status]
    params: { maxPrice: { type: decimal } }
    where: { field: price, op: le, value: { param: maxPrice } }
    orderBy: [name]
```

- A parameter declares `type` (`string`, `int`, `decimal`, `bool`, `date`, `datetime`) or `ref` (an entity, whose
  record id it takes), and optionally `required: true`.
- Every declared parameter must be used, and its type must fit the field it is compared with.
- A `ref` parameter compares a reference field with `eq` or `ne`:

  ```yaml
    OrdersOfCustomer:
      from: Order
      select: [number, customer.name, orderedOn, status, total]
      params: { customer: { ref: Customers.Customer, required: true } }
      where: { field: customer, op: eq, value: { param: customer } }
      orderBy: [{ field: orderedOn, dir: desc }]
  ```

- A parameter holds one value, so it cannot be the list of `in`. Enum fields take no parameter; use a view or a user
  filter on the list page instead.
- An optional parameter the caller leaves out removes its comparison, as if it were not written. In the example,
  leaving out `maxPrice` lists every product.
- Parameter mistakes are KARU325.

On a list page the web UI shows a small form for the parameters. Over the API they are passed as `p.<name>`, for
example `GET /api/query/catalogue/AllProducts?p.maxPrice=250.00`.

## SQL queries

Use a SQL query for a report the YAML form cannot express. The sample's `BrandSummary` counts products per brand and
averages their price:

```yaml
queries:
  BrandSummary:
    sql: BrandSummary
    params:  { minPrice: { type: decimal, required: true } }
    columns: { brand: string, products: int, averagePrice: { type: decimal, scale: 2 } }
    reads: [Product, Brand]
    unfiltered: true

permissions:
  BrandSummary: [Manager]
```

| Key | Meaning |
| --- | --- |
| `sql` | The base name of the SQL files in the feature folder. |
| `columns` | The result columns and their types: `string`, `int`, `decimal`, `bool`, `date`, `datetime`, or `{ type: decimal, scale: <0-10> }` (default scale 2). |
| `reads` | Every entity whose table the SQL reads (`Feature.Entity` across features). |
| `params` | Optional parameters, as for YAML queries, used in the SQL as `@name`. |
| `unfiltered` | `true` when `reads` names an entity with a row filter; see below. |
| `maxRows` | The most rows returned, 1 to 10000 (default 1000). |

A SQL query takes no `from`, `select`, `where` or `orderBy`, and `columns`, `reads`, `unfiltered` and `maxRows` apply
to SQL queries only (KARU326).

### The SQL files

Write one file per database dialect that `infra/datasources.yaml` declares, named `<sql>.<dialect>.sql`, next to the
feature file. The sample declares SQLite, PostgreSQL and SQL Server, so it has `BrandSummary.sqlite.sql`,
`BrandSummary.postgresql.sql` and `BrandSummary.sqlserver.sql`:

```sql
-- Products and average price per brand, counting products priced at least the minPrice parameter.
-- Developer SQL is not filtered by the platform: soft-deleted rows are excluded here (ADR-0022).
SELECT b."name" AS "brand",
       COUNT(p."id") AS "products",
       AVG(p."price") AS "averagePrice"
FROM "catalogue_brand" AS b
JOIN "catalogue_product" AS p ON p."brand_id" = b."id"
WHERE b."deleted_at" IS NULL
  AND p."deleted_at" IS NULL
  AND p."price" >= @minPrice
GROUP BY b."id", b."name"
ORDER BY b."name", b."id"
```

Rules for the files:

- **One read statement.** Each file holds exactly one statement that starts with `SELECT` or `WITH`. A missing file,
  a second statement or another kind of statement is KARU327.
- **Parameters are `@name`.** Every `@name` must be declared in `params`, and every declared parameter must appear in
  each file. Values are always bound as database parameters, never pasted into the SQL. An optional parameter that
  the caller leaves out arrives as `NULL`, so write `(@maxPrice IS NULL OR p."price" <= @maxPrice)` for it.
- **Table names.** Tables are named `<feature>_<entity in snake_case>` and columns `<field in snake_case>`; a
  reference is `<field>_id` and a value-object part `<field>_<part>`. Every entity table the SQL names must be in
  `reads`. Platform tables (`karu_...`) cannot be read.
- **Exclude deleted rows yourself.** The platform never changes your SQL. Add `"deleted_at" IS NULL` for every table
  you read, as the sample does; otherwise deleted records are counted.
- **Row filters and ownership do not apply.** When `reads` names an entity with a `rowFilter` or an `ownership`,
  declare `unfiltered: true` to confirm that the report shows every row (KARU822 if missing, and also if no entity in
  `reads` has either).
- **Quote camelCase aliases.** PostgreSQL turns an unquoted `AS averagePrice` into `averageprice`. Write
  `AS "averagePrice"` in every dialect.
- **Order rows in the SQL.** There is no paging, sorting, user filter or view on a SQL query.
- **Read-only.** The SQL runs in a read-only database session; a write fails the query.

A `.sql` file in a feature folder that no query names is a warning (KARU604).

### Permission

A SQL query is denied to everyone until you give it a role list under `permissions`, such as `BrandSummary:
[Manager]` (KARU823 without it). Read permission on the entities in `reads` does not count. `System` cannot be
listed, and a model without roles cannot declare SQL queries.

### Result and checks

The result is `{ items, truncated }`: at most `maxRows` rows in the SQL's order, each with exactly the declared
columns converted to their types, and `truncated: true` when more rows existed. For example
`{"brand":"Lumina","products":2,"averagePrice":"150.01"}`.

`karu validate` checks the files, parameters and table names. When the runtime starts, it also prepares each SQL
query on the database, without running it, and compares the result column names with `columns`. A missing, extra or
differently cased column stops the start with KARU713 at the query's `columns`. A value that cannot be converted to
its declared type shows up when the query runs, as a 500 `sqlQueryFailed`; the runtime log names the column.

On SQLite, `AVG` and `SUM` of a decimal column are computed as floating point, so a result that lands exactly on a
half cent can round differently from PostgreSQL.

## Show a query

- As a list page: a page with a `grid` on the query (see [The UI](ui.md#list-pages)).
- As a report page: a list page whose grid names a SQL query (see [The UI](ui.md#report-pages)):

  ```yaml
  pages:
    BrandSummaryReport:
      template: list
      grid:
        query: BrandSummary
        columns: [brand, products, averagePrice]
  ```

- From a scheduled job: a job contract lists the queries it may read (see [Connectors and jobs](connectors-and-jobs.md)).
