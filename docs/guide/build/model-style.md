# Model style

Every model file is written in one style, so that every file looks the same, whoever or whatever wrote it. You do not
have to learn the style by heart: `karu fmt` rewrites the files into it, and `karu fmt --check` tells CI when a file
is not in it. This page describes the rule, the command, and application-wide types, which keep shared types out of
any one feature.

## Why YAML

A model could be JSON, protobuf or a language of its own. It stays YAML because YAML is already the short form. On the
ecommerce sample's application files, as of the change that added this page:

| Form | Lines |
| --- | --- |
| Mixed block and flow style, as written | 893 |
| Block style only | 1,121 |
| JSON | 1,582 |

- **JSON** quotes every key, puts every brace on its own line, and has no comments. Business analysts need comments to
  explain intent.
- **Protobuf** describes data on the wire. Commands, transitions, permissions, conditions, ownership and UI would all
  be custom options, and it has no decimal type.
- **A language of its own** would be shorter, but it needs a parser, a language server and its own error positions,
  where YAML gets editor checks from the JSON schemas for free.

So the work is a rule and a tool. The decision is ADR-0036.

## The rule

YAML has two styles: block style, with one key per line, and flow style, with `{ key: value }` or `[a, b]` on one
line. The rule picks one for every map and list.

**Block style for the structure.** These are always block style:
- the top-level sections of a file (`entities`, `commands`, `pages`, ...);
- each entry of `entities`, `commands`, `queries`, `contracts`, `pages` and `scenarios`;
- the `fields`, `input`, `children`, `sets` and `where` maps;
- condition trees: a map with `all`, `any` or `not`, the value of `not`, and the branches of `all` and `any`;
- any map or list with a comment inside it.

**Flow style for small leaves.** A map or list is written on one line when:
- its values are scalars, or lists of scalars (one level, such as `staff: [Support, Admin]`);
- no comment is attached to it or inside it;
- the line, with its indentation and key, fits in 120 characters.

Otherwise it is block style.

```yaml
entities:
  Cart:
    fields:
      owner: { type: string, max: 300, unique: true }
      status: { type: enum, values: [Open, CheckedOut], default: Open }
    ownership: { field: owner, staff: [Support, Admin] }
commands:
  CheckOut:
    on: Cart
    availableWhen:
      all:
        - status: Open
        - total: { gt: 0 }
```

In infrastructure files (`infra/*.yaml`) the top-level keys name data sources, channels and the like, not sections,
so a small one stays on one line: `default: { dialect: sqlite, file: data/app.db }`.

**Short fields.** In application files, a field that has only `type`, `ref` or `value`, perhaps with `required`, is
written as a name: `T` when it is required, `T?` when it is not. See
[Named types and short fields](entities-and-fields.md#named-types-and-short-fields).

```yaml
      customer: Customers.Customer # was { ref: Customers.Customer, required: true }
      note: string? # was { type: string }
```

**Quotes only where YAML 1.2 needs them.** A key or value is quoted when it would otherwise read as something else:
an empty string, a leading or trailing space, text that would read as a number, a boolean or null (`'1'`, `'true'`,
`'null'`), or text with `: ` or ` #` in it. Karu reads YAML 1.2, so `on`, `yes` and `no` are plain words and need no
quotes: write `on: Cart`, not `'on': Cart`.

**Everything else.** Keys keep the order you wrote them in; the order of fields is meaningful. Indentation is two
spaces, and a list's dashes are indented two spaces under their key. Blank lines between entries are kept (at most
one). A file ends with one newline.

## Comments

`karu fmt` keeps every comment, character for character. A comment on its own line stays above the entry that
follows it. A comment at the end of a line stays at the end of that entry's line. A comment inside a small map makes
the map block style, so the comment never moves inside a `{ ... }`:

```yaml
      owner:
        type: string
        max: 300 # the identity provider's longest subject
```

## karu fmt

```text
karu fmt <folder>
karu fmt --check <folder>
```

`karu fmt` rewrites every model file of the application: `app.yaml`, `features/*/*.app.yaml`, `*.ui.yaml`,
`*.scenarios.yaml` and `infra/*.yaml`. It never touches SQL files or migrations. It prints `formatted <file>` for each
file it changed, or `all <n> model files are formatted`.

It changes the layout of a file, never its meaning. Before writing, it loads the formatted model on the side and
compares it with the model as it is: each file, the warnings, the metamodel, the UI and the migration snapshot. If
anything differs it writes nothing and names what differs. It also writes nothing for a model with errors: fix them
first (see `karu validate`). Formatting a formatted folder changes nothing.

`karu fmt --check <folder>` writes nothing. It lists the files that would change and exits 1 if there is one, so CI
can refuse an unformatted model. Run `karu fmt` before committing; the app repository's VS Code task
**Karu: format model** does the same.

## Application-wide types

Some types belong to no feature: money, a count, a percentage. Declare them in `app.yaml`, and every feature uses them
by their bare name:

```yaml
# app.yaml
schemaVersion: 1
name: shop
features: [catalogue, sales]
types:
  Money: { type: decimal, precision: 12, scale: 2, min: 0 }
```

```yaml
# features/sales/sales.app.yaml
entities:
  Order:
    fields:
      total: Money
```

A bare name is looked up in the feature's own `types:` first, then in `app.yaml`. A feature may not declare a type,
entity or value object with the name of an application type (KARU331), so a name never means two things. A feature's
type is still written `Feature.Name` in other features; an application type has no prefix.

Typed extensions read the application types too: list `app.yaml` in the extension project's `AdditionalFiles` (see
[Extensions](extensions.md)).

## Next steps

- [Entities and fields](entities-and-fields.md): field types, named types and short fields.
- [The application repository](app-repository.md): the editor, the tasks and CI.
- [CLI reference](../reference/cli.md#fmt): `karu fmt` and its exit codes.
