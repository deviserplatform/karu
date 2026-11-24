# Tasks: add-stacked-sections

## Dependency overview

    wave 1:  1 Model and metadata (no dependency)
    wave 2:  2 Web renderer and docs (after 1)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta specs first.
- Commit each group as `add-stacked-sections: group <n>`.
- No new NuGet or npm package. No application or infrastructure model change.

## 1. Model and metadata

Dependencies: none.

Files:
- `schemas/ui.schema.json`
- `src/Karu.Metamodel/Ui/UiOverrides.cs`, `src/Karu.Model/MetamodelBuilder.cs`, `src/Karu.Model/Rules/UiRules.cs`
- `src/Karu.Ui/UiMetadata.cs`, `src/Karu.Ui/EffectiveUi.cs`
- `tests/Karu.Model.Tests/UiLoadingTests.cs`, `tests/Karu.Ui.Tests/`

- [x] 1.1 `SectionDef.Layout` parsed from `layout`, default `grid`; the schema check refuses other values.
- [x] 1.2 `UiSection.Layout` in metadata; create pages copy it; the untitled section is `grid`.
- [x] 1.3 Tests: a stacked section loads, an unknown layout is an error at the value, and metadata carries the layout.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Ui.Tests`

## 2. Web renderer and docs

Dependencies: after group 1.

Files:
- `web/src/app/core/metadata.ts`, `web/src/app/templates/form-fields.ts`
- `web/e2e/` (one spec), its fixture model if needed
- `docs/guide/build/ui.md`

- [ ] 2.1 `SectionMeta.layout`; `FormSection.layout`; a stacked section renders one column at compact width.
- [ ] 2.2 Playwright: a stacked section's fields sit one per line and are narrower than a grid section's.
- [ ] 2.3 Guide: the `layout` key with an amounts example.

Test: `cd web && npm run build && npx playwright test`
