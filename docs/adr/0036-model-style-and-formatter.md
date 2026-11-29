---
status: accepted
date: 2026-11-26
decision-makers: Karthick
---

# One model style, enforced by a formatter, and application-wide types

## Context and Problem Statement

Model files mix YAML block style and flow style (`{ key: value }`) with no rule. The same kind of field is one line in one place and four lines in another, and some keys are quoted for no reason. Named types (ADR-0030) belong to a feature, so a type shared by every feature, such as money, has to live in one of them and be written `Catalogue.Money` everywhere else. Should the model switch format to get shorter and cleaner, and how should shared types be declared?

## Decision Drivers

* A short, clean model that business analysts can read and comment
* Editor validation from the JSON schemas (ADR-0011)
* One look across authors and agents, so diffs stay small
* No change of meaning when a file is reformatted

## Considered Options

* YAML with a style rule and a formatter (`karu fmt`)
* JSON
* Protobuf
* A custom model language
* Entities in one central file

## Decision Outcome

Chosen option: "YAML with a style rule and a formatter".
- The rule: block style for structure, flow style for small leaf maps and lists, short fields where possible, and quotes only where YAML 1.2 needs them.
- `karu fmt` applies the rule without changing comments, key order or meaning, and `karu fmt --check` enforces it in CI.
- `app.yaml` may declare `types:` for every feature, used by bare name.
- Entities stay in their features (ADR-0001).

Measured on the ecommerce application files: 893 lines as written, 1,121 in block style only, and 1,582 as JSON.

Built in change add-model-format, after the vocabulary changes add-idempotent-commands to add-typed-handler-data.

### Consequences

* Good, because the shortest existing form becomes the normal one, and every file looks the same.
* Good, because the formatter refuses any rewrite that changes the loaded model.
* Bad, because the formatter needs its own comment-keeping pass over YAML, beside the reader.
* Bad, because a bare type name can now come from the feature or the application; a name clash is an error, so it never means two things.

## Pros and Cons of the Options

### JSON

* Good, because every tool reads it.
* Bad, because it is 77% more lines on the sample, quotes every key, and has no comments.

### Protobuf

* Good, because it has a compact syntax for messages and enums.
* Bad, because commands, transitions, permissions, conditions, ownership and UI would all be custom options. It also requires field numbers and has no decimal type.

### A custom model language

* Good, because it could be the shortest form.
* Bad, because it needs a parser, a language server and its own error positions, in place of the schema validation the editor gives for free. It can be reconsidered after the vocabulary changes.

### Entities in one central file

* Good, because the data model would be visible in one place.
* Bad, because it splits each feature in two, moves lines without removing any, and makes merges harder.

## More Information

* Design: [openspec/changes/add-model-format/design.md](../../openspec/changes/add-model-format/design.md).
* Related: ADR-0001 (feature layout), ADR-0011 (editor schemas), ADR-0030 (named types).
