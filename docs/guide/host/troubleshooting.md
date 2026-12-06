# Troubleshooting

This page lists what the runtime prints when it refuses to start or misbehaves after starting, what each message means and how to fix it. A refusal is printed on standard error (in the service log, for example `journalctl -u karu-backoffice`), and the process exits with code 2 for option, model and configuration problems or 3 for database problems (see [Configuration](configuration.md#exit-codes)). Paths and names in the messages below are examples.

Most model problems can be found before a restart with `karu validate <folder>`, which prints the same diagnostics (see [CLI reference](../reference/cli.md)).

## Options and files (exit code 2)

| Message | Fix |
|---|---|
| `No model folder: pass --model <folder> or set KARU_MODEL.` | Pass `--model` or set `KARU_MODEL`. |
| `--model needs a value.` (also for `--database`, `--web-root`, `--datasource`, `--identity`) | Give the option a value. |
| `Model folder '/srv/backoffice' does not exist.` | Check the path. A relative path is resolved against the working directory. |
| `Web root '/opt/karu/web' does not exist.` | Fix `--web-root` / `KARU_WEB_ROOT`, or unset both to use the bundle's `web/`. |

## Model errors (exit code 2)

Model errors are printed in the diagnostic format and followed by one line:

```text
extensions/Customers.Extensions/Customers.Extensions.csproj:1:1: error KARU912: extension project Customers.Extensions is not built (no bin/Debug or bin/Release net10.0 Customers.Extensions.dll); run dotnet build extensions/Customers.Extensions
model has errors; fix them (see `karu validate`) before starting the runtime
```

| Code | Meaning | Fix |
|---|---|---|
| `KARU912` (error) | An extension project has no build output | `dotnet build extensions/<Project>` (see [Extensions](../build/extensions.md)) |
| `KARU913` (warning) | `bin/Debug/net10.0/Catalogue.Extensions.dll is older than ApplyPriceChange.cs`. The runtime starts, but runs the old DLL. Common right after `git pull`. | Rebuild the project, then restart |
| `KARU914` (error) | `<dll> could not be loaded: ...` | Rebuild against the `Karu.Extensions.*` packages of the Karu version you run |
| `KARU709` (error) | A setting or secret has no value, for example `provider needs 'clientSecret' from the environment variable KARU_OIDC_CLIENT_SECRET, which is not set; ...` | Set the named variable or configuration key (see [Configuration](configuration.md#settings-and-secrets)) |
| `KARU328` (error) | `scenario '...': user 'manager.dev' is not a devIdentity user`, after removing `devIdentity` for Production | Remove the `*.scenarios.yaml` files from the deployed copy (see [Overview](overview.md#preparing-the-model-folder-for-production)) |
| `KARU713` (error) | The columns of a `sql` query differ from what the database returns | Fix the query or its declared columns |

## Environment and identity (exit code 2)

| Message | Fix |
|---|---|
| `infra/identity.yaml declares devIdentity, which is for development only; start the runtime with --environment Development (or ASPNETCORE_ENVIRONMENT=Development)` | On a server, remove `devIdentity` from `infra/identity.yaml` and use a provider (see [Identity](identity.md)). Locally, start with `--environment Development`. |
| `LogChannel writes message texts to the log and runs only in Development; remove it from infra/notifications.yaml.` | Remove the `LogChannel` channel, and its name from `defaults`. |
| `The model declares roles, so outside Development infra/identity.yaml must declare a provider.` | Add a `provider` (see [Identity](identity.md)). |
| `--identity dev runs in Development only.` and the other `--identity` messages | See [Which identity runs](identity.md#which-identity-runs). |

## Database and migrations

| Message | Exit | Fix |
|---|---|---|
| `data source 'pg' is not declared; declared data sources: default, postgres` | 2 | Fix `--datasource` / `KARU_DATASOURCE`. |
| `environment variable KARU_POSTGRES_CONNECTION for data source 'postgres' is not set` | 2 | Set the variable named by `connectionEnv`. |
| `environment variable KARU_POSTGRES_CONNECTION for data source 'postgres' does not hold a valid connection string` | 2 | Use the `Host=...;Port=...;Username=...;Password=...;Database=...` form. |
| `--database applies only to sqlite data sources; data source 'postgres' is postgresql` | 2 | Remove `--database` / `KARU_DATABASE`. |
| ``Database file '/var/lib/karu/backoffice.db' does not exist; run `karu migrate`.`` | 3 | Run `karu migrate` with the same `--database`. |
| ``Migration 0005_add_tax_number.sql has not been applied; run `karu migrate`.`` | 3 | Run `karu migrate` (see [Databases](databases.md#applying-migrations)). |
| `Migration 0005_add_tax_number.sql was changed after it was applied (checksum differs).` | 3 | A script that has been applied must not change. Restore the original script from git and add a new migration for the change. |
| ``The model differs from migrations/model-snapshot.json; run `karu migrations add`.`` | 3 | The deployed model has changes without a migration. Fix it in the app repository (see [Migrations](../build/migrations.md)). |
| `Migration 0005_add_tax_number.sql is recorded in the database but is not in the migrations folder: this database was built from other migration scripts; ...` | 3 | The checkout is older than the database, or is the wrong app. Deploy the right commit, or restore a matching backup. |
| `Data source 'postgres' cannot be reached: Failed to connect to 127.0.0.1:5432` | 3 | Check that the server runs, the host and port, the credentials and the firewall. |
| `Platform initialization failed; no platform changes were committed.` | 3 | Karu could not create or upgrade its `karu_*` tables. A common cause is starting an older runtime against a database that a newer one has already upgraded: restore the backup taken before the upgrade, or run the newer version. Also check that the database user may create tables. |
| `platform tables exist in schema 'public', but data source 'postgres' sets platformSchema 'karu'.` followed by `Move them before starting (one transaction, with the runtime stopped):`, a `CREATE SCHEMA` line and one `ALTER TABLE ... SET SCHEMA` line per table, and `or remove platformSchema to keep them where they are.` | 3 (`karu migrate`: 1) | The install already has platform tables in the current schema. Nothing was written. Run the printed statements in one transaction with the runtime stopped, or remove `platformSchema` (see [Upgrading](upgrading.md#moving-the-platform-tables-into-a-schema)). |
| `platformSchema 'karu' of data source 'postgres' would also hold the application's tables: the search_path is "$user", public, and "$user" is the role 'karu'.` and `Choose another platformSchema, for example 'karu_platform', or give the role a search_path that does not resolve to 'karu'.` | 3 (`karu migrate`: 1) | Unqualified tables would be created in the platform schema, so your tables and Karu's would share it. Nothing was written. Rename `platformSchema` (for example `karu_platform`), or set a `search_path` for the role (`ALTER ROLE ... SET search_path = ...`) that does not resolve to it (see [Databases](databases.md#keeping-them-in-their-own-schema)). |
| `platform history exists in both schema 'public' and schema 'karu': data source 'postgres' sets platformSchema 'karu', and schema 'karu' already holds karu_platform_migrations.` and `Merging the two histories is a manual decision; no steps are given.` | 3 (`karu migrate`: 1) | Two platform histories exist. Karu does not merge them; restore a backup or decide by hand which one to keep. |
| `registryConflict: Registry '...' conflicts with its previous identity.` | 3 | A rename in the model clashes with what the platform tables recorded earlier. |

Connection strings and SQL are never printed in these messages.

## Problems after startup

**The process stops with `Stack overflow.` (exit code 134 on Linux).** The working directory is `/` or another very large folder. Set a small working directory or pass `--contentRoot` (see [Run as a service](run-as-service.md)).

**The port is already in use.** The process stops with an unhandled error rather than exit code 2 or 3 (on Linux the shell reports 134):

```text
System.IO.IOException: Failed to bind to address http://127.0.0.1:5180: address already in use.
```

Stop the other process (`ss -ltnp | grep 5180` on Linux, `Get-NetTCPConnection -LocalPort 5180` on Windows) or choose another `--urls`.

**Every request returns 500 and the log shows `The MetadataAddress or Authority must use HTTPS unless disabled for development by setting RequireHttpsMetadata=false.`** The provider authority is an `http` URL outside Development. Use the provider's `https` issuer URL.

**Sign-in returns 500 and the log shows `IDX20803: Unable to obtain configuration from: 'https://.../.well-known/openid-configuration'`.** The server cannot reach the provider, or the authority URL is wrong. Open that URL from the server with `curl`.

**Sign-in ends on the sign-in page with "Sign-in failed. Try again." (`/?signInError=1`).** The provider refused the code exchange or the token did not validate; a wrong client secret is the usual cause. The runtime log names the failure, never the secret.

**The provider says the redirect URI is invalid.** The runtime sent `http://...` or an internal host name. Turn on forwarded headers and pass the `Host` header (see [Reverse proxy](reverse-proxy.md)).

**Writes fail with 400 `{"errors":[{"field":null,"code":"antiforgery","message":"The request has no valid antiforgery token; reload the page."}]}`.** Either the page is stale (reload it), or the runtime sees requests as http outside Development (see [Reverse proxy](reverse-proxy.md)).

**Every API call returns 401 `unauthenticated`.** Nobody is signed in. With a model that has roles this is expected until sign-in; `GET /api/session` shows which identity runs.

**Everyone is signed out after a restart.** Sessions live in the runtime's memory; this is expected.

## Startup warnings

The runtime starts despite these, but logs them as warnings:

| Warning | Meaning |
|---|---|
| `'/srv/backoffice' is not inside a Git repository; model commit is unknown.` | The model folder is not a git checkout, or git refuses it because another user owns it. Set `KARU_MODEL_COMMIT`, or see [Run as a service](run-as-service.md#linux-systemd). |
| `Could not run git (...); model commit is unknown.` | git is not installed or not on the `PATH`. Install it or set `KARU_MODEL_COMMIT`. |
| `Git HEAD could not be resolved; model commit is unknown.` | The repository has no commit checked out. |
| `the model declares no roles: access checks are off` | Anyone who can reach the runtime can read and change every record. Declare roles in `app.yaml` for anything but a private test. |
| `KARU913 ...` | See [Model errors](#model-errors-exit-code-2). |
