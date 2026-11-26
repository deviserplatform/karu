# Tasks: add-model-format

Start only after add-idempotent-commands, add-collection-commands, add-reference-snapshots, add-command-cascades and add-typed-handler-data are done (see the proposal).

## Dependency overview

    wave 1:  1 Application-wide types (no dependency)   2 Formatter core (no dependency)
    wave 2:  3 karu fmt command and kit task (after 2)
    wave 3:  4 Guide (after 1 and 3)   5 Samples (after 1 and 3; ecommerce outside this repository)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta specs first.
- Commit each group as `add-model-format: group <n>`.
- No new NuGet or npm package (the formatter uses YamlDotNet, which Karu.Model already references).

## 1. Application-wide types

Dependencies: none.

Files:
- `schemas/manifest.schema.json` (`types`, reusing the `fieldType` definition)
- `src/Karu.Model/Rules/FieldTypeExpansion.cs` (the application scope, KARU331 for clashes)
- `src/Karu.Extensions.Generator/Projection.cs`, `src/Karu.Extensions.Generator/Resolution.cs` (read `app.yaml`); `samples/backoffice/extensions/*/*.csproj` list `app.yaml` in AdditionalFiles
- `tests/Karu.Model.Tests/FieldTypeTests.cs`, `tests/Karu.Extensions.Generator.Tests/FieldTypeGenerationTests.cs`

- [x] 1.1 Schema, loader resolution order (feature, then application) and the clash check.
- [x] 1.2 Generator: read `types:` from `app.yaml`; KARUG002 names `app.yaml` when it is missing.
- [x] 1.3 Tests: the model-loading scenarios; a generator twin test with an application type.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Extensions.Generator.Tests`

## 2. Formatter core

Dependencies: none.

Files:
- `src/Karu.Model/Format/ModelFormatter.cs` (new), `src/Karu.Model/Format/CommentScanner.cs` (new)
- `tests/Karu.Model.Tests/ModelFormatterTests.cs` (new)

- [x] 2.1 Scan a file with its comments attached to nodes (design D3).
- [x] 2.2 Write it in the style of design D2: flow or block, short fields in application files, YAML 1.2 quoting, key order kept.
- [x] 2.3 Tests: each model-format scenario; formatting twice is stable on every fixture under `tests/Karu.Model.Tests/fixtures` and on `samples/backoffice`; comments are kept byte for byte.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests --filter ModelFormatter`

## 3. `karu fmt` command and kit task

Dependencies: after group 2.

Files:
- `src/Karu.Cli/Program.cs` (`fmt` and `fmt --check`), `src/Karu.Cli/FormatCommand.cs` (new)
- `samples/backoffice/.vscode/tasks.json` (a `karu fmt` task), `samples/backoffice/AGENTS.md` (the `fmt` command, run before committing)
- `tests/Karu.Cli.Tests/FormatCommandTests.cs` (new)

- [x] 3.1 The safety check of design D4: load before and after in memory, compare diagnostics, metamodel, UI model and migration snapshot, then write.
- [x] 3.2 `--check`: list the files, exit 1 when any would change.
- [x] 3.3 Tests: the safe-and-stable and format-check scenarios.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Cli.Tests --filter FormatCommand`

## 4. Guide

Dependencies: after groups 1 and 3.

Files:
- `docs/guide/build/model-style.md` (new), `docs/guide/build/entities-and-fields.md` (application-wide types), `docs/guide/reference/cli.md` (`karu fmt`)

- [x] 4.1 The style rule with examples, why YAML (the measurements), `karu fmt` and `--check`, and application-wide types.

Test: none (documentation); check the links with `grep -n "](.*\.md" docs/guide/build/model-style.md`.

## 5. Samples

Dependencies: after groups 1 and 3. The ecommerce sample lives outside this repository at `../samples/ecommerce`.

Files:
- `../samples/ecommerce/app.yaml` (`Money`, `Count`, `Units`), its feature files (bare type names), and every model file through `karu fmt`
- `samples/backoffice` only if `karu fmt --check` reports changes and the pinned platform tests still pass

- [x] 5.1 Move the shared types to `app.yaml`; run `karu fmt`; the migration snapshot and the UI metadata are unchanged.
- [x] 5.2 Record the line counts before and after in this change's proposal.

Applied: `karu fmt --check samples/backoffice` reports 10 of its 12 files, and formatting them fails 23 pinned platform tests (21 in Karu.Cli.Tests and 2 in Karu.Runtime.Tests, which edit the sample by exact text or line), so `samples/backoffice` is left as written. The ecommerce sample is formatted and passes `fmt --check`, `validate`, `migrations check`, `test` (15 scenarios), `dotnet test` and `http_test.py` (also `--postgres` and `--ui`).

Test: `cd ../samples/ecommerce && tools/prepare.sh && ./tools/karu fmt --check . && ./tools/karu validate . && ./tools/karu migrations check . && ./tools/karu test . && dotnet test Ecommerce.slnx && python3 tests/http_test.py`
