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

## Run it on SQL Server

The sample's storage file is written for PostgreSQL (`dialect: postgresql`, `type: timestamp`), and a storage file has one `dialect`. For SQL Server, work on a copy of the sample in which exactly one line and three lines change. The commands use the development container of [`src/Karu.Runtime/README.md`](../../src/Karu.Runtime/README.md) (start it first; `ACCEPT_EULA=Y` accepts Microsoft's licence for the image). Create the database `legacy`, allow SNAPSHOT isolation (Karu reads inside it) and create a login `legacy_app` that owns its own default schema, so the fixture's tables land there. The passwords are for development only:

```bash
SQLCMD="podman exec -i karu-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost"   # /opt/mssql-tools/bin/sqlcmd without -C on older images
$SQLCMD -U sa -P Karu-dev-2019 -Q "CREATE DATABASE legacy"
$SQLCMD -U sa -P Karu-dev-2019 -Q "ALTER DATABASE [legacy] SET ALLOW_SNAPSHOT_ISOLATION ON;"
$SQLCMD -U sa -P Karu-dev-2019 -d legacy -Q "CREATE LOGIN legacy_app WITH PASSWORD = 'Karu-app-2019', CHECK_POLICY = OFF; CREATE USER legacy_app FOR LOGIN legacy_app WITH DEFAULT_SCHEMA = legacy_app; EXEC('CREATE SCHEMA legacy_app AUTHORIZATION legacy_app'); GRANT CREATE TABLE, CREATE VIEW, CREATE SCHEMA TO legacy_app;"
```

Load the fixture as that login. `-I` turns quoted identifiers on, and the `GO` lines are honoured:

```bash
$SQLCMD -U legacy_app -P Karu-app-2019 -d legacy -I < samples/legacy-orders/fixtures/sqlserver.sql
```

Copy the sample and change the copy: the `dialect` line becomes `sqlserver` (one line), and the three `type: timestamp` lines become `type: datetime2` (the storage file declares the type of a date-time column that has no time zone). Then add a `sql` data source and export its connection string:

```bash
T=$(mktemp -d) && cp -r samples/legacy-orders $T/legacy-orders
sed -i 's/dialect: postgresql/dialect: sqlserver/; s/type: timestamp/type: datetime2/g' $T/legacy-orders/infra/storage/sales.yaml
echo 'sql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, platformSchema: karu_platform }' >> $T/legacy-orders/infra/datasources.yaml
export KARU_SQLSERVER_CONNECTION="Server=localhost,1433;User Id=legacy_app;Password=Karu-app-2019;Database=legacy;TrustServerCertificate=true"
dotnet run --no-build --project src/Karu.Cli -- db verify $T/legacy-orders --datasource sql
dotnet run --no-build --project src/Karu.Runtime -- --model $T/legacy-orders --environment Development --datasource sql --urls http://localhost:5181
```

`db verify` prints `mapped tables match the model`. In a second terminal, sign in and list the orders as in the SQLite section:

```bash
curl -s -c /tmp/clerk.jar -X POST -H 'Content-Type: application/json' -d '{"user":"clerk.dev"}' http://localhost:5181/api/session
curl -s -b /tmp/clerk.jar 'http://localhost:5181/api/data/sales/Order?sort=shipCity'
```

The list shows the same three live orders. The fixture's text columns use the binary collation `Latin1_General_100_BIN2`, so lists sort in the same order as on SQLite. To clean up, stop the runtime and run (use the same shell, so `$T` is set):

```bash
$SQLCMD -U sa -P Karu-dev-2019 -Q "ALTER DATABASE [legacy] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [legacy]; DROP LOGIN legacy_app"; rm -r $T
```

## Tests that use this sample

- `tests/shared/MappedBehaviourScenarios.cs`, run on SQLite, PostgreSQL and SQL Server by `tests/Karu.Data.Sqlite.Tests`, `tests/Karu.Data.PostgreSql.Tests` and `tests/Karu.Data.SqlServer.Tests` (`MappedBehaviourTests`): all three providers must give the same records and statuses.
- `tests/Karu.Runtime.Tests/LegacyOrdersApiTests.cs`: the sample over HTTP on SQLite.
- `tests/Karu.Runtime.Tests/MappedStartupTests.cs` and the mapped schema check tests: startup and `db verify` on broken copies of the fixture.
- `features/sales/sales.scenarios.yaml`: the four scenarios `karu test` runs. `LegacyOrdersScenarioTests` also runs `karu test` with the SQL Server form of the storage file (the two replacements above).
