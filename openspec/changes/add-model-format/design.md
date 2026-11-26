# Design: add-model-format

## D1. Why YAML stays

The options and their measurements are in the proposal.
- **JSON** is longer (every key quoted, every brace on its own line) and has no comments, which business analysts need to explain intent.
- **Protobuf** describes data on the wire. Commands, transitions, permissions, conditions, ownership and UI would all need custom options. It also brings mandatory field numbers and has no decimal type.
- **A custom language** would be shorter still, but needs a parser, a language server and a second error-position scheme in place of the free JSON-schema validation in the editor (ADR-0011). It can be reconsidered once the vocabulary changes are done.

YAML flow style is already the short form, so the work is a rule and a tool.

## D2. The style rule

A node is written in flow style when all of these hold; otherwise in block style:
1. It is a map or list whose values are scalars, or lists of scalars (one level, for example `staff: [Support, Admin]` inside `ownership`).
2. No comment is attached to it or inside it.
3. The resulting line, with its indentation and key, fits in 120 characters.
4. Its key is not one of the structural sections: the top-level keys, the entries of `entities`, `commands`, `queries`, `contracts`, `pages` and `scenarios`, and `fields`, `input`, `children`, `sets` and `where` maps. Condition trees with `all`, `any` or `not` are always block style.

Applied (group 2): rule 4 is about maps; a list of scalars may be flow anywhere. "Condition trees" means a map with an `all`, `any` or `not` key, the value of `not` and the branches of `all` and `any`; the comparisons inside a branch (`total: { gt: 0 }`) follow rules 1 to 3. In infrastructure files (`infra/*.yaml`) the top-level keys name data sources, channels and the like rather than sections, so they are not structural there (`default: { dialect: sqlite, file: data/app.db }`). A trailing comment belongs to the entry on its line, so `log: { adapter: LogChannel } # development only` stays one line; a comment on a line inside a map makes that map block style.

Other rules:
- A field map that is exactly `{ type: T, required: true }`, `{ ref: E, required: true }` or `{ value: V, required: true }`, or the same without `required`, is written as `T` or `T?` (ADR-0030). This applies in application files only, and never to a map with other keys.
- Scalars are plain unless YAML 1.2 core needs quotes: an empty string, a leading or trailing space, a value that would read as a number, boolean or null, or one with `: ` or ` #`. Karu's reader is YAML 1.2, so `on`, `yes` and `no` need no quotes.
- Keys keep the author's order (field order is meaningful). Block lists use `- ` at the parent's indentation plus two. The file ends with one newline.

## D3. Comments and the formatter's reader

`ModelYamlReader` drops comments, so the formatter scans with comments kept: YamlDotNet's scanner with `skipComments: false`, the same library the reader uses, so no new package. Each comment is attached to the node that follows it (a full-line comment) or to the node on its line (a trailing comment). Attached comments are written back at the same place relative to their node. A node with an attached or inner comment is block style (D2 rule 2), so no comment is ever moved inside a flow map.

## D4. Safety

`karu fmt` loads the model before and after formatting, in memory. It writes only when both loads succeed with the same diagnostics, an equal metamodel, an equal UI model and an equal migration snapshot. Otherwise it writes nothing and reports the first file that differs. The tests also check that formatting twice changes nothing on every fixture and both samples.

Applied (group 3): the loader reads folders, so "in memory" is a scratch copy of `app.yaml`, `features/`, `infra/` and `themes/` in the temp folder, with the formatted files in it; the model folder is untouched until both loads agree. The comparison is per file first (each loaded tree after type expansion, without positions, quoting or key order within a map, and with `required: false` counted as absent in application files, since `T?` expands to it), then the warnings by file and code, then the JSON of the metamodel, the UI overrides and infrastructure bindings, the effective UI and the migration snapshot.

## D5. Application-wide types

- `app.yaml` (the manifest) may declare `types:` with the `fieldType` definition of `app.schema.json`.
- A bare type name resolves to the feature's own type first, then the application type. A clash is not allowed, so the order never matters: KARU331 at the feature's type, entity or value object.
- `Feature.Name` still means a feature's type. Application types have no prefix.
- `FieldTypeExpansion` collects the application types with the per-feature tables.
- The generator's `Resolution.Expand` reads them from an `app.yaml` among its AdditionalFiles. A model whose features use application types must list `app.yaml`, otherwise KARUG002 says so. The sample extension projects add `app.yaml` to their AdditionalFiles.

## D6. Scope of `karu fmt`

`app.yaml`, `features/*/*.app.yaml`, `*.ui.yaml`, `*.scenarios.yaml` and `infra/*.yaml`. SQL files and migrations are never touched. `--check` is the CI form. The app repository kit gains a `karu fmt` VS Code task, and its `AGENTS.md` lists `fmt` with the other commands and asks agents to run it before committing.
