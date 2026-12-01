# Karu.Cli

The `karu` command-line tool for Karu, a model-driven application platform: a YAML model becomes a database, an HTTP API and a web UI.

This package is the CLI only, for developers who have the .NET 10 SDK. Servers use the self-contained bundle of the same release instead. It holds the runtime (`karu-runtime`), the web app, the model JSON Schemas and this CLI, and needs no .NET installed.

## Install

For every project on your machine:

```bash
dotnet tool install --global Karu.Cli
karu --version
```

Pinned per application repository, so that every developer and the CI use the version your server runs:

```bash
dotnet new tool-manifest            # once: writes .config/dotnet-tools.json
dotnet tool install Karu.Cli --version 0.1.3
dotnet karu validate .
```

Elsewhere, `dotnet tool restore` installs the pinned version.

## Commands

| Command | What it does |
| --- | --- |
| `karu validate <folder>` | Check the model folder and print every problem |
| `karu test <folder> [feature]` | Run the model's scenarios in private SQLite databases |
| `karu ui <folder> [feature] [--user <name>]` | Print the effective UI (pages and navigation) as JSON |
| `karu migrations add <folder> [name]` | Write the next SQL migration script for every declared dialect |
| `karu migrations check <folder>` | Exit 1 naming each difference between the model, its snapshot and the scripts |
| `karu migrate <folder> [--datasource <name>] [--database <file>]` | Apply pending migration scripts to the data source |
| `karu fmt [--check] <folder>` | Rewrite the model files in the model style |
| `karu --version` | Print the Karu version |

Validate and the runtime load C# extensions from each extension project's `bin/<Configuration>/net10.0/` folder. Build them first. Extension projects use the `Karu.Extensions.Sdk` package of the same version.

## Licence

MIT.
