# Tasks

Dependency overview: group 1 -> group 2 -> group 3 -> group 4 -> group 5 -> group 6.
Waves: 1 = group 1; 2 = group 2; 3 = group 3; 4 = group 4; 5 = group 5; 6 = group 6.
These are sequential because generator, test-project and documentation ownership overlaps between groups. Each wave remains buildable; keep the sample untyped until group 5.

Shared implementation rules: Read proposal.md, the extension-sdk delta and design.md before editing. Port the named spike mechanisms into production paths; never reference spike projects/sources. Do not edit openspec/ during delegated implementation. No new package identities beyond Microsoft.CodeAnalysis.CSharp and Microsoft.CodeAnalysis.Analyzers 4.14.0; reuse YamlDotNet 18.1.0 and existing test packages/versions. Keep the SDK project dependency-free, generated source uncommitted, schemas and tracked YAML unchanged. Delegated commits, when authorized by the apply workflow, use `<change>: group <n>`. The parent runs `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx -p:UseSharedCompilation=false && dotnet test Karu.slnx -p:UseSharedCompilation=false` after each wave. Existing PostgreSQL tests run when KARU_TEST_POSTGRES is supplied and otherwise retain their reported skips; this change adds no database-dependent tests. Every spawned consumer build must explicitly disable shared compilation.

All paths marked '(new)' are proposed additions; other paths exist today. A group may split helpers within its listed new source/test directories without expanding behavioral scope.

## 1. Extract the shared YAML reader without changing runtime behavior

Dependencies: none.

Files: `src/Shared/ModelYamlReader.cs` (new); `src/Karu.Model/Yaml/YamlTree.cs`; `src/Karu.Model/Karu.Model.csproj`; `tests/Karu.Model.Tests/SharedYamlReaderTests.cs` (new); `src/Shared/README.md` (new).

Exact verification command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests -p:UseSharedCompilation=false`.

- [ ] 1.1 Extract the production event parser, node/source metadata, scalar classification and parser diagnostic data into the single netstandard2.0-safe linked source described in design D2. Keep per-parse position state local and retain the public runtime tree/JSON/diagnostic adapters. Verify all existing model-loading fixture diagnostics and public tree consumers pass the group command unchanged.
- [ ] 1.2 Add SharedYamlReaderTests covering empty input, plain/quoted/tagged/null/bool/numeric scalars, source spans, duplicate keys, tabs, malformed flow input, anchors, aliases, merge keys and multiple documents, including concurrent calls. Verify parity of code/message/position through the public runtime loader using the group command; do not regenerate fixture expected output to hide regressions.
- [ ] 1.3 Document the shared source boundary, sole YamlDotNet dependency and runtime-only schema/JSON adapters in src/Shared/README.md. Verify Karu.Model explicitly compiles that file and no generator-independent model or schema behavior has changed with the group command and a scoped diff.

## 2. Typed record and calculation/rule foundation

Dependencies: after group 1.

Files: `src/Karu.Extensions.Sdk/TypedContracts.cs` (new); `src/Karu.Extensions.Generator/` (new, generator project, incremental entrypoint, projection/emission helpers and README); `tests/Karu.Extensions.Generator.Tests/` (new, test project, Roslyn compilation helper, EntityViewTests, ContractGenerationTests, GeneratorDiagnosticTests, IncrementalGenerationTests); `tests/Karu.Extensions.Tests/TypedContractTests.cs` (new); `Karu.slnx`. Group 2 owns initial solution registration for both new projects.

Exact verification command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Generator.Tests -p:UseSharedCompilation=false && dotnet test tests/Karu.Extensions.Tests -p:UseSharedCompilation=false`.

- [ ] 2.1 Port the spike's SDK typed-view/generic calculation/rule bridge into TypedContracts.cs, adapting Record to EntityRecord and deriving from the current untyped bases with sealed bridges. Verify typed/untyped invocation parity, inherited binding, null output, wrong-entity wrapping and existing SdkBoundaryTests through TypedContractTests and the group command.
- [ ] 2.2 Create the netstandard2.0 incremental generator with pinned private Roslyn/YamlDotNet references and the group-1 shared source link. Register generator and tests in Karu.slnx, reusing existing xUnit/test SDK versions. Port the spike's AdditionalTexts pipeline and deterministic value-equality approach; verify the generator project builds, ignores non-application inputs and has no runtime-model project dependency using the group command.
- [ ] 2.3 Emit entity views, enums, Fields constants, qualified identity and id, plus calculation/rule bases with inherited qualified attributes. Cover required/optional fields, all six scalar types, exact decimals, refs as RecordRef, hidden deletedAt, enum conversion, missing required values, computed read restrictions and nullable calculation outputs. Verify generated C# compiles and executes against actual SDK types in EntityViewTests and ContractGenerationTests, not only text snapshots.
- [ ] 2.4 Implement KARUG001/002/003 source-positioned diagnostics and deterministic symbol/hint naming from design D3. Test keywords, infrastructure/member/type collisions, same entity names in separate features, malformed YAML parity and Naming.PascalCase parity. Verify no CS8785 crash occurs in GeneratorDiagnosticTests; runtime model tests remain green.
- [ ] 2.5 Add incremental tests for unchanged, changed, added, reordered and removed AdditionalFiles; assert stable output on reorder, cached parsing on unchanged inputs and stale member/type removal. Add negative compilation cases for field/contract rename and calculation kind/input/output changes. Verify their precise compiler diagnostics with IncrementalGenerationTests and ContractGenerationTests.
- [ ] 2.6 Document the foundation's supported inputs, generated namespace, required/optional/null-output semantics, hidden platform fields and untyped compatibility in the generator README. Verify its examples with the group's compilation fixtures; do not migrate the sample or claim handlers/events work before group 3.

## 3. Typed command handlers and event subscribers

Dependencies: after group 2.

Files: `src/Karu.Extensions.Generator/` projection/emission helpers and README; `tests/Karu.Extensions.Generator.Tests/HandlerGenerationTests.cs`, `EventGenerationTests.cs`, `ProjectionParityTests.cs` (new), shared generator test helpers as needed.

Exact verification command: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Generator.Tests -p:UseSharedCompilation=false && dotnet test tests/Karu.Extensions.Tests -p:UseSharedCompilation=false`.

- [ ] 3.1 Project commands and inputs and emit command input views plus a contract base per commandHandler. Dispatch sealed untyped calls by qualified command name to one typed abstract overload per bound command. Verify a two-command shared handler with different inputs, empty explicit-standard input, unknown-command rejection and unused handler contract generation in HandlerGenerationTests.
- [ ] 3.2 Project events and generate nullable field views with event/source identity, and eventHandler bases with sealed EventRecord bridges. Resolve events in other supplied features and reject a missing event feature at its YAML node. Verify both same-feature and cross-feature subscriber compile/invocation cases, wrong-event wrapping and nullable event fields in EventGenerationTests.
- [ ] 3.3 Compare generated field/type/name projections against runtime SchemaMap for entities, custom/standard command inputs and events. Verify handler/result and subscriber/result objects go through existing interfaces unchanged, and negative overrides cannot use a wrong record/input/event or result type in ProjectionParityTests and the group command.
- [ ] 3.4 Extend the generator README with generated handler overloads, all four contract signatures, cross-feature AdditionalFiles requirements and runtime validation limits for dynamic writes. Verify each documented signature against compiling HandlerGenerationTests/EventGenerationTests fixtures; sample source remains unmodified in this group.

## 4. Analyzer distribution, cold consumers and SDK CI

Dependencies: after group 3.

Files: `src/Karu.Extensions.Generator/Karu.Extensions.Generator.csproj`; generator README; `tests/Karu.Extensions.Generator.Tests/ConsumerBuildTests.cs`, `ConsumerBuildHarness.cs`, `AnalyzerPackageTests.cs`, `fixtures/consumers/` (new); generator test csproj fixture exclusions; `.github/workflows/sdk-consumers.yml` (new).

Exact verification command: `export PATH=$HOME/.dotnet:$PATH && dotnet build-server shutdown && dotnet test tests/Karu.Extensions.Generator.Tests -p:UseSharedCompilation=false`.

- [ ] 4.1 Port the spike's GetTargetPathDependsOn dependency target for analyzer project references and add pack items for generator/YamlDotNet DLLs under analyzers/dotnet/cs. Keep tool packages private and Roslyn DLLs out of the analyzer payload. Verify actual ZIP contents, private nuspec dependencies and project-reference analyzer arguments in AnalyzerPackageTests/ConsumerBuildTests.
- [ ] 4.2 Build an isolated real-consumer harness with separate source/bin/obj, local feed/version and package cache, bounded child processes, captured commands/exit codes/output and serialized process tests. Every child build uses UseSharedCompilation=false and fails generator load/crash diagnostics. Verify independent fixture consumers compile all four kinds via both analyzer project reference and a locally packed generator, and run their invocation checks in ConsumerBuildTests.
- [ ] 4.3 Add a parser-stripped local-package negative test with a unique package cache/version. Verify a nonzero build and the actual missing-dependency generator diagnostic (CS8785 or equivalent), not just missing generated-type errors. Verify consumer runtime references do not gain Roslyn/YamlDotNet tooling dependencies using AnalyzerPackageTests and the group command.
- [ ] 4.4 Add the focused .NET 10 push/PR CI workflow: restore, shut down build servers, build the solution and run generator/SDK consumer tests with UseSharedCompilation=false. Do not invoke the sample-rename test until group 5 adds it. Verify its commands locally with the group command and the shared backend gate; inspect workflow syntax/flags and document the local-package recipe in the generator README.

## 5. Migrate the sample and prove a YAML rename breaks the build

Dependencies: after group 4.

Files: `samples/backoffice/extensions/Catalogue.Extensions/Catalogue.Extensions.csproj`, `IsPremium.cs`, `PremiumNeedsWarranty.cs`, `ApplyPriceChange.cs`, `RecordPriceChange.cs`; `samples/backoffice/extensions/Catalogue.Extensions.Tests/CatalogueExtensionTests.cs` (only if additional typed assertions are needed); `tests/Karu.Extensions.Generator.Tests/SampleRenameTests.cs` (new), consumer harness; `src/Karu.Extensions.Sdk/README.md`; `.github/workflows/sdk-consumers.yml`; `docs/adr/0004-extension-model-data-access.md`; `docs/design/karu-design-plan.md`. No tracked application/UI/infrastructure YAML or schema edits.

Exact verification command: `export PATH=$HOME/.dotnet:$PATH && dotnet build-server shutdown && dotnet build samples/backoffice/extensions/Catalogue.Extensions -p:UseSharedCompilation=false && dotnet test samples/backoffice/extensions/Catalogue.Extensions.Tests -p:UseSharedCompilation=false && dotnet test tests/Karu.Extensions.Generator.Tests -p:UseSharedCompilation=false && dotnet test tests/Karu.Runtime.Tests -p:UseSharedCompilation=false --filter 'FullyQualifiedName~SampleExtensionApiTests|FullyQualifiedName~SampleEventApiTests' && dotnet run --project src/Karu.Cli -- validate samples/backoffice`.

- [ ] 5.1 Add the sample's analyzer-only generator ProjectReference and KaruModelRoot-based AdditionalFiles. Replace all four implementations' attributes/bases and string-keyed reads with generated bases, typed views and field constants. Preserve formulas/rounding, exact rule messages, handler changes and subscriber writes, explicitly handling nullable generated calculation outputs/event fields. Verify existing CatalogueExtensionTests and the named runtime sample tests pass with no model changes.
- [ ] 5.2 Port the spike's isolated copy/mutate/restore/hash experiment into SampleRenameTests.Sample_field_rename_breaks_build_and_restores. Copy sample extension source/project and inputs, use absolute dependency paths with isolated output, build baseline, rename warrantyMonths to warrantyPeriodMonths, rebuild without cleaning, assert CS1061 naming WarrantyMonths at the sample rule's source line, restore input and require success. Verify tracked model hashes on all exit paths, capture actual evidence and clean the scratch copy; run `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Generator.Tests -p:UseSharedCompilation=false --filter FullyQualifiedName~SampleRenameTests`.
- [ ] 5.3 Verify generated source stays compiler-only by default and explicit inspection writes under ignored obj/. Add assertions for no tracked generated files, no unignored generated output and no surviving stale generated members after the rename. Verify these in SampleRenameTests and with `git status --short --untracked-files=all` scoped to generated/output paths.
- [ ] 5.4 Update the SDK README with all four typed examples, both reference modes, nullable semantics, retained untyped escape hatch, generated inspection command and the exact filtered rename-test command. Amend ADR-0004's implementation note and the design plan's 'typed generator comes later' statements, clarifying compiler-only views versus runtime code generation. Verify documented signatures against the sample build and the filtered experiment; do not edit OpenSpec config or unrelated historical records.
- [ ] 5.5 Add the filtered sample rename experiment and sample extension tests to the CI workflow with UseSharedCompilation=false. Verify every workflow consumer build/test uses the flag, then run the entire group command and inspect that only intended C#/project/doc/workflow files changed and tracked YAML/schema/migration files remain unchanged.

## 6. Integration verification

Dependencies: after group 5. Files: no new implementation files; fix an integration failure within its owning group's scope rather than introducing a new feature here.

Exact verification command: `export PATH=$HOME/.dotnet:$PATH && dotnet build-server shutdown && dotnet build Karu.slnx -p:UseSharedCompilation=false && dotnet test Karu.slnx -p:UseSharedCompilation=false && dotnet run --project src/Karu.Cli -- validate samples/backoffice`.

- [ ] 6.1 Run the complete backend gate and model validation with the command above; verify all new generator/consumer/sample tests execute, existing SDK boundary and extension load/invocation tests pass, and validation exits 0. Report existing optional PostgreSQL skips honestly rather than claiming they ran.
- [ ] 6.2 Review the packaged analyzer payload and replay the documented filtered sample experiment from a clean build state. Verify successful baseline, exact missing-member failure, successful restoration, dependency-negative test and absence of CS8784/CS8785/CS8032 from positive builds; retain the actual output as review evidence.
- [ ] 6.3 Check `git diff --check`, `git status --short --untracked-files=all` and the scoped diff. Verify no committed/generated declarations, source references into spikes/, runtime SDK dependency additions, schema/YAML/migration changes or accidental package upgrades; report remaining limitations from design.md without expanding scope.
