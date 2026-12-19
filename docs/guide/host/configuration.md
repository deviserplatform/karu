# Runtime configuration

This page lists every option of `karu-runtime`, the environment variables it reads, where settings and secrets come from, and its exit codes. Each Karu option can be given on the command line or as an environment variable; the command line wins. Everything else on the command line is passed to ASP.NET Core, so its standard options such as `--urls` and `--environment` work too.

```bash
/opt/karu/current/bin/karu-runtime --model /srv/backoffice --urls http://127.0.0.1:5180
```

```powershell
C:\karu\current\bin\karu-runtime.exe --model C:\apps\backoffice --urls http://127.0.0.1:5180
```

## Karu options

Options take their value as the next argument (`--model /srv/backoffice`) or after `=` (`--model=/srv/backoffice`). An option without a value stops the start, for example `--model needs a value.` (exit code 2).

| Option | Environment variable | Default | Meaning |
|---|---|---|---|
| `--model <folder>` | `KARU_MODEL` | required | The model folder, the one that holds `app.yaml`. A relative path is resolved against the current directory. |
| `--datasource <name>` | `KARU_DATASOURCE` | `default` | Which data source of `infra/datasources.yaml` to use (see [Databases](databases.md)). |
| `--database <file>` | `KARU_DATABASE` | the data source's `file` | Overrides the SQLite file. Refused for a PostgreSQL or SQL Server data source. A relative path is resolved against the current directory. |
| `--web-root <folder>` | `KARU_WEB_ROOT` | the bundle's `web/` | The folder of the built web app. The folder must exist. Without it, and without a `web/index.html` next to the bundle's `bin/`, the runtime serves only the API. |
| `--identity dev\|oidc` | `KARU_IDENTITY` | see [Identity](identity.md) | Which identity runs when `infra/identity.yaml` declares both. `dev` runs in Development only. |
| `--version` | | | Prints the version (the release version, followed by `+` and the Karu source commit) and exits with 0. It must be the only argument. |
| | `KARU_MODEL_COMMIT` | git lookup | The model commit stamp, used instead of asking git (see [Overview](overview.md#the-model-commit-stamp)). |

Empty environment variables count as unset.

> `karu migrate` reads `--datasource` and `KARU_DATASOURCE`, but not `KARU_DATABASE`. If you point the runtime at a SQLite file with `KARU_DATABASE`, pass the same file to `karu migrate --database`.

## ASP.NET Core options

These are standard ASP.NET Core settings. The runtime does not change their meaning.

| Option | Environment variable | Default | Meaning |
|---|---|---|---|
| `--urls <urls>` | `ASPNETCORE_URLS` | `http://localhost:5000` | The addresses to listen on, separated by `;`. Use `http://127.0.0.1:5180` behind a reverse proxy. |
| `--environment <name>` | `ASPNETCORE_ENVIRONMENT` | `Production` | `Development` turns on the development-only features (see [Overview](overview.md#development-and-production)). |
| `--contentRoot <folder>` | | the current directory | Where `appsettings.json` is read from. |
| | `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | off | `true` makes the runtime honour `X-Forwarded-Proto` and `X-Forwarded-For` from a reverse proxy (see [Reverse proxy](reverse-proxy.md)). |
| | `Logging__LogLevel__<category>` | `Information` | Log levels, for example `Logging__LogLevel__Microsoft.AspNetCore=Warning` to drop the per-request lines. |
| | `Kestrel__Certificates__Default__Path`, `Kestrel__Certificates__Default__KeyPath` | | A certificate for an `https://` URL in `--urls`, when the runtime terminates TLS itself. |

> **Content root.** ASP.NET Core watches the content root folder, and all folders under it, for changes to `appsettings.json`. Do not start the runtime with `/` (or another very large folder) as its working directory: on Linux, starting from `/` crashes with `Stack overflow.` and exit code 134. Give the service a small working directory of its own, or pass `--contentRoot`. Service managers such as systemd and launchd start in `/` unless told otherwise, so the examples in [Run as a service](run-as-service.md) set a working directory.

## Settings and secrets

Some model files point at values instead of holding them:

- `infra/identity.yaml`: the provider's `authority`, `clientId` and `clientSecret` (see [Identity](identity.md)).
- `infra/connectors.yaml`: the `settings` of a port binding (see [Connectors and jobs](../build/connectors-and-jobs.md)).

There are two kinds of lookup:

| In YAML | Read from | Example |
|---|---|---|
| `{ setting: "Section:Key" }` | ASP.NET Core configuration: the command line, environment variables (`:` becomes `__`), `appsettings.json` and `appsettings.<Environment>.json` in the content root, and in Development the user secrets store | `{ setting: "Identity:Authority" }` is read from `Identity__Authority` |
| `{ secret: NAME }` | The environment variable `NAME`. In Development only, then the user secrets store `karu-<name in app.yaml>` | `{ secret: KARU_OIDC_CLIENT_SECRET }` |

A secret is never read from `appsettings.json`. An empty value counts as missing.

The runtime resolves only the values it needs: a connector adapter's declared settings, and the provider's three values only when the provider identity runs. A missing value stops the start with exit code 2 and one `KARU709` line per value, pointing at the lookup in the YAML file, for example:

```text
infra/identity.yaml:3:28: error KARU709: provider needs 'authority' from the configuration key Identity:Authority, which has no value; set it in configuration, e.g. the environment variable Identity__Authority.
model has errors; fix them (see `karu validate`) before starting the runtime
```

The messages name the key, never a value. Resolved values are not written to the log, to error responses or to metadata.

An `appsettings.json` in the content root is a convenient place for settings that are not secret:

```json
{
  "Identity": { "Authority": "https://login.example.com/realms/karu", "ClientId": "karu-backoffice" },
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } }
}
```

## The platform schema

Which schema holds Karu's platform tables is not an option of the runtime. It is the `platformSchema` key of the data source in `infra/datasources.yaml`, a lower-case schema name on a `postgresql` data source, for example `platformSchema: karu` (see [Databases](databases.md#keeping-them-in-their-own-schema)). Without it the tables go into the connection's current schema. The connection string variable stays as it is; it needs no schema setting.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | `--version`, or the runtime stopped normally (Ctrl+C, a service stop) |
| 2 | Option, model or configuration problem: a missing or empty option, a model folder or web root that does not exist, model errors (including extensions not built, `KARU912`), an unknown data source, an unset or invalid connection variable, `--database` on PostgreSQL, a development-only feature outside Development, an identity choice the model does not allow, or a missing setting or secret (`KARU709`) |
| 3 | Database problem: application migrations not applied or changed, the model differing from its migration snapshot, a data source that cannot be reached, the platform tables failing to initialise, platform tables in the current schema when `platformSchema` names another, or a `platformSchema` that the connection's `search_path` resolves to (see [Troubleshooting](troubleshooting.md#database-and-migrations)) |

Problems found after startup, such as a port that is already in use, are not one of these codes; see [Troubleshooting](troubleshooting.md). The full list of messages is there too.
