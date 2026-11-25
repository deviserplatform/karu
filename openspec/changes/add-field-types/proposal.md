# Proposal: add-field-types

## Why

Field declarations are the largest part of an application file, and most of them repeat themselves. In the ecommerce sample, `sales.app.yaml` declares `type: decimal, required: true, min: 0, precision: 12, scale: 2` twelve times, and the tax class enum (`Standard`, `Reduced`, `Special`) is declared four times across three features. Even a plain reference takes three lines (`customer: { ref: Customers.Customer, required: true }`). The repetition hides what the entity means, and copies drift: changing the money precision means editing every copy.

## What Changes

- **Named field types.** A feature's application file may declare `types:`. Each type is a built-in type with its constraints, for example `Money: { type: decimal, precision: 12, scale: 2, min: 0 }` or `TaxClass: { type: enum, values: [Standard, Reduced, Special], default: Standard }`. A field uses a type with `type: Money`, or `type: Tax.TaxClass` for a type of another feature. At the field you may add `required`, `unique`, `renamedFrom` and the other per-field keys, narrow `min` and `max`, or pick another `default`. You may not change `values`, `precision` or `scale`.
- **Short field syntax.** A field may be written as one name: `total: Money`, `placedAt: datetime`, `customer: Customers.Customer` (a reference), `shipping: Customers.Address` (a value field). A short field is required. A trailing `?` makes it optional: `order: Order?`. This works for entity fields, command inputs and value-object parts. Value-object parts take built-in types and named types only.
- **Checks.**
  - An unknown name is an error at the name (KARU329).
  - Changing `values`, `precision` or `scale` at the field, or widening `min` or `max`, is an error at that key (KARU330).
  - Within a feature, a type may not share its name with an entity or a value object (KARU331).
  - The JSON schema accepts the new forms, so the editor validates them while you type.
- **Same result as the long form.** Short and typed fields expand to exactly the long form before any other check. So validation, the metamodel, migration snapshots, UI metadata and the web app see no difference. Existing models load unchanged, and `schemaVersion` stays 1.
- **Typed extension API.** The source generator reads `types:` and short fields from the `*.app.yaml` files it is given, and generates the same properties as for the long form.
- **Docs and sample.** The guide's entities-and-fields page documents both forms. The ecommerce sample uses them.

## Result in the ecommerce sample

| File | Before | After |
| --- | --- | --- |
| `sales.app.yaml` | 839 | 578 |
| `catalogue.app.yaml` | 292 | 221 |
| `tax.app.yaml` | 93 | 67 |
| `customers.app.yaml` | 84 | 64 |
| **All application files** | **1,308** | **930** |

The migration snapshot and the UI metadata (`karu ui`) are byte-identical before and after. `Commerce.cs` is unchanged: removing handlers is the job of the later changes (ownership, idempotent commands, collection commands).

## Decisions relied on

- ADR-0030 (new): named field types and short field syntax.
- ADR-0015: references by name. A type is referenced like an entity: `Name`, or `Feature.Name` for another feature.
- ADR-0016: model format versioning. The change is additive, so the version stays the same.
- ADR-0011: editor schemas are the validator's schemas.
- D4 (typed C# from the Roslyn generator): the compiler and the runtime interpret the YAML the same way.

## Models touched

- Application model: a new top-level `types:` section, a short form for fields, and `type: <Name>`.
- UI model: none. Infrastructure model: none.
