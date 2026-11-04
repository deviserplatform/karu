# Design

## Context

See proposal.md for motivation and the extension-sdk delta for behavior. ADR-0004 is the controlling decision; ADR-0005 and ADR-0028 keep invocation and transaction semantics unchanged.

Observed implementation:

- `src/Karu.Extensions.Sdk/Contracts.cs` already has inheritable qualified `[KaruContract]`, calculation/rule/command-handler/event-subscriber bases and stable untyped interfaces. `EntityRecord` is immutable and validates reads. `EventRecord` wraps entity-style event fields and carries source metadata.
- `src/Karu.Extensions/ContractMatcher.cs` already searches inherited attributes and skips abstract classes. Generated bases therefore require no new loader protocol. Keep runtime checks for untyped implementations and stale or mismatched assemblies.
- `src/Karu.Extensions/SchemaMap.cs` synthesizes command input records, supports multiple commands per handler, supports cross-feature event inputs, exposes nullable entity ids, and deliberately excludes `deletedAt`. Preserve these facts; do not copy spike assumptions about reference keys or child collections.
- `src/Karu.Model/Yaml/YamlTree.cs` combines event-based YAML parsing, source positions, diagnostic production, scalar resolution and a Newtonsoft JSON/schema adapter. It cannot be linked wholesale into a netstandard2.0 generator without bringing runtime model dependencies into the compiler. Its duplicate/anchor/alias/multiple-document behavior is stronger than the spike's reader.
- `Directory.Build.props` supplies net10.0, nullable and warnings-as-errors. The generator must override its framework and implicit-usings settings. The SDK boundary tests explicitly forbid SDK package/project references.
- The sample already has all four contract kinds and unit/API coverage. No tracked CI workflow exists; introduce one scoped to this SDK consumer gate, rather than assuming a workflow is available to edit.

## Goals / Non-Goals

Goals:

- An additive typed authoring layer on the exact record objects and invocation results the runtime uses today.
- Compiler errors at extension overrides/member accesses after YAML changes; useful YAML diagnostics when generation itself is impossible.
- Real project-reference and local-package consumer builds, including negative dependency and rename experiments, not just generator snapshots.
- Reuse proven spike mechanisms while adapting to the production model and retaining its diagnostics.

Non-goals:

- No model schema, new YAML keywords, migration, database, frontend, permission, transaction or wire-format change.
- No ORM, mutable generated entity, generated application runtime or generated business logic.
- No child collections, aggregates or future extension kinds from illustrative design-plan YAML that the current model does not support.
- No compile-time guarantee for arbitrary string dictionaries, deliberate use of the untyped escape hatch, a manually replaced binding attribute or stale binaries. Existing runtime checks remain authoritative there.
- No publication to NuGet.org, runtime SDK packaging overhaul, model folder discovery in the compiler, or editor/IDE support beyond ordinary compiler diagnostics.

## Decisions

### D1. Port the spike; do not reference it

Reuse map (all destinations below are planned production files, not existing APIs):

| Spike source | Production adaptation |
| --- | --- |
| `spikes/extensions/src/Karu.Sdk.Generator/ModelGenerator.cs` | New `src/Karu.Extensions.Generator/ModelGenerator.cs` plus small projection/emission helpers: AdditionalTexts pipeline, value-equatable results, typed views, enums, constants and attributed contract bases |
| `spikes/extensions/src/Karu.Sdk.Generator/Karu.Sdk.Generator.csproj` | New generator project: netstandard2.0, private pinned Roslyn dependencies, analyzer project-reference dependency target, and actual package layout |
| `spikes/extensions/src/Karu.Sdk/Extensions.cs` | Add `TypedContracts.cs` to the production SDK: record-view abstraction and generic calculation/rule bridge, using `EntityRecord`, not the spike's `Record` |
| `spikes/extensions/shared/ModelYaml.cs` | Reuse the one-linked-source organization, not the simpler parser implementation; extract the production reader as D2 describes |
| `spikes/extensions/scripts/rename-experiment.sh` | Port copy/mutate/build/restore/hash assertions into automated consumer tests and an executable documented sample command |
| `spikes/extensions/tests/Karu.Extensions.Tests/ReloadGeneratorTimingTests.cs` | Adapt incremental input-change and generated-output checks; no spike timing benchmark becomes a product SLA |

Never link a production project to `spikes/`. The spike's string references, unqualified contract attributes, missing platform-id handling and unsupported child traversal are not copied.

Alternative rejected: a fresh generator design or a direct spike project dependency. Both lose useful tested mechanisms or introduce throwaway code into production.

### D2. Extract one low-level YAML reader; retain runtime adapters

Create `src/Shared/ModelYamlReader.cs`, explicitly compiled into Karu.Model and the generator. It contains the internal node representation, file/line/column metadata, scalar style/tag and YAML 1.2 scalar classification, parser errors and source-position cleanup, duplicate checking and anchor/alias/merge/multiple-document rejection. Keep it netstandard2.0-safe with explicit using directives, ordinary classes and BCL APIs available on that target. Its only external dependency is YamlDotNet 18.1.0. Keep parser position state local to a parse, safe for concurrent generator execution.

`YamlTree.cs` retains the public `YNode`, `YamlFile`, pointer/token mapping, JSON conversion and current diagnostics API. Adapt shared nodes/diagnostics into these existing public types; do not make all existing validators depend on new internal types. Scalar-to-JSON conversion uses shared classification while retaining the current numeric conversion policy; this change must not alter numeric semantics. No Newtonsoft, NJsonSchema, Karu.Model or metamodel assembly is loaded by the generator.

The generator projects only the application declarations it needs from this same tree: entities/fields/enums, contracts, commands and their inputs, events and event references. It is not a replacement for full runtime schema/layer validation. It validates shapes and references required to generate safely and never silently interprets an unknown kind/type as a supported one. Test reader parity on runtime fixtures: empty YAML, scalar types and tags, duplicate keys, tabs, unclosed flow values, anchors, aliases, merges and multiple documents. Runtime diagnostic codes/messages/positions stay stable.

Alternative rejected: keeping the spike's simplified reader beside the runtime reader, or bundling the entire runtime validator and its package graph as an analyzer dependency. The former violates ADR-0004; the latter violates the intended small compiler boundary and package constraints.

### D3. A deterministic, model-only incremental pipeline

Filter `AdditionalTextsProvider` for `.app.yaml`; read content through `GetText(cancellationToken)`, never `File.ReadAllText` or directory scanning. Unavailable text must not become silently successful generation; empty YAML follows the shared reader's existing empty-mapping behavior. Parse per file into immutable/value-equatable projections, then combine sorted projections for cross-feature event resolution and global generated-name checks. Honor cancellation rather than converting it into a YAML error. Do not combine with the whole C# compilation: generated declarations depend on application inputs only.

Feature qualifiers match `Karu.Metamodel.Naming.PascalCase`, not the spike's different casing rule. Implement the small equivalent within generator projection and test against the actual metamodel for catalogue, hyphenated and acronym-containing feature names. Field property casing uppercases the first character and preserves the remaining camelCase (warrantyMonths -> WarrantyMonths). Escape C# keywords and string literals using Roslyn facilities. Use fully qualified framework/SDK/type names in emitted code. Generated namespaces are `Karu.Generated.<FeatureQualifier>`, avoiding the existing runtime `Karu.Model` namespace.

Use deterministic per-declaration hint names based on qualified identity, not absolute paths or hashes with process-dependent randomization. Detect duplicate feature identities and collisions across entities, enums, command input types, event views, contract bases and infrastructure members before emitting the affected declaration. Reordered AdditionalFiles produce identical output. No absolute workspace paths, timestamps or machine-specific data in generated source. Per-file incremental equality avoids reparsing unchanged files; a referenced feature change can legitimately regenerate dependent output.

Generator-owned error diagnostics:

| Code | Meaning | Message shape |
| --- | --- | --- |
| KARUG001 | Unreadable or invalid YAML | `Cannot generate typed API: <reader message>.` |
| KARUG002 | Unsupported projection shape/type or unresolved reference | `Cannot generate typed API for '<qualified element>': <reason>.` |
| KARUG003 | Generated identifier collision | `Cannot generate '<symbol>': names collide after C# conversion (<names>).` |

All are errors at the offending additional-file node, with accurate text span/line span. The original shared reader code can appear in the reason for parity assertions. These do not replace runtime KARU codes or reuse the spike's already-occupied KARU001/KARU002 names. Missing cross-feature event input asks the author to include the feature's `.app.yaml` as AdditionalFiles. Other application sections remain the runtime validator's responsibility.

### D4. Entity views and additive SDK bridges

Generate `public readonly partial struct Product` with a checked constructor/Wrap method over the existing `EntityRecord`, an underlying `Record` accessor, qualified `EntityName`, nullable `Id`, typed property per declared field and nested `Fields` constants. Reject wrapping an entity with the wrong qualified identity. Do not allocate or copy record values; the view delegates reads to the record. `deletedAt` stays hidden because SchemaMap excludes it.

Add SDK `IRecordView<TSelf>` with static `Wrap(EntityRecord)` and generic `Calculation<TIn,TOut>` / `Rule<TIn>` adapters constrained to views. Derive them from the existing `Calculation<TOut>` and `Rule` bases, respectively; seal the untyped overrides and forward to typed abstract methods, without changing any existing base signatures. This preserves the existing base-chain matching and interface implementation. This is runtime SDK code requiring no additional assembly or package. Generated bases inherit those generic adapters; their attributes carry the model's qualified contract identity.

Field mapping:

| Model | Typed property |
| --- | --- |
| string | string / string? |
| int | int / int? |
| decimal | decimal / decimal? |
| bool | bool / bool? |
| date | System.DateOnly / System.DateOnly? |
| datetime | System.DateTime / System.DateTime?; existing UTC check unchanged |
| enum | generated `<Entity><Property>` enum / nullable enum, exact name conversion from record string |
| ref | SDK RecordRef / RecordRef?, retaining id and display, never a target-entity load |
| implicit id | long? through record.Id, not a declared YAML field |

Required properties throw a field-specific error if the underlying value is null; required is a model promise, not evidence that a test helper or partial input populated it. Optional properties stay nullable even with YAML defaults. Preserve computed properties in the view, but access on a calculation record continues to throw the existing ComputedFieldException. This avoids inventing a second entity view per call context.

Calculation bases fix the CLR output, including DateOnly and UTC DateTime. Use nullable output forms for value types and string? to preserve the existing 'null is a valid calculation result' contract; the sample's bool override becomes bool? and still returns true/false. Schema matching already compares underlying nullable types; test that assumption. Rule returns RuleResult unchanged. Typed authoring deliberately cannot override the untyped adapter path to bypass wrapping.

Alternative rejected: independent generated DTOs, mutable properties, reference navigation or bespoke serializers. They duplicate state and change runtime semantics.

### D5. Typed handler and event bases preserve today's model

Generate `RepriceProductInput` over the command input EntityRecord, with `CommandName`, `Record`, `Wrap` and typed fields/constants, but no entity id. Generate inputs for every declared command, including explicit standard commands with no business fields. For `ApplyPriceChangeCommandHandler`, inherit the existing CommandHandler and emit a sealed untyped Handle override dispatching on `input.Entity` to abstract typed `Handle(Product, RepriceProductInput)`. One overload per bound command handles shared contracts with differing inputs; no union, intersection or first-command shortcut. Wrong command input is a qualified-name error. All typed overloads return HandlerResult. An unused handler contract still gets an attributed abstract base; its sealed untyped dispatcher rejects invocation because no command binds it, preserving the current unused-contract warning rather than making unused YAML an error.

Generate `<EventName>Event` over EventRecord with Event, SourceEntity, SourceId, Record and typed field access/constants. Its constructor validates the event's qualified identity; events have no required flag today, so scalar fields are nullable, as missing event fields are permitted by the record API. Emit an event bridge directly in `<ContractName>EventSubscriber` deriving from EventSubscriber: a sealed Handle(EventRecord) delegates to abstract Handle(the generated event view), returning SubscriberResult. Resolve cross-feature events using the supplied application set; do not infer an event input from an entity or subscriber source.

The sample uses Product.Fields.Price for handler changes and PriceChange.Fields constants for subscriber write keys, with generated qualified entity/contract constants where applicable. Rule errors use Product.Fields.WarrantyMonths. Results remain the existing untyped result objects: dictionary value checking, permitted subscriber targets and rollback stay runtime responsibilities. Adding strongly typed write builders is out of scope.

Alternative rejected: one generic command input shared by unlike commands, untyped event fallbacks, or a YAML schema change to add handler input contracts. All would weaken correctness or change existing behavior.

### D6. Separate compiler package and real consumer verification

New project/package: `Karu.Extensions.Generator`, targeting netstandard2.0, with `IsRoslynComponent`, extended analyzer rules, explicit using directives, private Microsoft.CodeAnalysis.CSharp 4.14.0, Microsoft.CodeAnalysis.Analyzers 4.14.0 and existing YamlDotNet 18.1.0 (`GeneratePathProperty=true`). Use the existing test framework/package versions when creating tests, not new test infrastructure packages.

Port `GetTargetPathDependsOn` / `TargetPathWithTargetPlatformMoniker` from the spike so analyzer ProjectReference passes both DLLs to csc. Package only the generator and YamlDotNet netstandard2.0 DLL in `analyzers/dotnet/cs`; do not ship Roslyn DLLs there or the generator under lib/. Dependencies are private and do not flow into a consuming extension's runtime. Test ZIP contents and consumer assets/runtime assembly references, not merely project XML. Package restore targets a unique local version/feed/cache per test, avoiding a globally cached package masking a bad bundle.

A new `tests/Karu.Extensions.Generator.Tests` project owns direct Roslyn-driver tests and real consumer process tests. Reuse current xUnit/Microsoft.NET.Test.Sdk versions; Roslyn references are the two permitted new identities. Direct generator tests compile output against real SDK/framework metadata and exercise incremental replacement/removal, signatures, type mappings and diagnostics. Test consumer files are excluded from the test project's Compile glob.

For actual build tests, every child `dotnet build` explicitly passes `-p:UseSharedCompilation=false` (and warnings-as-errors for CS8784/CS8785/CS8032). Serialize process-build tests and give each isolated source/bin/obj/feed/package-cache directories. Run `dotnet build-server shutdown` once before the consumer gate, outside concurrent builds. Do not depend on a warm compiler server or launch global shutdowns per parallel test. Inspect build logs for both generator and parser analyzer arguments on the project-reference path. The package path uses a local package reference to the generator and only a runtime SDK project/reference, never a direct generator project reference. The consumer implements all four kinds and runs a small invocation check. A deliberately parser-stripped package must yield a dependency diagnostic (CS8785 or load equivalent) as well as a failed build; a generic build error is not sufficient proof.

Introduce `.github/workflows/sdk-consumers.yml` for push and pull_request. It installs .NET 10, shuts down build servers, builds/tests consumers with UseSharedCompilation=false and runs the sample experiment. It is a focused SDK gate, not a new PostgreSQL/frontend pipeline. Use the same gate locally. Resolve standard workflow action revisions during implementation; no additional NuGet/npm package is authorized.

### D7. Sample migration and non-destructive rename evidence

The sample project keeps its SDK reference, adds an analyzer-only generator ProjectReference, and supplies `$(KaruModelRoot)/features/**/*.app.yaml`, with KaruModelRoot defaulting to the backoffice root. Generated bases replace hand-written attributes on IsPremium, PremiumNeedsWarranty, ApplyPriceChange and RecordPriceChange; typed properties/constants replace their field strings. Preserve formulas, rounding, rule messages, result wire shapes and test-helper invocation names. No sample YAML edit is required.

Add a sample consumer test that copies extension source/project and application inputs to a unique scratch directory with absolute SDK/generator references. Build baseline, rename warrantyMonths to warrantyPeriodMonths in copied YAML only, build again without cleaning to prove AdditionalFiles invalidation, require nonzero exit and CS1061 for WarrantyMonths at PremiumNeedsWarranty's source line, restore the copied input, and require success. Also cover contract rename and output/input/kind signature drift with focused compile tests. Ensure no stale generated source makes a removed member survive. Log actual command, exit code and matching diagnostics; compare hashes of tracked input files before/after even on failure, and clean isolated work in finally. Do not rebuild into the tracked sample's bin/obj while mutating its model input.

Use a documented filtered `dotnet test` command as the runnable rename experiment rather than maintaining a second shell implementation. Generated source inspection uses EmitCompilerGeneratedFiles only under ignored obj/ and never a source-tree output directory. Check tracked files and unignored outputs, not the absence of the SDK's own normal obj/*.g.cs.

### D8. Groups and wave boundaries

- Group 1: shared parser extraction and runtime parity. No generator consumer required yet.
- Group 2 (after group 1): SDK adapters, generator entity/calculation/rule slice and its own driver tests/docs. Add the generator/test projects to Karu.slnx here.
- Group 3 (after group 2): typed command/event inputs and bases, cross-feature resolution and tests/docs. Existing sample stays untyped through this group.
- Group 4 (after group 3): package/reference bundling, actual consumer harness and focused CI gate with an independent all-kinds fixture. The sample rename CI step is added only by group 5.
- Group 5 (after group 4): sample migration, automated sample rename/recovery and user documentation; all sample-based tests remain green.
- Group 6 (after group 5): integration verification only. No deferred foundational tests or documentation.

Each group owns the tests for its behavior. Sequential waves avoid multiple groups editing the same generator/test project, solution or shared SDK README simultaneously. The parent runs the full backend gate after every wave; no new database-dependent behavior is introduced.

## Risks / Trade-offs

- [Shared parser extraction breaks public nodes or diagnostics] -> Retain runtime adapters and run all existing model tests plus explicit parity cases in group 1 before introducing generation.
- [Generator accepts a subtly different name/null/type] -> Compare projections with runtime SchemaMap and Naming on fixture models; test every scalar type, required/optional, enum and reference. Full runtime validation remains required.
- [Analyzer dependencies accidentally available through another path] -> Isolated package caches, cold nonshared csc, package-content checks and intentionally stripped-bundle negative test.
- [Global input combination reduces incremental granularity] -> Cache per-file parsing with structural equality; combine only for symbol/reference resolution. No arbitrary performance threshold in this change.
- [Nullable outputs/events make overrides more verbose] -> Preserve existing wire semantics rather than incorrectly promising non-null input/output. Document sample bool? and nullable event-field handling.
- [Generated symbols collide with valid model names] -> Explicit deterministic YAML diagnostics, keyword escaping and collision fixtures; never silently rename.
- [Typed API creates false confidence for stale assemblies or dynamic writes] -> Keep current runtime contract/result validation; explain compile-time guarantees and escape hatches in the SDK README.

## Migration Plan

1. Land shared-reader extraction with unchanged loader APIs and passing fixture diagnostics.
2. Add the compiler-only typed API and distribution without changing existing consumers.
3. Prove both analyzer-reference paths with isolated consumers before switching the sample.
4. Migrate and verify the four sample implementations, then run the isolated rename experiment and model validation.
5. Rollback is removing the sample's generator reference/AdditionalFiles and reverting its source to the prior untyped bases. The untyped API is unchanged; no stored data, migration scripts or schema rollback is needed.
