# Databases

A Karu application stores its records in SQLite, PostgreSQL or SQL Server. This page shows how to declare and choose a database, how to apply migrations before the runtime starts, which tables Karu adds of its own, and how to back the database up. Writing migrations is covered in [Migrations](../build/migrations.md); this page is about applying them on a server.

## Declaring data sources

`infra/datasources.yaml` names one or more data sources. The sample declares three:

```yaml
default: { dialect: sqlite, file: data/backoffice.db }
postgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }
sqlserver: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, readOnlyConnectionEnv: KARU_SQLSERVER_READ }
```

| Key | Applies to | Meaning |
|---|---|---|
| `dialect` | all | `sqlite`, `postgresql` or `sqlserver` |
| `file` | `sqlite` | The database file, relative to the model folder. Default `data/app.db`. |
| `connectionEnv` | `postgresql`, `sqlserver` | The name of the environment variable that holds the connection string |
| `readOnlyConnectionEnv` | `sqlserver` | The name of the environment variable that holds the connection string of the read-only login that runs sql queries. Required when the model has sql queries (see [SQL Server](#sql-server)). |
| `platformSchema` | `postgresql`, `sqlserver` | The schema that holds Karu's platform tables (see [Platform tables](#platform-tables)). Optional. |

A PostgreSQL or SQL Server connection string is never written in YAML. Put it in the environment of the runtime and of `karu migrate`, for example:

```bash
export KARU_POSTGRES_CONNECTION="Host=db.internal;Port=5432;Username=backoffice;Password=...;Database=backoffice"
```

Each declared dialect has its own migration scripts under `migrations/<dialect>/` (`migrations/sqlite/`, `migrations/postgresql/`, `migrations/sqlserver/`).

## Choosing the active data source

The runtime and `karu migrate` use the data source named by `--datasource`, else `KARU_DATASOURCE`, else the one called `default`. Use the same choice for both.

For SQLite you can also override the file with `--database <file>` (the runtime also reads `KARU_DATABASE`; `karu migrate` does not). Keeping the file outside the app checkout, for example in `/var/lib/karu/`, keeps the checkout read-only for the runtime and keeps the database out of the git status.

The startup log names the choice: `... data source postgres, dialect postgresql`.

## Applying migrations

The runtime never applies your application's migrations. Run `karu migrate` before you start it, every time the model's migrations change:

```bash
# SQLite, file outside the checkout
sudo -u karu /opt/karu/current/bin/karu migrate /srv/backoffice --database /var/lib/karu/backoffice.db

# PostgreSQL
KARU_DATASOURCE=postgres KARU_POSTGRES_CONNECTION="Host=...;Database=backoffice;..." \
  /opt/karu/current/bin/karu migrate /srv/backoffice

# SQL Server (see the SQL Server section below)
KARU_DATASOURCE=sqlserver KARU_SQLSERVER_CONNECTION="Server=db.internal,1433;User Id=backoffice;Password=...;Database=backoffice;TrustServerCertificate=true" \
  /opt/karu/current/bin/karu migrate /srv/backoffice
```

```powershell
$env:KARU_DATASOURCE = "postgres"
$env:KARU_POSTGRES_CONNECTION = "Host=...;Database=backoffice;..."
C:\karu\current\bin\karu.exe migrate C:\apps\backoffice
```

`karu migrate` prints one `applied <script>` line per script it runs, or `database is up to date`. Each script runs in its own transaction; a failing script is rolled back and the command stops with exit code 1.

- **SQLite:** `karu migrate` creates the file and its folder when they do not exist. Run it as the user the runtime runs as, so that user owns the file.
- **PostgreSQL:** `karu migrate` expects an existing database that is empty or was migrated before. Create it first, for example `createdb -O backoffice backoffice`.
- **SQL Server:** `karu migrate` expects an existing database that allows SNAPSHOT isolation and is empty or was migrated before. See [SQL Server](#sql-server).

If you start the runtime before migrating, it refuses with exit code 3 and names what is missing:

```text
Migration 0005_add_tax_number.sql has not been applied; run `karu migrate`.
```

A brand-new SQLite setup reports `Database file '/var/lib/karu/backoffice.db' does not exist; run `karu migrate`.` instead. Other refusals with exit code 3 are a script that was edited after it was applied, a model that differs from `migrations/model-snapshot.json`, and a database that cannot be reached. [Troubleshooting](troubleshooting.md#database-and-migrations) lists their messages.

## Mapped tables

An entity with `mode: mapped` (see [Model files](../reference/model-files.md)) uses a table or view that already exists. Karu never creates or changes it, so `karu migrate` does nothing for it and the snapshot in `migrations/` does not list it. A model whose entities are all mapped needs no `migrations/` folder: `karu migrate` applies nothing, records nothing and creates no folder, and the runtime starts without one. A model with even one managed entity still needs its migrations, and the runtime says to run `karu migrations add` when they are missing.

A managed table may reference a mapped table; its foreign key points at the mapped table's schema, name and key column. A table Karu created cannot later become mapped: `karu migrations add` and `karu migrations check` refuse with exit 1 and name the entity.

**Startup check.** After the migration check the runtime compares every mapped entity with the data source's schema: the table or view, each mapped column and its type family, the key, the soft-delete column, references and unmapped `NOT NULL` columns. Any error stops the start with exit code 3 and prints every error, one line each:

```text
error Sales.OrderItem order_items: Sales.OrderItem: the table or view "order_items" does not exist in the database
```

Warnings (for example a reference without a foreign key) and notes are written to the log and the runtime serves. A model without mapped entities is not checked and the schema is not read. No message holds the connection string.

**`karu db verify`.** The same check without starting the runtime, for a deploy script or a CI job. It reads the schema only and writes nothing:

```bash
karu db verify samples/legacy-orders
KARU_POSTGRES_CONNECTION="Host=...;Database=legacy;..." karu db verify samples/legacy-orders --datasource postgres
```

It prints one line per finding (`error`, `warning` or `note`), exits 1 on any error, and otherwise prints `mapped tables match the model` and exits 0. When the server cannot be reached it says only `Data source 'postgres' cannot be reached.` ([CLI reference](../reference/cli.md#db-verify)).

**Timestamps without time zone.** A mapped `datetime` field on a PostgreSQL column of type `timestamp` (without time zone) is read and written as UTC. Declare `type: timestamp` on the field in `infra/storage/<feature>.yaml` so the check accepts it; a `timestamptz` column needs no declaration. Karu does not convert local times: if the legacy application stores local time, the values show as UTC.

**Collation.** Text of a mapped table sorts by the column's own collation: SQLite compares bytes (`BINARY`) and a PostgreSQL column follows its database or column collation (`COLLATE "C"` gives byte order). The same list can therefore be ordered differently on two data sources; declare the collation on the columns when the order matters.

## SQL Server

**Version and setup.** SQL Server 2019 or later. The database must exist before `karu migrate` or the runtime connects: Karu never creates it. For development, start a container once. `ACCEPT_EULA=Y` accepts Microsoft's licence for the image, so read it first; the image is for development, runs on x64 and needs at least 2 GB of memory, and the password is for development only:

```bash
podman run -d --name karu-sqlserver -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e 'MSSQL_SA_PASSWORD=Karu-dev-2019' \
  -p 1433:1433 -v karu-mssqldata:/var/opt/mssql mcr.microsoft.com/mssql/server:2019-latest
podman logs -f karu-sqlserver   # wait for "SQL Server is now ready for client connections", then Ctrl+C
podman start karu-sqlserver     # later runs
```

The commands below use `sqlcmd` inside that container as `sa`, which only an administrator uses, and only to set up. A server older than 2019 is refused with `runs SQL Server <version>; Karu needs SQL Server 2019 or later`.

```bash
SQLCMD="podman exec karu-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P Karu-dev-2019"   # /opt/mssql-tools/bin/sqlcmd without -C on older images
$SQLCMD -Q "CREATE DATABASE backoffice"
```

**SNAPSHOT isolation.** Karu reads inside SNAPSHOT isolation, so the database must allow it. A `db_owner` runs this once:

```bash
$SQLCMD -Q "ALTER DATABASE [backoffice] SET ALLOW_SNAPSHOT_ISOLATION ON;"
```

If it is off, `karu migrate` and the runtime stop before they write anything and print the `ALTER DATABASE [<db>] SET ALLOW_SNAPSHOT_ISOLATION ON;` statement for a `db_owner` to run.

**The application login and its permissions.** Karu runs as a login that is not `sa`. The login owns its default schema, so the tables Karu creates land there. It needs `CREATE TABLE`, and `CREATE SCHEMA` when `platformSchema` names a schema that does not exist yet. It reads `sys.databases` and `sys.tables` for its own database, which every login can do.

```bash
$SQLCMD -d backoffice -Q "CREATE LOGIN karu_app WITH PASSWORD = 'Karu-app-2019', CHECK_POLICY = OFF; CREATE USER karu_app FOR LOGIN karu_app WITH DEFAULT_SCHEMA = karu_app; EXEC('CREATE SCHEMA karu_app AUTHORIZATION karu_app'); GRANT CREATE TABLE, CREATE SCHEMA TO karu_app;"
export KARU_SQLSERVER_CONNECTION="Server=localhost,1433;User Id=karu_app;Password=Karu-app-2019;Database=backoffice;TrustServerCertificate=true"
```

Use a strong password of your own on a real server, and `CHECK_POLICY = ON`. The connection string stays in the environment, never in YAML, and `--database` is refused for a SQL Server data source.

**The read-only login.** A model with `kind: sql` queries, such as the sample's `BrandSummary`, must name a second variable, `readOnlyConnectionEnv`:

```yaml
sqlserver: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, readOnlyConnectionEnv: KARU_SQLSERVER_READ }
```

Karu runs the queries with that login, in a transaction that it rolls back, and refuses to start when the login can write. Create it once, in the application's database, with the application's schema as its default schema (here `karu_app`, the default schema of the application's login; `dbo` when unchanged), then export its connection string:

```bash
READ_PW="Karu-$(openssl rand -hex 12)"   # a fresh random password
$SQLCMD -d backoffice -Q "CREATE LOGIN [karu_reader] WITH PASSWORD = '$READ_PW', CHECK_POLICY = ON; CREATE USER [karu_reader] FOR LOGIN [karu_reader] WITH DEFAULT_SCHEMA = [karu_app]; ALTER ROLE db_datareader ADD MEMBER [karu_reader];"
export KARU_SQLSERVER_READ="Server=localhost,1433;User Id=karu_reader;Password=$READ_PW;Database=backoffice;TrustServerCertificate=true"
```

Give the user nothing more than `db_datareader`. At startup, after the migration check and before the column check, the runtime checks the login and stops with one message for the first problem it finds, in this order:

- `readOnlyConnectionEnv` unset or empty: exit 2, `environment variable <VAR> for data source '<ds>' is not set`;
- the login cannot connect: `... the login of readOnlyConnectionEnv cannot connect (SQL Server error <n>).`, exit 3;
- its default schema is not the one that holds the application's tables: exit 3, and the message gives the `ALTER USER [<user>] WITH DEFAULT_SCHEMA = [<schema>];` to run;
- it holds any permission other than connect, select, references, showplan and the `VIEW ...` permissions, on the server (`sysadmin`), the database, a schema or a table: exit 3, and the message names the permission and what it is on (for example `INSERT on catalogue_brand`). Ownership, `ALTER`, `CONTROL`, `EXECUTE` and the `CREATE ...` permissions count as writing.

The value of either variable is never logged or printed. `karu migrate`, `karu migrations` and `karu db` never read `readOnlyConnectionEnv`, so a deploy step needs only the application login. A model without sql queries needs no reader. A statement that fails at run time is logged as `Database query failed (error code <n>).`, where `<n>` is SQL Server's error number.

Start the runtime on the data source with both variables set (the sample also needs `--environment Development` for its development users):

```bash
karu-runtime --model /srv/backoffice --datasource sqlserver --urls http://127.0.0.1:5180
```

**Adding SQL Server to an application that already has migrations.** `karu migrations add` refuses when the dialect folders do not hold the same scripts. Delete the `migrations` folder, run `karu migrations add` to write every dialect again, and recreate each database of the application before `karu migrate`: the regenerated scripts do not match the journal of an existing database. To keep a database that holds data, leave the new data source out of `infra/datasources.yaml`.

**Differences from SQLite and PostgreSQL.**

- **Collation.** Tables Karu creates use the binary collation `Latin1_General_100_BIN2`, so text compares and sorts by code point, as on PostgreSQL's `C` collation, with the exceptions below.
- **Trailing spaces** do not count in an equality or unique check: `'a'` and `'a '` are the same value, because SQL Server pads the shorter value. A migration that makes a column `unique` fails, and rolls back, when two live rows differ only in trailing spaces.
- **Characters above U+FFFF** (such as emoji) sort before the characters U+E000 to U+FFFF, because the column is UTF-16.
- **Ties in a sort.** Values that differ only in trailing spaces tie; their order is not defined.
- **uuid order.** A `uuid` column sorts in SQL Server's byte order (the last six bytes first), not in the textual order of SQLite and PostgreSQL.
- **Parameter limit.** SQL Server accepts at most 2,100 parameters in one statement; Karu allows 2,098 of them because the driver sends the statement and its parameter list as two more. A request that would bind more values (for example a list of ids) is refused before any statement is sent, with 422 and the code `tooManyValues`: `This request needs 2500 values in one database statement, but SQL Server accepts at most 2098; send fewer records or values at once.`
- **`GO` batches.** The scripts that `karu migrations add` writes separate their statements with `GO` lines, so each statement is its own batch. A `.sqlserver.sql` query file is sent as one batch: it must not contain `GO` lines, and its parameters are written `@name`.
- **Index key sizes.** A unique string needs `max` of at most 850, a string id `max` of at most 450, and a composite key at most 900 bytes (SQL Server indexes hold at most 1,700 bytes, primary keys 900). A larger value stops at load or at `karu migrations add`, with a message that names the limit.
- **A change of `max` alone** writes no script, because the snapshot does not record `max` for a string that is not an id. The column keeps its old `nvarchar(n)`; Karu resizes it only when the field's type or required flag changes in the same migration.
- **Mapped tables** keep the database's own comparison: a case- or accent-insensitive column collation decides equality, ordering and unique checks there. A `datetime`, `datetime2` or `smalldatetime` column holds no time zone: Karu keeps UTC in it and needs the type declared in the storage file. See [Existing databases](../build/existing-databases.md).
- **`karu test`** runs the scenarios on SQLite, as on every dialect.

## Platform tables

Besides the tables of your entities, Karu keeps its own tables. All their names start with `karu_`, a prefix your model cannot use:

| Tables | Holds |
|---|---|
| `karu_migrations` | The application migrations applied by `karu migrate`, with checksums |
| `karu_platform_migrations` | The platform migrations applied by the runtime |
| `karu_user`, `karu_user_role` | Users who have signed in, and their roles at the latest sign-in |
| `karu_entity_type` | The model's entities that platform rows point at |
| `karu_audit_entry`, `karu_audit_change` | The audit trail |
| `karu_approval_definition`, `karu_approval_request`, `karu_approval_step`, `karu_approval_assignment`, `karu_approval_audit` | Approvals |
| `karu_notification_definition`, `karu_notification_channel`, `karu_notification`, `karu_notification_delivery` | Notifications and their delivery |
| `karu_job_run` | The history of scheduled job runs |

The runtime creates and upgrades these tables itself at every start, in one locked transaction, after it has checked your application migrations. A new Karu version can add platform migrations; they are applied the first time the new runtime starts and are not rolled back by going back to an older version. Back up before you upgrade (see [Upgrading](upgrading.md)).

### Keeping them in their own schema

On PostgreSQL, a data source can name the schema that holds the platform tables:

```yaml
postgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION, platformSchema: karu }
```

The name is a lower-case identifier (`^[a-z_][a-z0-9_]*$`, at most 63 characters) and must not start with `pg_`, which PostgreSQL reserves for its own schemas. With it set, the runtime and `karu migrate` create the schema if it is missing and put all the tables above in it, including both migration journals, `karu_migrations` and `karu_platform_migrations`. Your own tables, and the tables a mapped entity points at, stay where they are. Without `platformSchema`, the platform tables go into the connection's current schema, next to your tables, as before.

Pick a name that the connection's `search_path` does not resolve to. PostgreSQL's default `search_path` is `"$user", public`, so a schema named like the database role becomes the current schema as soon as it exists: with role `karu` and `platformSchema: karu`, your own tables would be created there too. The runtime and `karu migrate` refuse that before writing anything:

```text
platformSchema 'karu' of data source 'postgres' would also hold the application's tables: the search_path is "$user", public, and "$user" is the role 'karu'.
Choose another platformSchema, for example 'karu_platform', or give the role a search_path that does not resolve to 'karu'.
```

Set it when the model maps tables of an existing database: the platform tables then stay apart from the application's tables. `karu validate` reports these cases:

| Message | Severity |
|---|---|
| `platformSchema is for postgresql data sources; a sqlite data source keeps the platform tables in the database file, so remove it` | error `KARU725` |
| `platformSchema 'pg_karu' starts with 'pg_', which PostgreSQL reserves for its own schemas; choose another name, e.g. karu` | error `KARU725` |
| `platform tables will be created in the connection's current schema, next to the mapped tables; set platformSchema, e.g. platformSchema: karu` | warning `KARU726`, when the model has a mapped entity |

On SQL Server `platformSchema` works the same way: the runtime and `karu migrate` create the schema when the application login holds `CREATE SCHEMA`, and refuse a schema that is the default schema of the connection's user, because the application's tables would land there too. Choose a name other than the login's own schema, for example `karu_platform`.

A name that does not match the pattern is reported as `KARU205`. To add `platformSchema` to a database that already has platform tables, see [Upgrading](upgrading.md#moving-the-platform-tables-into-a-schema).

## Backups

The database holds everything that is not in the model folder: the records, the users who have signed in, the audit trail, approvals and notifications. Back it up regularly and before every `karu migrate` or Karu upgrade.

**SQLite.** Either stop the runtime and copy the file:

```bash
sudo systemctl stop karu-backoffice
cp /var/lib/karu/backoffice.db /var/backups/backoffice-$(date +%F).db
sudo systemctl start karu-backoffice
```

or, while the runtime is running, use the `.backup` command of the `sqlite3` tool, which takes a consistent copy:

```bash
sqlite3 /var/lib/karu/backoffice.db ".backup '/var/backups/backoffice-$(date +%F).db'"
```

Do not copy the file with `cp` while the runtime is running.

**PostgreSQL.** Use `pg_dump` and `pg_restore`:

```bash
pg_dump -Fc -d backoffice -f backoffice-$(date +%F).dump
createdb backoffice_restore && pg_restore -d backoffice_restore --no-owner backoffice-$(date +%F).dump
```

A restored database carries its `karu_migrations` rows, so `karu migrate` on it reports `database is up to date` when it matches the checkout.

**SQL Server.** Use `BACKUP DATABASE` and restore with the server's own tools (`RESTORE DATABASE`, or SQL Server Management Studio).

## SQLite limits

SQLite allows one writer at a time. Every write in Karu runs in a transaction that holds the write lock until it commits, including any connector call made during it (at most 30 seconds, 5 by default). SQLite suits small teams and modest write volumes; choose PostgreSQL when many users write at once. In both cases run one runtime per database: sign-in sessions are kept in the memory of the runtime process, so a second instance would not share them.

The SQLite file needs a local disk, and the runtime's user needs write access to the file and to its folder, where SQLite creates a temporary journal file during writes.
