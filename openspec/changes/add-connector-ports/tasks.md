# Tasks: add-connector-ports

## Dependency overview

```text
wave 1:  1 Schemas, metamodel, loading, codes          2 SDK port types and handler context
wave 2:  3 Model rules (after 1)   4 Settings resolver and redaction (after 1)
         5 Adapter matching and loader (after 1, 2)   6 Port gateway and invoker (after 1, 2)
         7 Generator: typed handlers with a context (after 2)
wave 3:  8 Write pipeline: request ids and port failures (after 6)   9 Test helpers with fake ports (after 5, 6)
wave 4:  10 Runtime: startup resolution, gateway wiring, 502 (after 3, 4, 5, 8)
wave 5:  11 Sample model and extension projects (after 3, 7, 9, 10)
wave 6:  12 Sample-based tests, smoke test and docs (after 11)
wave 7:  13 Integration only (after 12)
```

The groups of one wave own disjoint files and test files (design D15), so they can run in parallel worktrees.
`src/Karu.Runtime/RuntimeHost.cs` is edited by group 10 only. `Karu.slnx` is edited by group 5 (wave 2), group 9
(wave 3), group 10 (wave 4) and group 11 (wave 5), one per wave. Groups 11 and 12 run the Playwright gate, each the only web group of its
wave; no group changes the renderer.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change, plus AGENTS.md. Do not edit
  anything under `openspec/`.
- Add no NuGet or npm package. `System.Text.Json`, `System.Net.Http`, `System.Xml.XmlConvert` and the ASP.NET Core
  shared framework (`FrameworkReference Microsoft.AspNetCore.App`, user secrets included) are not packages. Add to the
  schemas only the keywords of design D2 (group 1).
- Commit as `add-connector-ports: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full
  suite green, not only its own project. PostgreSQL cases must run, not skip.
- Frontend gate, for groups 11 and 12: `cd web && npm ci && npm run build && npx playwright test`.
- `samples/backoffice` stays unchanged until group 11. Earlier groups test on code-built models or their own fixture
  folders (for example `tests/<Project>/fixtures/ports-*`).
- Models without `ports`, `uses` and `infra/connectors.yaml` must load, generate, validate, start and answer
  byte-identically: metadata, snapshots, migration goldens, generator goldens, handler JSON and API answers.
- With warnings as errors, new enum members and constructor parameters must keep other projects compiling: add
  explicit arms (throwing where the behaviour belongs to a later group) and keep new parameters optional.
- Never print, log or assert on a real secret; tests use made-up values such as `k-7f3c9a`.
- Give `dotnet test`, the Playwright run and git merges a timeout of 600 s.

## 1. Schemas, metamodel, loading, builder and diagnostic codes

Files:
- `schemas/app.schema.json` (`ports`, `port`, `portOperation`, `portFields`, contract `uses`; design D2),
  `schemas/connectors.schema.json` (new).
- `src/Karu.Model/Schema/SchemaCheck.cs` (embed and name `connectors`; the setting-value message of D2 if needed),
  `src/Karu.Model/ModelLoader.cs` (`LoadedModel.Connectors`, read and validate `infra/connectors.yaml` when present).
- `src/Karu.Metamodel/PortDef.cs` (new), `ContractDef.cs` (`uses`), `FeatureDef.cs`, `AppModel.cs` (design D3);
  `src/Karu.Metamodel/Infra/ConnectorBindingDef.cs` (new).
- `src/Karu.Model/MetamodelBuilder.cs` (feature `ports`, contract `uses`), `MetamodelBuilder.Connectors.cs` (new),
  `BuildResult.Connectors`; `src/Karu.Model/Diagnostics/Codes.cs` (KARU708, KARU709, KARU929–KARU932 with doc comments,
  design D4).
- Tests: `tests/Karu.Model.Tests/SchemaKeywordTests.cs` (seven files); `tests/Karu.Model.Tests/CommandLoadingTests.cs`
  and the fixture `tests/Karu.Model.Tests/fixtures/cmd-schema-events/features/catalogue/catalogue.app.yaml` (replace
  the top-level `ports:` example with `scenarios:`, which stays out of scope, and update the allowed-keys text; leave
  `cmd-schema-handler` as it is, `uses` stays unknown on commands); `tests/Karu.Model.Tests/PortSchemaTests.cs`,
  `ConnectorSchemaTests.cs`, `PortLoadingTests.cs` (new) with fixtures `tests/Karu.Model.Tests/fixtures/ports-valid/`
  (a port with every field type, a cross-feature value object, a handler with `uses`, a binding with both setting
  forms and a timeout) and `ports-nobinding/`; `tests/Karu.Metamodel.Tests/PortMetamodelTests.cs` (new; also extend
  the layer boundary test so `ConnectorBindingDef` stays off `AppModel`).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests && dotnet build Karu.slnx`,
then the backend gate.

- [ ] 1.1 Extend the schemas per design D2. Verify in `PortSchemaTests` and `ConnectorSchemaTests`: "Port without
      operations", "Other port kind", "Misspelt binding key", "Top-level key misspelt", "Literal value", "Lowercase
      secret name", "Both keys", a `uses` item with a bad pattern, and that `SchemaKeywordTests` passes with seven files
      and no forbidden keyword.
- [ ] 1.2 Add the metamodel types of design D3. Verify in `PortMetamodelTests` the constructor refusals (an enum
      field, a value field without parts, `uses` on a rule, an unqualified `uses` name), `QualifiedName`, `FindPort`,
      `ConnectorBindingDef.Empty`, `DefaultTimeout`, and the layer boundary test.
- [ ] 1.3 Build both from YAML. Verify "Sample port loads" and "Value object of another feature" (metamodel shape, on
      the fixture), "Handler uses its feature's port", "Sample binding loads", "Default timeout", "Both forms load",
      no binding file giving `Empty`, and that a model without ports builds exactly as before.
- [ ] 1.4 Add the codes and switch the `cmd-schema-events` fixture. Verify `dotnet build Karu.slnx`, the
      `CommandLoadingTests` theory and the generic `expected.txt` fixture test pass, and the backend gate is green.

## 2. SDK port types and handler context

Files:
- `src/Karu.Extensions.Sdk/Ports.cs` (new, design D6), `Contracts.cs` (`ICommandHandler` default method,
  `CommandHandler` virtual methods), `Invocation.cs` (`HandlerInput` optional `requestId`, `invocation`, `subscriber`;
  `InvocationResult.ForPortFailure` and `Port`), `src/Karu.Extensions.Sdk/README.md` ("Ports" section).
- Tests: `tests/Karu.Extensions.Tests/PortSdkTests.cs`, `HandlerContextTests.cs` (new). Do not edit
  `src/Karu.Extensions/*` (groups 5 and 6).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests --filter "FullyQualifiedName~PortSdk|FullyQualifiedName~HandlerContext|FullyQualifiedName~SdkBoundary|FullyQualifiedName~Wire|FullyQualifiedName~Invocation"`,
then the backend gate.

- [ ] 2.1 `PortValues`, `PortSchema`, `OperationSchema`. Verify "Read the output", "Misspelt output field", a value
      field as `ValueRecord` and as a dictionary of parts, exact decimals, dates, UTC datetimes, nulls, and the JSON
      round trip.
- [ ] 2.2 `HandlerContext`, `IPortClient`, `PortException`, `PortAdapter`, `PortSettingAttribute`, `PortCallContext`,
      `PortSettings`. Verify "Settings printed" (names only), an undeclared key throwing with the declared keys, and the
      safe `PortException` messages for both kinds.
- [ ] 2.3 Handler base. Verify "Existing handler unchanged" (a two-argument handler called through the context form),
      a context-form handler receiving the request id, and that `SdkBoundaryTests` still passes (no new references).
- [ ] 2.4 Wire format. Verify `HandlerInput` JSON is byte-identical without the new properties and round-trips with
      them, and `ForPortFailure` writes and reads `port` while other results never carry it.
- [ ] 2.5 Document ports in the SDK README. Verify the section's handler and adapter examples compile in
      `PortSdkTests` and state the transaction limit and idempotency keys.

## 3. Model rules for ports, uses and bindings

Files:
- `src/Karu.Model/Rules/PortRules.cs`, `UsesRules.cs`, `ConnectorBindingRules.cs` (new), registered in
  `src/Karu.Model/Rules/ModelRules.cs`; `src/Karu.Model/Rules/NameRules.cs` (ports in the KARU505 element-name check,
  KARU305 for port, operation, field and setting-key names); `src/Karu.Model/Rules/ContractRules.cs` only if `uses`
  needs a hook there.
- Do not edit `MetamodelBuilder*.cs` or `Codes.cs` (group 1).
- Tests: `tests/Karu.Model.Tests/PortRuleTests.cs`, `UsesRuleTests.cs`, `ConnectorBindingRuleTests.cs` (new) with their
  fixture folders `tests/Karu.Model.Tests/fixtures/ports-*`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [ ] 3.1 Port declarations (KARU929, KARU305, KARU505). Verify "Port named like an entity", "Misspelt value
      object", "Entity as a port type", `enum` and `ref` as types, a camelCase port name and a PascalCase field name,
      each with code, position and the design D4 message.
- [ ] 3.2 `uses` (KARU930). Verify "Port of another feature", "Port listed twice", a misspelt own port with
      did-you-mean, "Event handler with uses" (message names ADR-0028) and "Calculation with uses".
- [ ] 3.3 Bindings (KARU708). Verify "Binding of an unknown port", "Unqualified binding key", "Used port without
      binding" (no file, and a file without that key), "Unused port without binding", "Timeout too long", `PT0.5S`,
      a non-duration value, and a camelCase-violating setting key (KARU305).
- [ ] 3.4 Run the generic `expected.txt` fixture test and the whole Karu.Model.Tests project. Verify every new
      fixture has its `expected.txt` and existing fixtures are unchanged.

## 4. Settings resolver and redaction

Files:
- `src/Karu.Extensions/Ports/SettingResolver.cs`, `src/Karu.Extensions/Ports/SecretRedactor.cs` (new, design D5;
  `UserSecretsId` in the resolver file); `src/Karu.Model/ConnectorPositions.cs` (new).
- Tests: `tests/Karu.Extensions.Tests/SettingResolverTests.cs`, `SecretRedactorTests.cs` (new);
  `tests/Karu.Model.Tests/ConnectorPositionTests.cs` (new, on the group 1 fixture `ports-valid`).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Tests --filter "FullyQualifiedName~SettingResolver|FullyQualifiedName~SecretRedactor" && dotnet test tests/Karu.Model.Tests --filter "FullyQualifiedName~ConnectorPosition"`,
then the backend gate.

- [ ] 4.1 `SettingResolver`. Verify a setting from configuration, a secret from the environment, a secret from user
      secrets only when the lookup is given, environment before user secrets, empty as missing, only needed keys read
      (a lookup that throws for any other key), "Both missing" in file order, and the D4 KARU709 messages with the
      user secrets id `karu-backoffice`.
- [ ] 4.2 `SecretRedactor`. Verify values of 4 or more characters replaced by `***` (longest first, overlapping
      values), shorter values kept, and texts without values unchanged.
- [ ] 4.3 `ConnectorPositions`. Verify the position of a `secret` and a `setting` value in `infra/connectors.yaml`, and
      the file at 1:1 when the node is not found.

## 5. Adapter matching and extension loading

Files:
- `src/Karu.Extensions/PortAdapterMatcher.cs` (new, design D7), `src/Karu.Extensions/ContractMatcher.cs` (KARU920 for
  a handler overriding neither `Handle`), `src/Karu.Model/Extensions/ExtensionLoader.cs` (overload with the connector
  binding, KARU931/KARU932 positions, `ExtensionLoadResult.Ports` and `Contracts`), `src/Karu.Cli/Program.cs`
  (`karu validate` uses the overload with `BuildResult.Connectors`).
- Fixture: `tests/Karu.Extensions.Tests/fixtures/ports/` (project `Ports.Extensions` and one model folder per case,
  design D7), wired in `tests/Karu.Extensions.Tests/Karu.Extensions.Tests.csproj` (Compile/None/EmbeddedResource
  `Remove="fixtures/**"`, `ProjectReference ... ReferenceOutputAssembly="false"`) and `Karu.slnx`, like
  `fixtures/channels`.
- Tests: `tests/Karu.Extensions.Tests/PortAdapterMatcherTests.cs` (new); `tests/Karu.Cli.Tests/PortValidateTests.cs`
  (new).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests --filter "FullyQualifiedName~PortAdapter|FullyQualifiedName~ContractMatcher|FullyQualifiedName~ExtensionLoader" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~PortValidate|FullyQualifiedName~Validate"`,
then the backend gate.

- [ ] 5.1 Class matching (KARU931). Verify "Missing adapter", "Two classes with the adapter's name", abstract, not
      public, no parameterless constructor, a throwing constructor, a class not deriving from `PortAdapter`, and
      "Adapter needs a setting the binding lacks", through `karu validate` with positions in `infra/connectors.yaml`.
- [ ] 5.2 Operations (KARU932). Verify "Missing operation", "Output type differs", "Extra input property", a wrong
      signature, two methods with one name, nullable value types accepted, and a value-object type with a missing
      part, each at the class source.
- [ ] 5.3 Loader and validate. Verify "Validate without values" on the fixture (exit 0 with nothing set), a model
      without bindings needing no assembly, no KARU908/KARU920 warning for adapter classes, and "Neither form
      overridden" (KARU920).

## 6. Port gateway and invoker

Files:
- `src/Karu.Extensions/PortGateway.cs` (new, design D8), `src/Karu.Extensions/SchemaMap.cs` (`Port`,
  `ContractSchema.Uses`), `src/Karu.Extensions/InProcessInvoker.cs` (design D9). If `ContractSchema` needs a `Uses`
  property, add it in `src/Karu.Extensions.Sdk/Schemas.cs` as an optional constructor parameter.
- Tests: `tests/Karu.Extensions.Tests/PortGatewayTests.cs`, `PortInvokerTests.cs` (new; adapters and handlers defined
  in the test files, bound directly without the matcher's fixture project).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests --filter "FullyQualifiedName~PortGateway|FullyQualifiedName~PortInvoker|FullyQualifiedName~InProcessInvoker|FullyQualifiedName~SchemaMap"`,
then the backend gate.

- [ ] 6.1 Conversion. Verify the adapter receives its typed input from the declared fields (value object included),
      "Handler passes a wrong type" (adapter not called), an unknown input field, "Adapter output in UTC only", an
      unknown output property, and nulls in both directions.
- [ ] 6.2 Timeouts and failures. Verify "Slow adapter" (failure within the timeout plus a small margin, the token
      cancelled, the late result ignored), "Throwing adapter" (`AdapterFailed`, detail with type and message, redacted,
      cut to 1000 characters), a null task, and that one `HttpClient` per binding carries the binding's timeout and is
      disposed with the gateway.
- [ ] 6.3 Invoker. Verify "Handler calls its port" on an in-test model, "Port the contract does not use", a port
      named qualified and unqualified, "Two calls in one request" (keys `<id>-<invocation>-1` and `-2`), "Subscriber
      runs a command that calls a port" at the client (adapter not called), an uncaught `PortException` becoming
      `ForPortFailure` with `port`, "Handler turns a failure into a refusal", and a handler with `uses` without a
      gateway failing with the D9 message.

## 7. Generator: typed handlers with a context

Files:
- `src/Karu.Extensions.Generator/Projection.cs` (`uses` on contracts), `HandlerEmission.cs` (design D12),
  `src/Karu.Extensions.Generator/README.md` (one paragraph on handlers with ports).
- Tests: `tests/Karu.Extensions.Generator.Tests/PortHandlerGenerationTests.cs` (new) with its own fixture under
  `tests/Karu.Extensions.Generator.Tests/fixtures/ports-handler/`; the existing goldens stay unchanged.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Generator.Tests`,
then the backend gate.

- [ ] 7.1 Emission. Verify "Typed handler with a port" (the generated signature, the sealed context override, the
      throwing two-argument form) and a consumer build where a typed handler calls `context.Port("TaxRegistry")`.
- [ ] 7.2 Stability. Verify "Handlers without ports unchanged" (every existing golden byte-identical) and the
      incremental and parity tests still pass.

## 8. Write pipeline: request ids and port failures

Files:
- `src/Karu.Data/Records/SaveScope.cs` (`Request`, `RequestState`), `src/Karu.Data/Records/SavePipeline.cs` (handler
  input with request id, invocation, subscriber; `PortFailedException`), `src/Karu.Data/Records/PortFailedException.cs`
  (new) (design D10).
- Tests: `tests/Karu.Data.Sqlite.Tests/PortPipelineTests.cs`, `tests/Karu.Data.PostgreSql.Tests/PortPipelineTests.cs`
  (new; code-built models, `InProcessInvoker` with in-test handlers and a `PortGateway` over in-test adapters that
  record their calls).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~PortPipeline|FullyQualifiedName~Handler|FullyQualifiedName~Subscriber" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~PortPipeline|FullyQualifiedName~Handler|FullyQualifiedName~Subscriber"`,
then the backend gate.

- [ ] 8.1 Request ids. Verify "Two requests" (different ids), one id shared by a command and the nested writes of its
      subscribers and approval completion, and invocation numbers counting handler runs within the root write.
- [ ] 8.2 Transactions. Verify "Rule fails after the port call" and "Handler refuses after the port answered" (the
      adapter recorded the call, nothing written) on SQLite and PostgreSQL.
- [ ] 8.3 Failures. Verify a timeout and a throwing adapter raise `PortFailedException` with the port, request id and
      public message, nothing is written ("Rollback on PostgreSQL"), and other extension failures still raise
      `ExtensionFailedException`.
- [ ] 8.4 Subscriber writes. Verify "Subscriber runs a command that calls a port" rolls back the emitting command on
      both providers, while an approval completion command that calls a port succeeds.

## 9. Test helpers with fake ports

Files:
- `src/Karu.Extensions.Testing/ExtensionTestHost.cs` (`Handle` overload with ports, `Fake`, `Adapter`),
  `src/Karu.Extensions.Testing/FakePort.cs` (new) (design D13); `src/Karu.Extensions.Sdk/README.md` (the testing
  part of the "Ports" section only).
- Fixture: `tests/Karu.Extensions.Testing.Tests/fixtures/ports/` (a small customers-like model with a port and a
  handler, plus an extension project with that handler and a fake adapter), wired in its test csproj and `Karu.slnx`
  like the other fixture projects.
- Tests: `tests/Karu.Extensions.Testing.Tests/PortHelperTests.cs` (new; the HTTP case uses a Kestrel stub on
  `127.0.0.1:0` through `FrameworkReference Microsoft.AspNetCore.App`).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Testing.Tests`,
then the backend gate.

- [ ] 9.1 Fakes. Verify "Handler test with a fake port" (on the fixture), recorded calls in order, "Fake answers a
      wrong type", a fake failure the handler catches, and an uncaught one throwing `ExtensionTestException`.
- [ ] 9.2 Real adapters. Verify an adapter client with settings and timeout, an adapter type mismatch throwing with
      the KARU932 text, and "Real adapter against a stub server" with a fixture HTTP adapter.
- [ ] 9.3 Document the helpers in the SDK README. Verify the example compiles in `PortHelperTests`.

## 10. Runtime: startup resolution, gateway wiring and 502

Files:
- `src/Karu.Runtime/ConnectorStartup.cs` (new), `src/Karu.Runtime/RuntimeHost.cs` (user secrets in Development,
  resolution before migrations, gateway by factory, invoker with ports; nothing else), `src/Karu.Runtime/ApiEndpoints.cs`
  (`PortFailedException` → 502 with the log line), `src/Karu.Runtime/ApprovalErrors.cs` (the same on approval routes),
  `src/Karu.Runtime/README.md` ("Connectors, settings and secrets") (design D11).
- Fixture: `tests/Karu.Runtime.Tests/fixtures/ports/` (a model with roles and no `devIdentity` for Production starts,
  and one with `devIdentity`, a port, handlers that call it with and without catching, a subscriber that runs such a
  command, an approval whose completion command calls it, and an extension project with `EchoAdapter`, `SlowAdapter`,
  `FailingAdapter` (its message contains the secret's value), `SecretAdapter` (declares `apiKey`) and `HttpAdapter`),
  wired in `tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj` and `Karu.slnx`.
- Tests: `tests/Karu.Runtime.Tests/PortApiTests.cs`, `PostgresPortApiTests.cs`, `ConnectorStartupTests.cs`,
  `SecretLeakTests.cs` (new; captured logger, `env` lookup for secrets); `tests/Karu.Cli.Tests/PortUiOutputTests.cs`
  (new; `karu ui` on the fixture with every value set in the environment).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Port|FullyQualifiedName~Connector|FullyQualifiedName~SecretLeak|FullyQualifiedName~ExtensionStartup|FullyQualifiedName~Approval"`,
then the backend gate.

- [ ] 10.1 Startup. Verify "Missing secret" and "Both missing" (exit 2, KARU709 at the reference, before migrations),
      "Secret from the environment", "User secrets ignored outside Development" (and read in Development from a temp
      user secrets store), "Fake adapter needs nothing", "Runtime refuses an unbound port", and a model without
      bindings starting as before.
- [ ] 10.2 API answers. Verify "Handler calls its port" through `/api`, "Slow adapter" and "Throwing adapter" (502
      body and log line), "Handler turns a failure into a refusal", "Port the contract does not use" (500), an
      approval decision whose completion command's port fails (502, decision not stored), and "Rollback on
      PostgreSQL".
- [ ] 10.3 Leaks. Verify "Adapter error echoes the secret" on SQLite and PostgreSQL, "Metadata and karu ui" (metadata
      for every role in `SecretLeakTests`, `karu ui` in `PortUiOutputTests`), and that no captured log line at any
      level contains a resolved value.
- [ ] 10.4 Document connectors in the runtime README. Verify it names the binding keys, both value sources, the user
      secrets id and command, KARU709, the timeout range and the write lock, `portFailed`, request ids and idempotency
      keys, the rollback limit with the outbox as the exit, and redaction.

## 11. Sample model and extension projects

Files:
- `samples/backoffice/features/customers/customers.app.yaml` (`TaxRegistry`, `CheckTaxNumber`, `VerifyTaxNumber`,
  permission), `samples/backoffice/infra/connectors.yaml` (new) (design D14).
- `samples/backoffice/extensions/Customers.Extensions/` (new: csproj like `Catalogue.Extensions`, `CheckTaxNumber.cs`,
  `TaxRegistryTypes.cs`, `FakeTaxRegistry.cs`, `HttpTaxRegistry.cs`), `samples/backoffice/extensions/Customers.Extensions.Tests/`
  (new: csproj with the xunit packages and versions of `Catalogue.Extensions.Tests`, `CustomersExtensionTests.cs`,
  `HttpTaxRegistryTests.cs`); `Karu.slnx` (both projects).
- Build wiring: `ProjectReference` with `ReferenceOutputAssembly="false"` to `Customers.Extensions` in
  `tests/Karu.Cli.Tests/Karu.Cli.Tests.csproj` and `tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj`;
  `web/e2e/serve.sh` (build `Customers.Extensions` next to `Catalogue.Extensions`).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet test samples/backoffice/extensions/Customers.Extensions.Tests && dotnet run --project src/Karu.Cli -- migrations add samples/backoffice check-no-change`
(must report no change and write nothing), then the backend gate and the frontend gate.

- [ ] 11.1 Sample keywords and binding. Verify `karu validate samples/backoffice` exits 0 with no warnings, also with
      the binding switched to `HttpTaxRegistry` and nothing set ("Validate without values"), and that `karu
      migrations add` writes no migration.
- [ ] 11.2 Handler and fake adapter tests. Verify in `CustomersExtensionTests`: "Handler test with a fake port", the
      three refusals of design D14 (no tax number, unknown number, registry not reachable), and "Fake adapter" (valid
      `DE123456789`, invalid `XX1` for DE).
- [ ] 11.3 HTTP adapter against a stub. Verify in `HttpTaxRegistryTests`: "Real adapter against a stub server" (bearer
      key, `Idempotency-Key`, `X-Request-Id`, input JSON, answer), a 500 from the stub failing the call without the
      response body in the error, and a stub slower than the timeout failing as timed out.
- [ ] 11.4 Build wiring. Verify `dotnet test Karu.slnx` builds `Customers.Extensions` before the runtime and CLI tests
      that copy the sample, and the frontend gate starts the sample runtime with both extension projects built.

## 12. Sample-based tests, smoke test and docs

Files:
- Sample-based tests (grep `samples/backoffice`, `Customer`, `_actions`, `karu ui`, `infra/` in `tests/` and
  `web/e2e` first; expected: `tests/Karu.Model.Tests/PilotModelTests.cs`, `tests/Karu.Cli.Tests/CliTests.cs`,
  `tests/Karu.Runtime.Tests/SampleUiTests.cs`, `SampleCustomerApiTests.cs`, `tests/Karu.Ui.Tests/DefaultUiTests.cs`,
  `tests/Karu.Extensions.Generator.Tests/SampleRenameTests.cs`).
- New: `tests/Karu.Runtime.Tests/SamplePortApiTests.cs` (the sample on SQLite and PostgreSQL); a smoke test in
  `web/e2e/smoke.spec.ts`.
- Docs: ADR-0026 amendment ("Amended 2026-11-xx with change add-connector-ports: ..." built scope, the settings
  syntax, needed settings declared by adapters, transaction limit, what stays open), `docs/adr/README.md` (ADR-0026
  status line if it lists one), `docs/design/pilot-model/README.md` (Q11 settled and built; the What-is-new rows for
  `ports`, `uses` and connector bindings), `docs/design/pilot-model/infra/connectors.yaml` (settled syntax:
  `{ setting: "Carrier:BaseUrl" }`, `timeout`).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet test Karu.slnx`,
then `cd web && npm ci && npm run build && npx playwright test`.

- [ ] 12.1 Fix every sample-based test the change breaks (the new command in `_actions` and metadata, `karu ui`
      output, the pilot model scenario). Verify "Pilot model loads" (model-loading delta) on the sample.
- [ ] 12.2 Sample API tests. Verify on the sample: "Handler calls its port" (`de 123 456 789` → `DE123456789`),
      "Handler refuses after the port answered" (`XX1`), `VerifyTaxNumber` refused for a Consumer customer
      (`availableWhen`) and for warehouse.dev (403), on SQLite and PostgreSQL.
- [ ] 12.3 Sample startup with the HTTP adapter. Verify on a copy of the sample switched to `HttpTaxRegistry`: "Missing
      secret" in Production, and with both values set and a local stub, the command normalises the number through HTTP.
- [ ] 12.4 Smoke test on the real runtime. Verify "Verify a tax number on the real runtime": manager.dev creates a
      Business customer with a test-unique number key and taxNumber `de 123 456 789`, runs Verify tax number from the
      detail page and sees `DE123456789`; every existing smoke test stays green.
- [ ] 12.5 Docs. Verify the ADR-0026 amendment and the pilot README match the built keywords and say what stays open
      (typed clients, client request ids, the outbox, data providers).

## 13. Integration

- [ ] 13.1 Run `openspec validate add-connector-ports --strict`, the backend gate with `KARU_TEST_POSTGRES` set (no
      PostgreSQL test skipped) and the frontend gate on the merged branch. Verify all pass.
- [ ] 13.2 Start the sample runtime in Development with `FakeTaxRegistry` and run Verify tax number by hand; switch the
      `adapter` line to `HttpTaxRegistry`, start in Production without `TAX_REGISTRY_API_KEY` and verify exit 2 with
      KARU709 naming the secret and no value; set both values against a local stub and verify the call, on SQLite and
      PostgreSQL.
- [ ] 13.3 Walk the review focus of the phase-4 plan: secrets in logs, exceptions, metadata, `karu ui` or the audit
      trail; adapter exceptions reaching clients; slow adapters holding the SQLite write lock; retries of
      non-idempotent calls; type mismatches found only at runtime; handlers reaching adapter classes; the application
      model naming infrastructure. Verify each by a named test or a recorded manual check.
