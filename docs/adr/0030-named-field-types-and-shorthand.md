---
status: proposed
date: 2026-11-24
decision-makers: Karthick
---

# Named field types and a short field syntax

## Context and Problem Statement

Field declarations repeat themselves. The ecommerce sample's sales file declares the same money field (`type: decimal, required: true, min: 0, precision: 12, scale: 2`) twelve times, and the tax class enum four times across three features. A plain required reference takes three lines. The repetition hides what an entity means, and the copies drift apart. How should a model say "this is money" once, and write simple fields in one line?

## Decision Drivers

* Configuration only (design principle 1): no expressions, no inheritance chains
* Existing models keep loading with the same meaning (ADR-0016)
* One interpretation for the runtime and the source generator (D4)
* The editor schema validates both forms (ADR-0011)
* Errors still point at the line the author wrote

## Considered Options

* Named types plus a short field syntax, expanded to the long form before validation
* YAML anchors and merges
* Value objects with one part

## Decision Outcome

Chosen option: "Named types plus a short field syntax, expanded to the long form before validation".

* A feature declares `types:`. Each type is a built-in type with its constraints, for example `Money: { type: decimal, precision: 12, scale: 2, min: 0 }`. There is one level: no type is built on another.
* A field uses a type with `type: Money` or `type: Tax.TaxClass`. It may add per-field keys and narrow bounds, but may not change the type's values, precision or scale.
* A field may be one name: a built-in type, a type, an entity (a reference) or a value object (a value field). A short field is required; `Name?` is optional. The long form keeps `required: false`.
* The loader expands short and typed fields into the long form before any rule runs, so everything downstream is unchanged. The generator resolves them the same way, through a shared grammar file.

Built in change add-field-types.

### Consequences

* Good, because a constraint is written once and every use follows it.
* Good, because the metamodel, migrations, UI metadata and extensions see only the long form. A model can switch between the forms with no migration.
* Good, because the most common field, a required one, is the shortest to write.
* Bad, because the short and the long form have different defaults for `required`. Authors must learn the `?` rule. The guide and the schema descriptions state it.
* Bad, because generated enums and labels stay per field for now, so a shared enum is still several C# types. A later change can add shared enum types.

## Pros and Cons of the Options

### Named types plus a short field syntax

* Good, because it is plain configuration that the schema and the validator can check.
* Bad, because there is a new expansion step to keep in line between the loader and the generator. One shared grammar file and an equal-output test cover it.

### YAML anchors and merges

* Good, because it needs no platform work.
* Bad, because the reader refuses anchors and merges on purpose (KARU105). They don't work across files, and errors would point at the anchor, not the use.

### Value objects with one part

* Good, because value objects already exist.
* Bad, because a value object is a group of columns with its own column naming. One-part value objects would rename columns and change how records are read.
