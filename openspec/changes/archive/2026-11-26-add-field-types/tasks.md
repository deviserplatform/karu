# Tasks: add-field-types

## Dependency overview

    wave 1:  1 Schema, shared grammar and loader expansion (no dependency)
    wave 2:  2 Generator (after 1)   3 Guide (after 1)
    wave 3:  4 Ecommerce sample (after 2; outside this repository)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta specs first.
- Commit each group as `add-field-types: group <n>`.
- No new NuGet or npm package. No UI or infrastructure model change.
- `samples/backoffice` stays unchanged. Platform tests pin it, so new forms are tested with fixture models.

## 1. Schema, shared grammar and loader expansion

Dependencies: none.

Files:
- `schemas/app.schema.json`
- `src/Shared/FieldShorthand.cs` (new), `src/Karu.Model/Karu.Model.csproj` (compile the shared file)
- `src/Karu.Model/Rules/FieldTypeExpansion.cs` (new), `src/Karu.Model/Rules/ModelRules.cs` (runs it first), `src/Karu.Model/Schema/SchemaCheck.cs` (the message for a field that is neither a name nor a block)
- `src/Karu.Model/Diagnostics/Codes.cs` (KARU329, KARU330, KARU331)
- `tests/Karu.Model.Tests/FieldTypeTests.cs` (new), `tests/Karu.Data.Tests/FieldTypeSnapshotTests.cs` (new)

- [x] 1.1 Schema: the `types` key and a `fieldType` definition; fields, command inputs and value-object parts accept the string form; `type` accepts a type name. `SchemaKeywordTests` still pass.
- [x] 1.2 `FieldShorthand`: the grammar `Name` / `Name?`, the built-in type names, and parsing of a short field into a name and an optional flag.
- [x] 1.3 `FieldTypeExpansion.Apply`: a symbol table of types, entities and value objects per feature; rewrite short and typed fields of entities, command inputs and value-object parts into long-form maps with source positions; called first in `ModelRules.Apply`, which has the dialect limits that the type checks need.
- [x] 1.4 Checks: KARU329 for an unknown name (with did-you-mean), KARU330 for a fixed key or a widened bound, KARU331 for a type that clashes with an entity or value object; the field rules (decimal limits, enum values and default, dialect precision) applied to each type at the type; a type declaring a per-field key, a reference or another type is a schema error.
- [x] 1.5 Tests: each short form expands as in design D3; `?` makes a field optional; a type's constraints reach the `FieldDef`; narrowing works and widening fails; fixed keys fail; cross-feature types resolve; an unknown name has one error at the name; the clash is reported; a short-form fixture and its long-form twin give equal metamodels and equal migration snapshots.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Data.Tests && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- migrations check samples/backoffice`

## 2. Generator

Dependencies: after group 1 (shares `src/Shared/FieldShorthand.cs`).

Files:
- `src/Karu.Extensions.Generator/Karu.Extensions.Generator.csproj` (compile the shared file)
- `src/Karu.Extensions.Generator/Projection.cs`, `src/Karu.Extensions.Generator/Resolution.cs`, `src/Karu.Extensions.Generator/ModelGenerator.cs`
- `tests/Karu.Extensions.Generator.Tests/FieldTypeGenerationTests.cs` (new); two existing cases that expected `price: decimal` and `input: {value: int}` to fail now pass as short fields, so they were replaced with forms that still fail

- [x] 2.1 `Projection.Parse` reads `types:`; `ReadFields` accepts the short form and `type: <Name>`, leaving the name to resolve.
- [x] 2.2 `Resolution.Expand` resolves named fields across features into ref, value, scalar or enum fields, without changing cached projections; an unresolved name is KARUG002 at the field.
- [x] 2.3 Tests: a short-form model and its long-form twin generate identical sources; an optional short field is nullable; an enum type produces the per-field enum; an unresolved name reports KARUG002 with its position.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Generator.Tests && dotnet build samples/backoffice/extensions/Catalogue.Extensions`

## 3. Guide

Dependencies: after group 1.

Files:
- `docs/guide/build/entities-and-fields.md`
- `docs/guide/reference/model-files.md` (the application file holds named types)

- [x] 3.1 Named types and the short form, with the money and tax class examples, the `?` rule, narrowing, and the three new codes.

Test: none (documentation); check the links with `grep -n "](.*\.md" docs/guide/build/entities-and-fields.md`.

## 4. Ecommerce sample

Dependencies: after group 2. The sample lives outside this repository at `../samples/ecommerce` and consumes packed packages.

Files:
- `../samples/ecommerce/features/tax/tax.app.yaml` (`TaxClass`, `Percent`), `../samples/ecommerce/features/catalogue/catalogue.app.yaml` (`Money`, `Count`, `Units`), `../samples/ecommerce/features/sales/sales.app.yaml` (`Quantity`, `RequestKey`), `../samples/ecommerce/features/customers/customers.app.yaml`

- [x] 4.1 Declare the types and use short fields throughout; no generated migration (the snapshot is unchanged).
- [x] 4.2 Record the line counts before and after in this change's proposal.

Test: `cd ../samples/ecommerce && tools/prepare.sh && ./tools/karu validate . && ./tools/karu migrations check . && ./tools/karu test . && dotnet test Ecommerce.slnx`
