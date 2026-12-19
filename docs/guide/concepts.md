# Concepts

Karu is a runtime that **interprets** a model. You describe an application in small YAML files kept in Git. The Karu runtime reads them at startup and serves a database-backed HTTP API and a web app for them. No source code is generated. When the model changes, you commit it, migrate the database and restart the runtime.

This page explains the ideas that the rest of the guide relies on.

## Configuration in YAML, logic in C#

YAML holds structure and wiring: entities, fields, commands, permissions, pages and data sources. Anything that needs a loop, a branch or an algorithm is a named **contract** in YAML, implemented by a small C# class in an **extension** project. A price calculation, a validation across fields and a call to an external tax registry are all examples.

The YAML says what a contract takes and returns, so the model stays complete and readable, and the C# can be swapped or tested on its own. See [Extensions](build/extensions.md) and [ADR-0005](../adr/0005-in-process-extensions.md).

## Three models, one direction

A Karu model has three layers. Each layer may only point inward, at the application model.

| Layer | Files | Describes | Usually owned by |
|---|---|---|---|
| Application | `features/<f>/<f>.app.yaml` | Entities, fields, value objects, state machines, commands, rules, approvals, events, queries, permissions, contracts and ports | Business analysts, with developers |
| UI | `features/<f>/<f>.ui.yaml`, `themes/` | Only what differs from the computed UI: pages, views, columns, navigation, action styles, themes | Designers, business analysts |
| Infrastructure | `infra/*.yaml` | Data sources, identity, connector adapters, scheduled jobs, notification channels | Developers, operators |

The application model never mentions the UI or the infrastructure. The UI model refers to application elements, such as `Item`, `LendItem` or `Catalogue.Product`. The infrastructure model **binds** the application's named ports to adapters, for example a `TaxRegistry` port to an HTTP adapter. `karu validate` enforces these rules. See [ADR-0009](../adr/0009-domain-in-application-model.md) and [ADR-0026](../adr/0026-connector-ports-in-application-model.md).

## Features

An application is a set of **features** listed in `app.yaml`, such as `catalogue` and `customers`. Each feature is a folder with one file per layer, plus optional scenario tests and SQL report files:

```text
features/catalogue/
  catalogue.app.yaml
  catalogue.ui.yaml
  catalogue.scenarios.yaml
  BrandSummary.sqlite.sql   BrandSummary.postgresql.sql   BrandSummary.sqlserver.sql
```

Inside a feature, elements are referred to by name, as in `Product`. Across features the name is qualified with the feature, as in `Catalogue.Product`. Names are references, so renaming is a deliberate change that `karu validate` checks everywhere ([ADR-0015](../adr/0015-references-by-name.md)).

## Convention first, override second

Karu computes a default UI from the application model: a list page and a detail form for every entity, buttons for the commands a user may run in the record's current state, and navigation grouped by feature. The UI file holds only the differences. A new field therefore appears in the UI without any UI change ([ADR-0007](../adr/0007-computed-default-ui.md)).

## Rules are enforced on the server

The runtime enforces permissions, required fields, state transitions, conditions and rules on every API call, whatever the client. The web app uses the same metadata only to show and hide things. A command that is not available in the current state answers `notAvailable`, and a role without permission gets `forbidden`.

Deletes are soft: a deleted record keeps its row with a `deletedAt` time and disappears from lists and lookups ([ADR-0022](../adr/0022-soft-delete.md)).

## Git is the system of record

Every change to the model, migrations, themes or extensions is a commit by a named person or agent. The runtime reads the model's commit at startup and stamps it on:
- every API response, as `X-Karu-Model-Commit`;
- the status bar of the web app;
- every audit record.

Any change in the data can therefore be traced to the exact model version that made it.

## Migrations are reviewed SQL

The database schema follows the model, but never silently. `karu migrations add` compares the model with the snapshot it last generated from and writes the next SQL script for each declared dialect (SQLite, PostgreSQL). You review the script, commit it, and apply it with `karu migrate`. The runtime refuses to start against a database that is behind the model. See [Migrations](build/migrations.md) and [ADR-0006](../adr/0006-generated-sql-migrations.md).

## Development and production

The same model runs in both. Development adds conveniences that production refuses:
- dev users that you can switch between without a password;
- a `log` notification channel;
- user secrets for connector settings.

Production needs a real OpenID Connect provider when the model has roles. See [Hosting overview](host/overview.md).

## Who does what

| Role | Typical work | Tools |
|---|---|---|
| Business analyst | Features, entities, commands, permissions, scenarios | Any YAML editor with the schemas, `karu validate`, `karu test` |
| Designer | UI overrides, navigation, themes | `karu ui`, the running app |
| Developer | Extensions, connectors, jobs, migrations review | .NET 10 SDK, the Karu NuGet packages, `karu migrations` |
| Operator | Databases, identity provider, deployment | The release bundle, `karu migrate`, `karu-runtime` |

AI agents work through the same files and commands, and their commits name the person who asked for them ([The application repository](build/app-repository.md)).
