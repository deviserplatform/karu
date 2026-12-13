# Karu

**Build internal business applications from a YAML model.** Karu turns the model into a database, an HTTP API and a web app, with no generated code to maintain.

[![CI](https://github.com/deviserplatform/karu/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/deviserplatform/karu/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/deviserplatform/karu)](https://github.com/deviserplatform/karu/releases/latest)
[![NuGet](https://img.shields.io/nuget/v/Karu.Cli)](https://www.nuget.org/packages/Karu.Cli)
[![Licence: MIT](https://img.shields.io/badge/licence-MIT-blue.svg)](LICENSE)

[User guide](docs/guide/README.md) · [Tutorial](docs/guide/tutorial.md) · [Releases](https://github.com/deviserplatform/karu/releases) · [Contributing](CONTRIBUTING.md)

## Overview

Karu is a model-driven application platform for .NET. You describe an application in small YAML files: its data, commands, permissions, approvals and pages. The Karu runtime reads those files at startup and serves the working application.

YAML holds structure and configuration only. When something needs real logic, such as a price calculation or a call to another system, you write a small C# class and refer to it by name in the model. Everything lives in one Git repository.

```mermaid
flowchart LR
    Y["YAML model<br/>data, commands, permissions, pages"] --> K["Karu runtime"]
    C["C# extensions<br/>calculations, rules, integrations"] --> K
    K --> W["Web app"]
    K --> A["HTTP API"]
    K --> D[("SQLite or PostgreSQL")]
```

The name comes from the Tamil word கரு, "core".

## Why Karu?

Most internal applications need the same things: tables, forms, search, roles, approvals, notifications and an audit trail. Teams usually build them again for every application, then keep the database, the API and the UI in step by hand. The part that is specific to the business is often the smallest part of the code.

With Karu, you write down that specific part and the platform supplies the rest.

- **Spend your time on the business process.** Karu computes the API, list pages, forms, navigation and action buttons from the model. Add a field to an entity and it appears in the UI without any UI work.
- **Keep no generated code.** The runtime interprets the model directly, so there is no scaffolding to regenerate, merge or patch.
- **Let analysts and developers share one source.** Analysts can read and change the YAML, and write tests in it. Developers write C# only where logic is needed.
- **Enforce the rules in one place.** The server checks permissions, state changes and business rules on every API call, whichever client makes it.
- **Trace every change.** Models, migrations and tests are Git commits. Each API response and audit record carries the commit of the model that produced it.
- **Find mistakes before users do.** `karu validate` reports model errors by file and line, and `karu test` runs scenarios against the real engine. The runtime refuses to start when the database is behind the model.
- **Stay in control of your database.** Schema changes are plain SQL scripts that you review and apply yourself. Karu can also work on tables that already exist, without altering them.
- **Run it yourself.** Karu is MIT-licensed, uses only open-source dependencies and runs as a single process on your own server.

### Is it right for your project?

| Karu fits well | Look elsewhere |
| --- | --- |
| Internal tools and back-office applications | Public websites and consumer apps |
| Processes with states, roles and approvals | Applications that need a highly custom UI |
| A web app and API for an existing SQLite or PostgreSQL database | Applications on other databases, such as SQL Server or MySQL |

## Features

| Area | What you get |
| --- | --- |
| [Data model](docs/guide/build/entities-and-fields.md) | Entities, references, child records, value objects and computed fields |
| [Commands and states](docs/guide/build/commands-and-states.md) | State machines, custom commands and business rules |
| [Access control](docs/guide/build/commands-and-states.md#access-control) | Permissions by role, and row filters that limit which records a user sees |
| [Approvals](docs/guide/build/approvals.md) | Approvals in several steps, with escalation |
| [Events, notifications and audit](docs/guide/build/events-and-notifications.md) | Domain events, in-app notifications and an automatic audit trail |
| [Queries and reports](docs/guide/build/queries-and-reports.md) | Queries in YAML, or in SQL when you need it |
| [UI](docs/guide/build/ui.md) and [themes](docs/guide/build/themes.md) | A responsive web app computed from the model, with overrides and your own branding |
| [C# extensions](docs/guide/build/extensions.md) | A typed SDK on NuGet for calculations, rules and handlers, with test helpers |
| [Connectors and jobs](docs/guide/build/connectors-and-jobs.md) | Calls to external systems, and scheduled jobs |
| [Sign-in](docs/guide/host/identity.md) | Any OpenID Connect provider in production, and test users in development |
| [Migrations](docs/guide/build/migrations.md) | SQL scripts generated from model changes, ready for review |
| [Existing databases](docs/guide/build/existing-databases.md) | A model imported from a live schema, and tables mapped without changing them |
| [Scenario tests](docs/guide/build/scenario-tests.md) | Business behaviour tested in YAML, with a private database for each case |

## Installation

### Release bundle (recommended)

The bundle has everything you need to build and host an application: the `karu` CLI, the `karu-runtime` server, the web app and the JSON Schemas for your editor. It needs no .NET runtime and no Node.js.

On Linux or macOS:

```bash
VERSION=0.1.5
PLATFORM=linux-x64      # or linux-arm64, osx-arm64, osx-x64

mkdir -p ~/karu && cd ~/karu
BASE="https://github.com/deviserplatform/karu/releases/download/v$VERSION"
curl -fLO "$BASE/karu-$VERSION-$PLATFORM.tar.gz"
curl -fLO "$BASE/SHA256SUMS.txt"
sha256sum --check --ignore-missing SHA256SUMS.txt      # macOS: shasum -a 256 --check --ignore-missing SHA256SUMS.txt
tar -xzf "karu-$VERSION-$PLATFORM.tar.gz"
export PATH="$HOME/karu/karu-$VERSION-$PLATFORM/bin:$PATH"

karu --version
```

The `export` lasts for the current terminal only. Add the folder to `PATH` in your shell profile to keep it.

The [installation guide](docs/guide/install.md) covers Windows, editor setup and the one extra step macOS needs for unsigned programs. All downloads are on the [releases page](https://github.com/deviserplatform/karu/releases/latest).

### CLI only, as a .NET tool

If you have the .NET 10 SDK, you can install just the CLI from nuget.org:

```bash
dotnet tool install --global Karu.Cli
```

This is enough to validate, test and migrate models. Running an application needs the release bundle.

## Quick start

This example builds a small application for lending equipment. You need the release bundle on your `PATH`.

**1. Create the project.**

```bash
mkdir loans && cd loans
mkdir -p features/equipment infra
```

**2. Add four files.**

`app.yaml` names the application, its features and its roles:

```yaml
schemaVersion: 1
name: loans
label: Equipment loans
features: [equipment]
roles: [Staff, Admin]
```

`infra/datasources.yaml` says where the data is stored:

```yaml
default: { dialect: sqlite, file: data/loans.db }
```

`infra/identity.yaml` adds test users for development:

```yaml
devIdentity:
  users:
    - { name: staff.dev, roles: [Staff] }
    - { name: admin.dev, roles: [Admin, Staff] }
```

`features/equipment/equipment.app.yaml` describes the business:

```yaml
entities:
  Item:
    fields:
      tag: { type: string, required: true, unique: true, max: 20 }
      name: { type: string, required: true, max: 120 }
      status: { type: enum, required: true, values: [Available, OnLoan], default: Available }
      borrower: { type: string, max: 120 }

stateMachines:
  Item.status: { Available: [OnLoan], OnLoan: [Available] }

commands:
  LendItem:
    on: Item
    transition: { from: Available, to: OnLoan }
    input:
      borrower: { type: string, required: true, max: 120 }
    sets:
      borrower: $input.borrower
  ReturnItem:
    on: Item
    transition: { from: OnLoan, to: Available }

permissions:
  Item: { read: [Staff], create: [Admin], update: [Admin], delete: [Admin] }
  LendItem: [Staff]
  ReturnItem: [Staff]
```

**3. Check the model, create the database and start the application.**

```bash
karu validate .
karu migrations add . create_equipment     # writes a SQL script for you to review
karu migrate .
karu-runtime --model . --environment Development --urls http://localhost:5180
```

**4. Open <http://localhost:5180>.** Sign in as `admin.dev` and add an item. Then switch to `staff.dev` and lend it to someone. Staff can lend and return items but cannot create them, and an item on loan cannot be lent again. The API enforces the same rules.

The [tutorial](docs/guide/tutorial.md) continues from here with UI changes, a second migration and scenario tests. It takes about 30 minutes.

## Documentation

| Read | To |
| --- | --- |
| [User guide](docs/guide/README.md) | Find every topic on building and hosting applications |
| [Concepts](docs/guide/concepts.md) | Understand how models, features and the computed UI fit together |
| [Hosting overview](docs/guide/host/overview.md) | Run an application in production |
| [CLI reference](docs/guide/reference/cli.md) | Look up a `karu` command |
| [Extension SDK reference](src/Karu.Extensions.Sdk/README.md) | Look up the C# API |
| [Architecture decisions](docs/adr/README.md) | See why Karu works the way it does |

The repository has two sample applications:

- [samples/backoffice](samples/backoffice): a product catalogue and customer records, with approvals, C# extensions, a connector, a report and a theme.
- [samples/legacy-orders](samples/legacy-orders/README.md): an order system mapped onto a database that Karu did not create.

## Project status

Karu is at version 0.1 and under active development. The model format and the SDK may still change before 1.0, so pin the version you use and read [Upgrading](docs/guide/host/upgrading.md) before you move to a new one.

- **Platforms:** Linux, macOS and Windows, on x64 and arm64.
- **Databases:** SQLite and PostgreSQL.
- **Scaling:** run one runtime instance per application. Sessions are held in memory and are not shared between instances.

## Contributing

Bug reports, questions and ideas are welcome in [GitHub Issues](https://github.com/deviserplatform/karu/issues). To work on the code, start with [CONTRIBUTING.md](CONTRIBUTING.md). It explains how to build Karu from source, run the tests and prepare a pull request.

## Branch protection

CI (`.github/workflows/ci.yml`) only gates merges once `main` is protected. Switch these GitHub settings on by hand (Settings > Branches > branch protection rule for `main`):

- Require a pull request before merging, with 1 required approving review, and dismiss stale approvals when new commits are pushed.
- Require status checks to pass before merging, with the branch up to date: `backend`, `sample`, `web`, `licences` and `agent-trailers`.
- Block force pushes and block deletion of `main`.
- Optionally require review from Code Owners once `.github/CODEOWNERS` exists (copy it from `samples/backoffice/CODEOWNERS.example`).

## Licence

Karu is released under the [MIT Licence](LICENSE).
