# Tasks: add-typed-handler-data

Start after the decision-maker accepts ADR-0038.

## Dependency overview

    wave 1:  1 SDK: QueryAll (no dependency)   2 Generator: project queries and data lists (no dependency)
    wave 2:  3 Generator: emit typed calls and write classes (after 1 and 2)
    wave 3:  4 Guide and generator README (after 3)   5 Ecommerce sample (after 3; outside this repository)

Groups 2 and 3 both edit `Projection.cs`, so they run one after the other. Group 1 touches none of their files. No group touches the runtime (`src/Karu.Data`), the loader or the schemas.

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta spec first.
- Commit each group as `add-typed-handler-data: group <n>`.
- No new NuGet or npm package; no Roslyn version change. Emitted code uses C# 11 features at most (`required`, `init`).
- `samples/backoffice` stays unchanged; test with generator fixtures and inline YAML under `tests/`.
- Generated code for a model without `data:` lists must equal the committed goldens (`tests/Karu.Extensions.Generator.Tests/golden`) except for the new per-feature data class, which is emitted only when a target is declared.

## 1. SDK: QueryAll

Dependencies: none.

Files:
- `src/Karu.Extensions.Sdk/HandlerData.cs` (`HandlerDataExtensions.QueryAll`, design D8)
- `src/Karu.Extensions.Sdk/README.md` (one paragraph)
- `tests/Karu.Extensions.Tests` (against `FakeHandlerData`)

- [x] 1.1 `QueryAll` of design D3 and D8: pages of 100 in order, stop at the total or an empty page.
- [x] 1.2 Tests: the "QueryAll against the fake" scenario, an empty result (one call), a total reached exactly on a page boundary.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests`

## 2. Generator: project queries and data lists

Dependencies: none.

Files:
- `src/Karu.Extensions.Generator/Projection.cs` (`Query` projection: name, `from`, `params` with type, enum values, `ref` and required, `select` has `id`, `sql`; `Contract.DataQueries`, `DataCreates`, `DataCommands` in place of `HasData`, kept value-equal)
- `src/Karu.Extensions.Generator/Resolution.cs` (resolve a `data:` target to its feature and declaration; KARUG002 for a target in a feature that is not supplied, design D7)
- `src/Karu.Extensions.Generator/HandlerEmission.cs` (`withContext` reads the new lists instead of `HasData`; output unchanged)
- `tests/Karu.Extensions.Generator.Tests` (`ProjectionParityTests` for queries, `GeneratorDiagnosticTests` for KARUG002, `IncrementalGenerationTests` for a changed query)

- [x] 2.1 Project queries and the three lists; unresolvable or ineligible targets emit nothing (D7).
- [x] 2.2 KARUG002 at a cross-feature `data:` entry whose feature is not supplied.
- [x] 2.3 Tests: the "Cross-feature target without its file" scenario; the parity of query parameter types with the runtime loader; goldens unchanged; an edited query invalidates only its file's projection.

Notes (group 2):
- `Contract.HasData` stays (the `data:` node is present) beside the three lists, so a handler's typed base keeps exactly today's context overload, also for `data: {}`.
- The generator has no `InternalsVisibleTo`, so the projection is tested through its output: the parity of query parameter types with the runtime loader moved to group 3 (`HandlerDataGenerationTests`), where the typed signatures exist.
- Query parameters are `type` (string, int, decimal, bool, date, datetime) or `ref`. The loader has no enum parameter (`MetamodelBuilder.BuildParams`), so D3's enum row does not apply. Defaults apply to enum fields only (KARU312), so D6's "has a default" means an enum default, on the field or its named type.
- Collection commands (ADR-0033) are custom but take a collection item, not their `input:` fields: they get no typed call (use `Run`).
- Group 1's tests are in `tests/Karu.Extensions.Testing.Tests/HandlerDataHelperTests.cs` (fixture `fixtures/handler-data`): `Karu.Extensions.Tests` does not reference `FakeHandlerData`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Generator.Tests -p:UseSharedCompilation=false`

## 3. Generator: emit typed calls and write classes

Dependencies: after groups 1 and 2.

Files:
- `src/Karu.Extensions.Generator/DataEmission.cs` (new: `<Feature>Data` with the query, command and create methods of design D1, D3, D4 and D5; `<Command>Args`, `<Entity>Values` and `<Child>Values` of D6 with `ToValues()`)
- `src/Karu.Extensions.Generator/Emission.cs` (shared type mapping for write members; `<ValueObject>Value.ToParts()` reused)
- `src/Karu.Extensions.Generator/ModelGenerator.cs` (register the new outputs and hint names)
- `src/Karu.Extensions.Generator/Resolution.cs` (KARUG003 for the collisions of D7)
- `tests/Karu.Extensions.Generator.Tests` (new `HandlerDataGenerationTests`: compile and invoke against `FakeHandlerData`; `ConsumerBuildTests`: one typed data call in the cold consumers; `GeneratorDiagnosticTests`: KARUG003)
- `tests/Karu.Runtime.Tests` or `tests/Karu.Data.Sqlite.Tests` (one fixture extension calling the typed methods through the real runtime, including a root with children and a value field)

- [x] 3.1 Query methods of D3 (typed parameters, null optional parameters left out, typed rows from `QueryAll`).
- [x] 3.2 Command and create methods of D4 and D5 with the write classes of D6 (required members, platform fields optional, computed fields absent, enums by name, references as ids, value fields as parts, children as lists).
- [x] 3.3 KARUG003 collisions of D7.
- [x] 3.4 Tests: every scenario of the delta spec, including the rename scenarios as failing consumer builds and the run-time refusal of an undeclared target.

Notes (group 3):
- The rename scenarios run as in-memory compilations (`HandlerDataGenerationTests`: CS1061 at the call, CS1739 for a renamed parameter), and the cold consumers (`fixtures/consumers/all-kinds`) build and run one typed query and create.
- The run-time refusal runs in `Karu.Extensions.Testing.Tests/HandlerDataHelperTests.cs` (same message as the string call, against `FakeHandlerData`) and through the real runtime in `Karu.Runtime.Tests/TypedHandlerDataApiTests.cs` (fixture `typed-handler-data`: 422 `handler` with the runtime's message, the nested create rolled back).
- A command's `args` parameter is required when one of its input fields is required, and `= null` otherwise (D4 has `= null` always, which lets a call skip a required input).
- Collections in `ToValues()` are `List<IReadOnlyDictionary<string, object?>>`, the type the sample's tests read.
- Further KARUG003 cases besides D7's: a query parameter named `data` (the receiver), and a query named `Parameters` or `Rows` (the generated helpers).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Generator.Tests -p:UseSharedCompilation=false && dotnet test tests/Karu.Extensions.Tests && dotnet test tests/Karu.Runtime.Tests && dotnet test Karu.slnx`

## 4. Guide and generator README

Dependencies: after group 3.

Files:
- `src/Karu.Extensions.Generator/README.md` (a "Handler data" section; amend "No write builders ... are generated" to name the handler data exception)
- `docs/guide/build/extensions.md` (its handler data section): typed calls first, string calls as the fallback, named arguments for same-typed parameters, ambiguity across features (D3, Risks)

- [x] 4.1 Document the typed calls with the sample's reservation code, the run-time grant (D2) and KARUG002/KARUG003.

Test: none (documentation); check the links with `grep -n "](.*\.md" src/Karu.Extensions.Generator/README.md` and the edited guide page.

## 5. Ecommerce sample

Dependencies: after group 3. The sample lives outside this repository at `../samples/ecommerce`.

Files:
- `../samples/ecommerce/extensions/Ecommerce.Extensions/Commerce.cs` (typed calls and views; drop `Commerce.All`, `Commerce.One`, `Commerce.Values` where unused)
- `../samples/ecommerce/features/catalogue/catalogue.app.yaml`, `features/customers/customers.app.yaml`, `features/sales/sales.app.yaml` (the four `ById` parameters as `ref:`, design D9)
- `../samples/ecommerce/extensions/Ecommerce.Extensions.Tests/CommerceTests.cs` (only where a test reads a value dictionary that changed shape, for example an enum now sent by name)

- [x] 5.1 Replace every string data call; `migrations check` shows no diff; run `karu fmt`.
- [x] 5.2 All existing scenarios, unit, HTTP and UI tests pass unchanged; record in design D9 whether the `ref` parameters were accepted.
- [x] 5.3 Record the line counts and remaining string calls before and after in this change's proposal.

Notes (group 5):
- The four `ById` parameters stayed `int`: the loader refuses a `ref` parameter compared with `id` (design D9). `karu fmt --check`, `validate` and `migrations check` are clean, and the YAML is unchanged.
- `CommerceTests.cs` changed in two places: the fakes read the `int` parameters with `Convert.ToInt64`, and the snapshot assertion checks that `sku` is left out instead of null.
- `python3 tests/http_test.py --postgres` reads `KARU_ECOMMERCE_TEST_POSTGRES`, which must name a dedicated empty database.

Test: `cd ../samples/ecommerce && tools/prepare.sh && ./tools/karu fmt --check . && ./tools/karu validate . && ./tools/karu migrations check . && ./tools/karu test . && dotnet test Ecommerce.slnx && python3 tests/http_test.py && python3 tests/http_test.py --postgres && python3 tests/http_test.py --ui`
