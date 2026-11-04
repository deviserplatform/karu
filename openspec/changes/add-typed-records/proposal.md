# Proposal

## Why

The untyped extension SDK leaves YAML field and contract mistakes to load or call time. ADR-0004's proven generator can now make the sample's calculations, rules, command handlers and event subscribers compiler-checked without duplicating the application model or committing generated source.

## What Changes

- Add an opt-in Roslyn incremental generator reading `*.app.yaml` supplied as AdditionalFiles. Generate read-only typed entity views, field-name constants, enum types, command-input and event views, and one abstract implementation base for every declared calculation, rule, commandHandler and eventHandler contract.
- Keep the existing untyped SDK, invoker, JSON wire format and load-time validation. Generated bases fix qualified contract name, kind, input and output and bridge to the existing interfaces; typed and untyped extensions coexist.
- Extract the runtime's YAML parsing core into one netstandard2.0-compatible source file linked by the runtime model loader and generator. Preserve the current loader's diagnostics and JSON/schema adapter; do not add a second, simplified YAML parser.
- Port and adapt the earlier `spikes/extensions` generator, linked-reader pattern, analyzer dependency bundling and isolated rename experiment. Production projects never reference spike projects or files.
- Ship the generator and the already-used YamlDotNet DLL together under `analyzers/dotnet/cs` in the generator package; support the repository's analyzer project-reference path as well. Test real consumers with `UseSharedCompilation=false`, including a cold package-consumer build, and add a CI gate.
- Migrate all four sample implementations to generated bases and typed reads without changing sample behavior. Automate a successful build, a YAML field rename causing a C# member error, and a restored successful build, using an isolated copy rather than modifying tracked YAML.

## Capabilities

### New Capabilities

None. Typed authoring extends the existing extension SDK capability.

### Modified Capabilities

- `extension-sdk`: opt-in compile-time typed views and contract bases; shared YAML interpretation; analyzer distribution; compatibility and sample rename/build evidence. Clarify that the dependency-free runtime SDK remains separate from the optional compiler tooling.

## Impact

- Relies on ADR-0004 (typed views, contract bases, shared reader, dependency bundle and cold consumer builds), ADR-0005 (same in-process invoker), ADR-0015 (qualified names) and ADR-0028 (unchanged subscriber transaction behavior).
- Models touched: application YAML is read at compile time, but its schema, format and tracked contents do not change. UI and infrastructure models are untouched. No migrations or database changes.
- Affected areas: `src/Karu.Model/Yaml`, additive SDK adapters in `src/Karu.Extensions.Sdk`, new `src/Karu.Extensions.Generator`, generator tests, sample extension source/project, solution registration, SDK documentation and a new CI workflow (no tracked workflow currently exists).
- Only newly introduced package identities allowed: `Microsoft.CodeAnalysis.CSharp` 4.14.0 and `Microsoft.CodeAnalysis.Analyzers` 4.14.0 (MIT), as pinned in the earlier spike. Reuse YamlDotNet 18.1.0 already referenced by Karu.Model; its generator reference is private and its DLL is bundled. No other new direct package dependencies or version upgrades; ordinary transitives of the permitted packages remain tool-only.
- No breaking runtime API change. The existing SDK's zero-reference project and assembly boundary tests must continue passing. Generation stays opt-in; no runtime dependency on Roslyn or the generator.
- The broad 'no generated source code' language in the design overview/config means no generated application/runtime implementation or maintained generated files: ADR-0004 explicitly permits compiler-only extension views. Update explanatory SDK/design documentation during implementation, without changing OpenSpec configuration or model schemas.
