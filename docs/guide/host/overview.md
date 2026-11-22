# Hosting overview

This page explains what a running Karu application is made of, where each part lives on a server, and what changes between a development machine and a production server. A Karu server runs one process, `karu-runtime`. It reads your model folder, connects to the database and serves the HTTP API and the web app. The other pages in this section cover each part in detail.

## What runs where

| Part | What it is | Where it comes from |
|---|---|---|
| `bin/karu-runtime` | The runtime: the HTTP API, sign-in, scheduled jobs and the web app | The release bundle `karu-<version>-<rid>/` (see [Install](../install.md)) |
| `web/` | The built web app | The same bundle. The runtime serves it by default (see below) |
| `bin/karu` | The CLI. On a server you need it for `karu migrate` | The same bundle |
| Model folder | The folder that holds `app.yaml`, `features/`, `infra/`, `migrations/` and `extensions/` | A git checkout of your application repository |
| Extension DLLs | The C# extension projects under `extensions/`, built to `bin/Debug/net10.0/` or `bin/Release/net10.0/` | Built with the .NET 10 SDK, on the server or on a build machine (see [Extensions](../build/extensions.md)) |
| Database | A SQLite file or a PostgreSQL database | Declared in `infra/datasources.yaml` (see [Databases](databases.md)) |
| Identity provider | Any OpenID Connect provider, for sign-in outside Development | Your organisation (see [Identity](identity.md)) |
| Reverse proxy (optional) | nginx, Caddy or similar, terminating TLS | Your server (see [Reverse proxy](reverse-proxy.md)) |

The bundles are self-contained, so the server needs no .NET runtime and no Node. You need the .NET 10 SDK only where you build the extension projects. Git is optional on the server; the runtime uses it for the model commit stamp (below).

A typical Linux layout, used in the examples of this section:

```text
/opt/karu/karu-0.1.0-linux-x64/     the release bundle
/opt/karu/current -> karu-0.1.0-linux-x64
/srv/backoffice/                    the app checkout (the model folder, extensions built)
/var/lib/karu/                      the runtime's working directory and the SQLite database
/etc/karu/backoffice.env            settings and secrets for the service
```

When `--web-root` and `KARU_WEB_ROOT` are both unset, the runtime serves the `web/` folder next to its `bin/` folder, as long as that folder holds an `index.html`. Without a web root, it serves only the API.

The runtime reads the model folder once, at startup. It does not watch the folder for changes. To apply a model change, stop the runtime, migrate and start it again (see [Upgrading](upgrading.md)).

## Startup order

When it starts, the runtime:

1. Loads and validates the model and the extension DLLs. Any model error stops the start (exit code 2).
2. Checks the web root, selects the data source and checks the environment rules below (exit code 2).
3. Resolves the settings and secrets that connectors and the identity provider need (exit code 2 if one is missing).
4. Checks that every application migration has been applied to the database. It does not apply them; you run `karu migrate` first (exit code 3 otherwise).
5. Applies its own platform tables (`karu_*`) and registers the model's entities in them (exit code 3 if this fails).
6. Starts listening.

The messages for each refusal are listed in [Troubleshooting](troubleshooting.md).

## Development and Production

The runtime uses the standard ASP.NET Core environment: `--environment <name>` or `ASPNETCORE_ENVIRONMENT`. When neither is set, the environment is **Production**. Everything that is not `Development` follows the Production rules below.

| | Development | Production (any other environment) |
|---|---|---|
| Development identity (`devIdentity` in `infra/identity.yaml`) | Allowed, and the default when declared | The runtime refuses to start if `infra/identity.yaml` declares it at all |
| `LogChannel` notification channel | Allowed (writes notification texts to the log) | The runtime refuses to start if a channel uses it |
| A model with `roles` | Can run without a provider | Needs a `provider` in `infra/identity.yaml` |
| Provider authority | `http` allowed | Must be `https` |
| Session and antiforgery cookies | `Secure` only on https requests | Always `Secure`, so the runtime must see https (TLS or a proxy, see [Reverse proxy](reverse-proxy.md)) |
| Secrets | Environment variable, then the `dotnet user-secrets` store `karu-<model name>` | Environment variable only |

A model that declares no `roles` in `app.yaml` runs with access checks off in every environment, and logs `the model declares no roles: access checks are off`. Anyone who can reach such a runtime can read and change every record.

### Preparing the model folder for Production

Karu reads one `infra/` folder; there is no per-environment variant of these files. A model folder that is set up for development usually needs these changes before it starts in Production:

- `infra/identity.yaml`: remove `devIdentity` and keep (or add) the `provider`.
- `infra/notifications.yaml`: remove any channel with `adapter: LogChannel`, and remove it from `defaults`.
- `infra/connectors.yaml`: bind each port to the adapter you want in production. The runtime does not know which adapters are fakes.
- `*.scenarios.yaml`: scenario tests sign in as development users. Without `devIdentity`, `karu validate` and the runtime report `KARU328 ... user 'manager.dev' is not a devIdentity user`, so remove the scenario files from the deployed copy.

One way to keep this repeatable is a deployment branch that holds these changes as commits, so the deployed checkout stays clean and its commit stamp stays meaningful.

## The model commit stamp

Every `/api/` response carries the header `X-Karu-Model-Commit`, and the startup log names the same value:

```text
Karu runtime starting: model backoffice at /srv/backoffice, commit 74066e2b..., data source default, dialect sqlite
```

The value is, in this order:

1. `KARU_MODEL_COMMIT`, when it is set and not empty. Use this when the server has no git, or deploys a copy that is not a git checkout.
2. The `HEAD` commit of the git repository that contains the model folder, with `-dirty` appended when `git status` shows changes inside the model folder.
3. `unknown`, with a warning in the log, for example `'/srv/backoffice' is not inside a Git repository; model commit is unknown.`

Keep the SQLite database and build output out of the tracked files (or out of the model folder) so that they do not mark the commit as dirty.

## Next steps

- [Configuration](configuration.md): every option and environment variable
- [Databases](databases.md), [Identity](identity.md), [Reverse proxy](reverse-proxy.md)
- [Run as a service](run-as-service.md), [Upgrading](upgrading.md), [Troubleshooting](troubleshooting.md)
