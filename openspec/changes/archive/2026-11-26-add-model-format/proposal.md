# Proposal: add-model-format

Implementation order: after changes add-idempotent-commands, add-collection-commands, add-reference-snapshots, add-command-cascades and add-typed-handler-data. Those changes rewrite the sample files, so the formatter and the style rule are applied once, to their result.

## Why

The model files are YAML, and YAML allows two styles: block style (one key per line) and flow style (`{ key: value }` on one line). On the ecommerce application files, as of add-record-ownership:

| Form | Lines |
| --- | --- |
| Mixed block and flow style, as written | 893 |
| Block style only | 1,121 |
| JSON | 1,582 |

Flow style already saves a quarter of the lines. Switching to JSON would add three quarters and lose comments, and protobuf has no words for commands, permissions or conditions. So the format stays YAML. Three problems remain:
- **No rule.** The same kind of field is written on one line in one place and as a four-line block in another, and some keys are quoted for no reason (`'on':`). The files look messier than they are.
- **No tool.** Every author and every agent formats differently, so diffs grow and reviews get harder.
- **No home for shared types.** Named types belong to a feature, so the sample keeps `Money` in catalogue and writes `Catalogue.Money` in sales and tax.

## What Changes

- **A style rule** in the guide. Use block style for the structure: sections, entities, commands, queries, pages, conditions with `all`, `any` or `not`, and anything with a comment inside. Use flow style for a small leaf map or list that holds only scalars or lists of scalars and fits on one line of 120 characters, for example a field, a transition, an ownership or a role list. Use the short field form when a field has no other keys. Quote a key or value only when YAML 1.2 needs it.
- **`karu fmt <folder>`** rewrites every model file of an application into that style.
  - It keeps every comment, the order of keys and the meaning.
  - It refuses to write when the formatted model would load to a different metamodel or UI model. This also refuses a file that does not load.
  - Formatting a formatted file changes nothing.
  - `karu fmt --check <folder>` writes nothing, lists the files that would change, and exits 1 if any would, for CI.
- **Application-wide types.** `app.yaml` may declare `types:`. Every feature uses them by their bare name (`total: Money`). A feature type, entity or value object with the name of an application type is KARU331, so a name never means two things. The source generator reads `app.yaml` like a feature file.
- **Docs and sample.** The guide gets a "Model style" page. The ecommerce sample moves `Money`, `Count` and `Units` to `app.yaml` and is formatted with `karu fmt`. `samples/backoffice` is checked with `karu fmt --check` and reformatted only if the platform tests that pin it allow it.

## Measured (group 5)

The ecommerce sample after add-collection-commands, before and after `karu fmt`, with `Money`, `Count` and `Units` moved to `app.yaml`:

| Files | Before | After |
| --- | --- | --- |
| Application files (`app.yaml`, `features/*/*.app.yaml`) | 887 | 615 |
| `features/sales/sales.app.yaml` | 548 | 391 |
| Every model file (with UI, scenario and infrastructure files) | 1,844 | 1,248 |

The sample had been written mostly in block style since the measurement above, so formatting saves 31% of its application lines. The migration snapshot and the effective UI (`karu ui .`) are unchanged. add-reference-snapshots, add-command-cascades and add-typed-handler-data are not done yet, so the sample is formatted once more when they rewrite it.

## Decisions relied on

- ADR-0036 (new): one model style, enforced by `karu fmt`, and application-wide types.
- ADR-0030: named field types and short fields. This change adds a second scope for types.
- ADR-0011: editor schemas are the validator's schemas. `app.schema.json`'s `types` definition is reused by the manifest schema.
- ADR-0015: references by name. An application type is a bare name with no feature prefix.
- ADR-0001: feature file layout. Entities stay in their features; only types get an application-wide place.

## Models touched

- Application model: `types:` in `app.yaml`. No change to feature files beyond formatting.
- UI model and infrastructure model: formatting only.
