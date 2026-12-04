# CLI reference

`karu` is the command-line tool for working on a model folder. It validates the model, runs scenario tests, prints the effective UI, writes and applies migrations, and formats the model files. It never starts a server; that is `karu-runtime` (see [Runtime configuration](../host/configuration.md)).

```text
karu <command>

  validate <folder>
  test <folder> [feature]
  ui <folder> [feature] [--user <name>]
  migrations add <folder> [name]
  migrations check <folder>
  migrate <folder> [--datasource <name>] [--database <file>]
  db verify <folder> [--datasource <name>]
  fmt [--check] <folder>
  --version
```

`<folder>` is the model folder, the one that holds `app.yaml`. Use `.` when you are in it.

Exit codes are the same for every command:

| Code | Meaning |
|---|---|
| 0 | Success |
| 1 | The model has errors, a test failed, the migrations differ, a file is not formatted (`fmt --check`), or the command failed |
| 2 | Usage error: an unknown command, a missing or unexpected argument, or an unknown feature or user. The usage text goes to standard error. |

## Model problems

Every command loads and validates the whole model first. A problem is printed as one line:

```text
features/equipment/equipment.app.yaml:15:16: error KARU206: the list in 'stateMachines' > 'Item.status' > 'Retired' must not be empty
```

The path is relative to the model folder. Any tool that understands `file:line:column: severity code: message` can jump to it, including the VS Code problem matcher in [The application repository](../build/app-repository.md). Commands other than `validate` stop with `model has errors; fix them (see karu validate) first`.

## validate

```text
karu validate <folder>
```

Checks:
- every file against its schema;
- every reference between elements, and the layer rules;
- every data source and query;
- the built extension projects against the contracts the model declares.

It prints every problem with a count, such as `1 error(s), 0 warning(s)`, or `model is valid`. Warnings do not fail the command.

Extensions are loaded from their build output, `extensions/<Project>/bin/Debug/net10.0/` or `bin/Release/net10.0/`, whichever is newer. `karu` never builds them, so run `dotnet build` first ([Extensions](../build/extensions.md)).

## test

```text
karu test <folder> [feature]
```

Runs the scenarios in `features/<feature>/<feature>.scenarios.yaml`, for every feature or only the named one. The feature is a name from `app.yaml`'s `features` list.

Each case runs in its own temporary SQLite database, migrated with the committed SQLite migrations, on a fixed clock. Your own database files are never opened. The output is one `PASS` or `FAIL` line per case, the expected and actual values of a failure, and a summary such as `3 scenario(s), 3 passed, 0 failed`. A selection with no cases prints `0 scenario(s)` and succeeds.

See [Scenario tests](../build/scenario-tests.md).

## ui

```text
karu ui <folder> [feature] [--user <name>]
```

Prints the effective UI as JSON: the application, start route, navigation and pages, with their columns, fields and actions. This is the computed default merged with the `*.ui.yaml` overrides. It is the same metadata the runtime serves to the web app.

Without `--user`, permissions are ignored: every page and every action is shown, even ones that no role may use. That is useful for checking the model as a whole. With `--user`, the UI is shown as that development user from `infra/identity.yaml` sees it, which is how to check what a role really gets. A feature limits the output to that feature's pages. See [UI](../build/ui.md).

## migrations add

```text
karu migrations add <folder> [name]
```

Compares the model with `migrations/model-snapshot.json` and writes the next script for every dialect the model's data sources declare, as `migrations/<dialect>/NNNN_<name>.sql`. It also updates the snapshot. Without a name, one is derived from the change.

It prints the files it wrote, or `no schema changes`. A change that needs a decision, such as converting existing data, is written as a `karu_review(...)` placeholder that you must replace before `karu migrate` accepts the script. A change Karu cannot generate, such as removing an entity, is refused with `unsupported schema changes:` and a list.

See [Migrations](../build/migrations.md).

## migrations check

```text
karu migrations check <folder>
```

Exits 1 when the migrations are out of step with the model. It writes nothing and opens no database, which makes it safe to run in CI. It lists each difference:
- an entity or field added, removed, renamed or changed without a migration;
- a dialect missing a script that another dialect has;
- an unreplaced `karu_review(...)` placeholder.

When everything agrees it prints `migrations match the model`.

## migrate

```text
karu migrate <folder> [--datasource <name>] [--database <file>]
```

Applies the pending scripts of the active data source's dialect, in order, each in its own transaction. It prints `applied NNNN_<name>.sql` per script, or `database is up to date`. A failing script is rolled back and stops the run.

The data source is the one named by `--datasource`, else by the environment variable `KARU_DATASOURCE`, else `default` (see `infra/datasources.yaml`). A SQLite data source writes to its configured file, or to `--database <file>` when given. A PostgreSQL data source reads its connection string from the environment variable its `connectionEnv` names. See [Databases](../host/databases.md).

## db verify

```text
karu db verify <folder> [--datasource <name>]
```

Validates the model, selects the data source as `karu migrate` does (`--datasource`, else `KARU_DATASOURCE`, else `default`) and compares every mapped entity with the database schema. It prints one line per finding, `error`, `warning` or `note` followed by the entity, table and column, then exits 1 when there is an error. Without errors it prints `mapped tables match the model` and exits 0. It only reads the schema: it never writes to the database and never creates a missing SQLite file (it exits 1 saying the file does not exist). A model without mapped entities prints `the model has no mapped entities; nothing to verify`.

```console
$ karu db verify samples/legacy-orders
mapped tables match the model
$ karu db verify samples/legacy-orders --datasource postgres
Data source 'postgres' cannot be reached.
```

An unreachable server prints only the data source's name, never the connection string or part of it. `karu db` without `verify`, or `karu db verify` without a folder, is a usage error (exit 2). The runtime runs the same check at startup (see [Databases](../host/databases.md#mapped-tables)).

## fmt

```text
karu fmt <folder>
karu fmt --check <folder>
```

Rewrites the model files in the model style: `app.yaml`, `features/*/*.app.yaml`, `*.ui.yaml`, `*.scenarios.yaml` and `infra/*.yaml`. SQL files and migrations are never touched. Every comment and the order of keys are kept. It prints `formatted <file>` for each file it changed, or `all <n> model files are formatted`.

Before writing, it loads the formatted files from a scratch copy and compares them with the model as it is: each file, the warnings, the metamodel, the UI and the migration snapshot. When anything differs it prints `karu fmt would change the model: <what>; nothing was written` and exits 1. A model with errors, or a file with a construct models do not allow (anchors, aliases, tags other than `!!str`), is not formatted either.

With `--check` (before or after the folder) it writes nothing: it prints each file that would change and exits 1 if there is one, so CI can refuse an unformatted model. See [Model style](../build/model-style.md).

## --version

```text
karu --version
```

Prints the Karu version, for example `0.1.0+<commit>`. Local builds from source report `0.0.0-dev`. `karu-runtime --version` prints the same value.
