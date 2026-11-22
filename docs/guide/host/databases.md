# Databases

A Karu application stores its records in SQLite or PostgreSQL. This page shows how to declare and choose a database, how to apply migrations before the runtime starts, which tables Karu adds of its own, and how to back the database up. Writing migrations is covered in [Migrations](../build/migrations.md); this page is about applying them on a server.

## Declaring data sources

`infra/datasources.yaml` names one or more data sources. The sample declares two:

```yaml
default: { dialect: sqlite, file: data/backoffice.db }
postgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }
```

| Key | Applies to | Meaning |
|---|---|---|
| `dialect` | all | `sqlite` or `postgresql` |
| `file` | `sqlite` | The database file, relative to the model folder. Default `data/app.db`. |
| `connectionEnv` | `postgresql` | The name of the environment variable that holds the connection string |

A PostgreSQL connection string is never written in YAML. Put it in the environment of the runtime and of `karu migrate`, for example:

```bash
export KARU_POSTGRES_CONNECTION="Host=db.internal;Port=5432;Username=backoffice;Password=...;Database=backoffice"
```

Each declared dialect has its own migration scripts under `migrations/<dialect>/` (`migrations/sqlite/`, `migrations/postgresql/`).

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
```

```powershell
$env:KARU_DATASOURCE = "postgres"
$env:KARU_POSTGRES_CONNECTION = "Host=...;Database=backoffice;..."
C:\karu\current\bin\karu.exe migrate C:\apps\backoffice
```

`karu migrate` prints one `applied <script>` line per script it runs, or `database is up to date`. Each script runs in its own transaction; a failing script is rolled back and the command stops with exit code 1.

- **SQLite:** `karu migrate` creates the file and its folder when they do not exist. Run it as the user the runtime runs as, so that user owns the file.
- **PostgreSQL:** `karu migrate` expects an existing database that is empty or was migrated before. Create it first, for example `createdb -O backoffice backoffice`.

If you start the runtime before migrating, it refuses with exit code 3 and names what is missing:

```text
Migration 0005_add_tax_number.sql has not been applied; run `karu migrate`.
```

A brand-new SQLite setup reports `Database file '/var/lib/karu/backoffice.db' does not exist; run `karu migrate`.` instead. Other refusals with exit code 3 are a script that was edited after it was applied, a model that differs from `migrations/model-snapshot.json`, and a database that cannot be reached. [Troubleshooting](troubleshooting.md#database-and-migrations) lists their messages.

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

## SQLite limits

SQLite allows one writer at a time. Every write in Karu runs in a transaction that holds the write lock until it commits, including any connector call made during it (at most 30 seconds, 5 by default). SQLite suits small teams and modest write volumes; choose PostgreSQL when many users write at once. In both cases run one runtime per database: sign-in sessions are kept in the memory of the runtime process, so a second instance would not share them.

The SQLite file needs a local disk, and the runtime's user needs write access to the file and to its folder, where SQLite creates a temporary journal file during writes.
