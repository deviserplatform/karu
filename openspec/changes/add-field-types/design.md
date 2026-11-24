# Design: add-field-types

## D1. Where types live and what they hold

`types:` is a top-level section of a feature's `<feature>.app.yaml`. It is not in `app.yaml`, because the source generator reads only `*.app.yaml` files. Type names are PascalCase. Each type gives:

- a built-in `type`: `string`, `int`, `decimal`, `bool`, `date`, `datetime` or `enum`;
- the constraints of that type: `min`, `max`, `values`, `precision`, `scale`, and `default` for enums.

A type cannot be a reference or a value object, because a short field can already name those directly. A type cannot be built on another type either. Keeping one level means no cycles and only one place where a constraint is set. A type never holds `required`, `unique`, `renamedFrom`, `computed`, `stored`, `requiredWhen` or `readonlyWhen`. Those describe one use of the type, not the type.

The constraint rules of a long-form field also apply to the type itself: decimal limits, dialect precision, enum values and default. They are reported at the type.

## D2. Using a type

`type: Money` (in the same feature) or `type: Tax.TaxClass` (in another feature) gives the field every constraint of the type. At the field you may:

- add any per-field key: `required`, `unique`, `renamedFrom`, `computed`, `stored`, `requiredWhen`, `readonlyWhen`;
- narrow `min` or `max`. A field `min` lower than the type's `min`, or a field `max` higher than the type's `max`, is KARU330 at that key;
- choose another `default` for an enum. It must be one of the type's values (the existing KARU312).

`values`, `precision` and `scale` are fixed by the type. Declaring any of them at the field is KARU330 at that key, even when the value is the same. Otherwise a copy would look like an override.

## D3. Short field syntax

A field, command input or value-object part may be a single scalar: `Name` or `Name?`. `Name` is one of:

| Name | Expands to |
| --- | --- |
| `string`, `int`, `decimal`, `bool`, `date`, `datetime` | `{ type: <name> }` |
| a type | `{ type: <Name> }`, then D2 |
| an entity | `{ ref: <Name> }` |
| a value object | `{ value: <Name> }` |

A short field is required. With `?` it is optional. This is why short fields are worth writing: most fields are required, and the `?` marks the exceptions. The long form keeps `required: false` as its default, so no existing model changes meaning.

`enum` has no short form, because an enum needs its values. Use a type or the long form. A value-object part may name a built-in type or a type, but not an entity or a value object (the existing value-object rule). A command input may not name a value object (the existing rule).

## D4. Name resolution

A name resolves the same way as references (ADR-0015): `Name` is looked up in the field's own feature, and `Feature.Name` in another feature. A short name may match a type, an entity or a value object, so within one feature these three must have different names. A clash is KARU331, reported at the type. A name that matches nothing is KARU329 at the name, with a did-you-mean when a close name exists.

## D5. Expansion before the rules

`FieldTypeExpansion.Apply(model, limits)` runs first in `ModelRules.Apply`. That is after every file is loaded and schema-checked, and before any other rule. It takes the dialect limits, because each type is checked once there, at the type.

- It builds a symbol table from the raw trees: the types, entities and value objects of each feature.
- It rewrites each short or typed field node into the long-form `YMap`. Every key it creates takes the source position of the node it came from, so later errors still point at the short field.
- The rules, the metamodel builder, migration snapshots and UI metadata run on long-form fields only. So nothing after this step changes, and a short field produces the same `FieldDef` as its long form. A test proves that the snapshot of a short-form model equals the snapshot of its long form.
- A field that does not resolve becomes `{ type: <Name> }` after KARU329 is reported. The field rules skip unknown types, so there is no second error. The metamodel is not built when errors exist.
- The JSON view of each file (`YamlFile.Json`) is used only for the schema check, which has already run, so it stays as it is.

The short-form grammar and the built-in type names are in one shared file, `src/Shared/FieldShorthand.cs`. It is compiled into both Karu.Model and the generator, so the two cannot disagree about what `Order?` means.

## D6. Generator

`Projection.Parse` reads `types:` into the feature projection, and reads short or typed fields as fields with a name still to resolve. `Generate` sees every feature, so it resolves them first (`Resolution.Expand`). That creates new `Feature` projections and never changes the cached ones. Then validation and emission run unchanged. An unresolved name is KARUG002 at the field.

Generated enums stay per field in this change: a field `taxClass` of type `Tax.TaxClass` on `OrderLine` still produces `OrderLineTaxClass`. Enum labels likewise stay keyed per field (`Label.ForEnumValue`). A shared C# enum and shared labels per type are left for a later change, because they change generated names and label keys that extensions and themes already use.

## D7. Schema

- `types` is a new top-level key whose values follow a new `fieldType` definition.
- In `entities.*.fields`, `commands.*.input` and `valueObjects.*.fields`, a value is `type: ["string", "object"]` with a `pattern` for the string form. This is the same technique as `children`. The pattern applies to strings only and the object keywords to objects only, so draft-07 needs no `if`/`then`.
- `field.type` and `valueObjectField.type` become `anyOf: [{ enum: [built-ins] }, { pattern: <Name> }]`, so editor autocomplete still offers the built-in types.
- `SchemaKeywordTests` must still pass.

## D8. Version

The change only adds syntax. Every existing model has the same meaning, so `schemaVersion` stays 1 (ADR-0016).
