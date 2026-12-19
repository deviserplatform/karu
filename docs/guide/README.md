# Karu user guide

Karu turns a YAML model, kept in Git, into a database, an HTTP API and a web app. Business analysts describe the application in YAML. Developers add logic as small C# extensions. Operators run it with a single self-contained runtime. This guide is for people who build and host applications with Karu. To work on Karu itself, start with the repository [README](../../README.md).

## Start here

1. [Install Karu](install.md): download a release bundle and set up your editor.
2. [Tutorial](tutorial.md): build, run and test a small application from an empty folder in about 30 minutes.
3. [Concepts](concepts.md): the three models, features, computed UI, migrations and Git as the record.

## Build an application

| Page | For | Covers |
|---|---|---|
| [The application repository](build/app-repository.md) | everyone | Folder layout, naming, ownership, editor and validate task |
| [Entities and fields](build/entities-and-fields.md) | business analysts | Entities, field types, value objects, references, children, computed fields, conditions |
| [Model style](build/model-style.md) | everyone | The style rule, `karu fmt` and `--check`, application-wide types |
| [Commands and states](build/commands-and-states.md) | business analysts | Create, update and delete; custom commands; state machines; rules; permissions; row filters |
| [Approvals](build/approvals.md) | business analysts | Multi-step approvals and escalation |
| [Events and notifications](build/events-and-notifications.md) | business analysts, developers | Domain events, subscribers, notifications, audit trail |
| [Queries and reports](build/queries-and-reports.md) | business analysts, developers | Named queries and SQL report queries per dialect |
| [UI](build/ui.md) | designers, business analysts | Pages, views, columns, navigation, actions; `karu ui` |
| [Themes](build/themes.md) | designers | Restyling the web app with a model theme |
| [Extensions](build/extensions.md) | developers | C# extensions with the Karu NuGet packages; unit tests |
| [Connectors and jobs](build/connectors-and-jobs.md) | developers | Calling external systems through ports, settings and secrets, scheduled jobs |
| [Scenario tests](build/scenario-tests.md) | everyone | Testing behaviour in YAML with `karu test` |
| [Migrations](build/migrations.md) | developers | Generating, reviewing, checking and applying schema changes |
| [Existing databases](build/existing-databases.md) | developers | Mapping entities to existing tables and views: the storage file, keys, delete strategies, read-only entities, `karu db verify` |

## Host an application

| Page | Covers |
|---|---|
| [Overview](host/overview.md) | What runs where; Development and Production |
| [Runtime configuration](host/configuration.md) | Every option and environment variable of `karu-runtime`, and exit codes |
| [Databases](host/databases.md) | SQLite, PostgreSQL and SQL Server, applying migrations, platform tables, backups |
| [Identity and sign-in](host/identity.md) | Development users and OpenID Connect providers |
| [Reverse proxy and TLS](host/reverse-proxy.md) | Running behind nginx or Caddy |
| [Running as a service](host/run-as-service.md) | systemd, launchd and Windows |
| [Upgrading](host/upgrading.md) | Deploying model changes and new Karu versions |
| [Troubleshooting](host/troubleshooting.md) | Startup refusals, diagnostics and common mistakes |

## Reference

- [CLI reference](reference/cli.md): every `karu` command, its arguments and its exit codes.
- [Model files](reference/model-files.md): every file kind, its schema and where it is explained.
- [Extension SDK reference](../../src/Karu.Extensions.Sdk/README.md): the full C# API.
- [Architecture decisions](../adr/README.md): why Karu works the way it does.

## A complete example

`samples/backoffice` in the Karu repository is a two-feature application (a product catalogue and customers). It has:
- extensions, a connector and approvals;
- views, a SQL report and a theme;
- scenario tests and migrations for SQLite, PostgreSQL and SQL Server.

Most examples in this guide come from it. `samples/legacy-orders` shows the other case, entities mapped onto an existing database (see [Existing databases](build/existing-databases.md)).
