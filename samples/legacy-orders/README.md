# legacy-orders

A sample of Karu on a database it did not create. Ten entities are mapped to the tables and the view of an existing order system (mixed-case names, narrow keys, uuid, text and composite keys, a flag and a timestamp for deleted rows, a view). Karu never creates or changes those tables, and the sample has no `migrations/` folder. The guide page is [Existing databases](../../docs/guide/build/existing-databases.md).

| Entity | Table | What it shows |
|---|---|---|
| `Category` | `categories` | `smallint` key (`type: smallint`), unique name, deletes disabled |
| `Customer` | `Customers` | Mixed-case names, a value object `place` spread over `City` and `Country`, an `ignore`d column, a `char(8)` column (`customerCode`, padded by PostgreSQL and trimmed on read), deletes disabled |
| `Employee` | `employees` | `readOnly`: reference data that can be read and referenced, never written |
| `Product` | `products` | Flag soft delete (`is_deleted`; a null flag counts as live) |
| `Order` | `Orders` | Timestamp soft delete (`CancelledAt`, `timestamp` without time zone); an aggregate root whose `details` are its `OrderDetail` lines |
| `OrderItem` | `order_items` | A plain root with references to `Order` and `Product`, `delete: hard` |
| `OrderDetail` | `order_details` | A composite key (`key: [order, product]`, primary key `(order_id, product_id)`, no `id:` in the storage file), a child of `Order`, a timestamp soft delete (`removed_at`) |
| `Shipper` | `shippers` | A uuid key filled by a column default (`id: uuid`, `generate: default`), `delete: hard` |
| `Territory` | `territories` | A text key the client assigns (`id: { type: string, assigned: true, max: 20 }`; the rows have keys such as `EU/WEST,2` and `A+B %`), a reference to `Shipper`, `delete: hard` |
| `ProductSales` | `product_sales` | A view, `readOnly`, keyed by `product_id` |

The model is `app.yaml`, `features/sales/sales.app.yaml` and `infra/storage/sales.yaml` (the storage file). `fixtures/sqlite.sql`, `fixtures/postgresql.sql` and `fixtures/sqlserver.sql` build the same tables and rows on each dialect; they stand in for the legacy database.

The sample declares the role `Clerk` and, for development only, the user `clerk.dev` (`infra/identity.yaml`). The runtime therefore starts in Development and every client signs in first.

Run the commands below from the repository root, after `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx`. (`karu` below is `dotnet run --no-build --project src/Karu.Cli --`.)

## Check the model and run the scenarios

```bash
dotnet run --no-build --project src/Karu.Cli -- validate samples/legacy-orders
dotnet run --no-build --project src/Karu.Cli -- fmt --check samples/legacy-orders
dotnet run --no-build --project src/Karu.Cli -- test samples/legacy-orders
```

`test` builds the mapped tables in a private SQLite database for each scenario, so it needs no database file.

## Run it on SQLite

Build the database from the fixture (there is no `sqlite3` command line tool on every machine; `python3` has the module), then check the mapping and start the runtime:

```bash
mkdir -p samples/legacy-orders/data
rm -f samples/legacy-orders/data/legacy-orders.db
python3 -c "import sqlite3; c = sqlite3.connect('samples/legacy-orders/data/legacy-orders.db'); c.executescript(open('samples/legacy-orders/fixtures/sqlite.sql').read()); c.commit(); c.close()"
dotnet run --no-build --project src/Karu.Cli -- db verify samples/legacy-orders
dotnet run --no-build --project src/Karu.Runtime -- --model $PWD/samples/legacy-orders --environment Development --urls http://localhost:5181
```

`db verify` prints `mapped tables match the model`. `samples/*/data/` is ignored by Git. Use an absolute path for `--model`: `dotnet run` resolves relative paths against the project folder.

In a second terminal, sign in as `clerk.dev` and call the API (the cookie jar keeps the session):

```bash
curl -s -c /tmp/clerk.jar -X POST -H 'Content-Type: application/json' -d '{"user":"clerk.dev"}' http://localhost:5181/api/session
curl -s -b /tmp/clerk.jar 'http://localhost:5181/api/data/sales/Order?sort=shipCity'
curl -s -b /tmp/clerk.jar -X DELETE -w '%{http_code}\n' http://localhost:5181/api/data/sales/Customer/1
curl -s -b /tmp/clerk.jar -X POST -H 'Content-Type: application/json' -d '{"firstName":"X","lastName":"Y"}' http://localhost:5181/api/data/sales/Employee
```

The list shows the three live orders (order 4 is cancelled, so its `CancelledAt` is set), with each customer and employee shown by name. The delete answers `405` (`deleteDisabled`: customers cannot be deleted) and the create answers `{"errors":[{"field":null,"code":"readOnlyEntity","message":"Employee is read-only."}]}`.

A territory is keyed by its code, which the client sends on create and escapes in a URL (`/` is `%2F`, `,` is `%2C`). A shipper's key is a uuid the database makes:

```bash
curl -s -b /tmp/clerk.jar 'http://localhost:5181/api/data/sales/Territory/EU%2FWEST%2C2'
curl -s -b /tmp/clerk.jar -X POST -H 'Content-Type: application/json' -d '{"id":"N/1,X","description":"North one"}' http://localhost:5181/api/data/sales/Territory
curl -s -b /tmp/clerk.jar -X POST -H 'Content-Type: application/json' -d '{"companyName":"Cargo Co"}' http://localhost:5181/api/data/sales/Shipper
```

The first answers the territory with its shipper's key and name (`{"id":"EU/WEST,2","description":"Western Europe","shipper":{"id":"0b9d2f4e-3c1a-4e7b-9a55-6c1f0d2a7b01","display":"Speedy Express"},...}`); the second creates `N/1,X` (201), and sending it again answers 422 `unique` ("Territory N/1,X already exists."); the third answers 201 with a new lowercase uuid as `id`.

An order line has no `id`: it is the pair of its order and its product. It is read and saved through its order, each line matched by both key columns:

```bash
curl -s -b /tmp/clerk.jar 'http://localhost:5181/api/data/sales/Order/1'
curl -s -b /tmp/clerk.jar -X PUT -H 'Content-Type: application/json' -d '{"customer":1,"employee":1,"orderDate":"2024-03-01T09:30:00.000Z","shipCity":"Berlin","details":[{"product":1,"quantity":9},{"product":3,"quantity":4}]}' http://localhost:5181/api/data/sales/Order/1
```

The first answers the order with `"details":[{"product":{"id":1,"display":"Chai"},"quantity":2},{"product":{"id":2,"display":"Chang"},"quantity":1}]`. The second keeps product 1 with quantity 9, adds product 3 and leaves product 2 out, so that line gets its `removed_at` set; the answer lists the two live lines. A line without `quantity` answers 422 `required` at `details[0].quantity`. Asking for `/api/data/sales/OrderDetail/1,2` directly answers 404: a child is read through its root.

`karu migrate samples/legacy-orders` says `database is up to date` and writes nothing: Karu owns none of these tables.

## Run it on PostgreSQL

Load `fixtures/postgresql.sql` into the database the legacy system would use (it has no schema prefix, so the connection's search path decides where the tables land; `psql` is the PostgreSQL client and is not part of Karu), then point the `postgres` data source of `infra/datasources.yaml` at it:

```bash
export KARU_POSTGRES_CONNECTION="Host=localhost;Port=5432;Username=...;Password=...;Database=legacy"
psql -h localhost -U karu -d legacy -f samples/legacy-orders/fixtures/postgresql.sql
dotnet run --no-build --project src/Karu.Cli -- db verify samples/legacy-orders --datasource postgres
dotnet run --no-build --project src/Karu.Runtime -- --model $PWD/samples/legacy-orders --environment Development --datasource postgres --urls http://localhost:5181
```

The fixture's text columns use `COLLATE "C"`, so lists sort in the same order as on SQLite.

## Tests that use this sample

- `tests/shared/MappedBehaviourScenarios.cs`, run on SQLite and on PostgreSQL by `tests/Karu.Data.Sqlite.Tests` and `tests/Karu.Data.PostgreSql.Tests` (`MappedBehaviourTests`): both providers must give the same records and statuses.
- `tests/Karu.Runtime.Tests/LegacyOrdersApiTests.cs`: the sample over HTTP on SQLite.
- `tests/Karu.Runtime.Tests/MappedStartupTests.cs` and the mapped schema check tests: startup and `db verify` on broken copies of the fixture.
- `features/sales/sales.scenarios.yaml`: the four scenarios `karu test` runs.
