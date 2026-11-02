# Tasks: add-extension-sdk

## Dependency overview

```text
wave 1:  1 Schema keywords, codes, metamodel          2 SDK and in-process invoker
wave 2:  3 Contract rules (after 1)    4 Discovery, matching, karu validate (after 1, 2)    5 Storage of computed fields (after 1)
wave 3:  6 Save pipeline: calculations (after 2, 4, 5)    7 Test helpers (after 2, 4)
wave 4:  8 Save pipeline: rules (after 6)    9 Runtime startup, extension failures, UI metadata (after 3, 4, 6)
wave 5:  10 Sample extension, docs and end-to-end (after 1-9)
```

The user's five themes map to the groups like this:
- schema and metamodel: groups 1 and 3;
- SDK and invoker: groups 2 and 7;
- discovery and validation: group 4;
- engine integration: groups 5, 6, 8 and 9;
- sample and docs: group 10.

The large themes are split so that each group fits one subagent session. Groups in one wave own disjoint files and
test files, so they can run in parallel worktrees. Only group 10 runs Playwright. `web/src` does not change.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change. Do not edit anything under
  `openspec/`.
- Add no NuGet or npm package. New test projects reuse exactly `Microsoft.NET.Test.Sdk` 18.11.0, `xunit` 2.9.3 and
  `xunit.runner.visualstudio` 3.1.5 (the versions in `tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj`). Production
  code uses only the .NET shared framework (`System.Runtime.Loader`, `System.Reflection.Metadata`, `System.Text.Json`).
- No branching, loops or thresholds in YAML. Logic lives in C# extension classes.
- Commit as `add-extension-sdk: group <n>`.
- Backend gate, run before reporting done (start the `karu-postgres` podman container first, src/Karu.Runtime/README.md):
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test Karu.slnx`.
  Every group must leave the full suite green, not only its own project.
- Until group 10, `samples/backoffice` (YAML, `migrations/`) and the committed golden `0001_create_catalogue.sql`
  files stay byte-identical. Earlier groups test on code-built models or on their own fixture folders.
- Warnings are errors (`Directory.Build.props`). New constructor parameters are optional and go last, so other projects
  compile untouched.
- A test project that holds fixture extension projects under its own folder MUST exclude them from its own build:
  `<Compile Remove="fixtures/**" /> <None Remove="fixtures/**" /> <EmbeddedResource Remove="fixtures/**" />`.
  It builds them through `<ProjectReference Include="fixtures/.../X.csproj" ReferenceOutputAssembly="false" />`.
- PostgreSQL tests use the existing `[PostgresFact]` of their project. Server-free tests are plain `[Fact]`.
- Give `dotnet test` and git merges a timeout of 600 s. They are slow on /mnt/d.

## 1. Schema keywords, codes and metamodel

Files:
- `schemas/app.schema.json`: top-level `contracts` and `definitions/contract`; `computed` and `stored` appended to
  `definitions/field`; `rules` appended to the entity and command blocks (design D2).
- `src/Karu.Model/Diagnostics/Codes.cs`: every new constant of D4 (KARU901–908, KARU911–920) with doc comments, and the
  `9xx` range in the summary comment. Later groups only use them.
- `src/Karu.Metamodel/ContractDef.cs` (new), `FieldDef.cs`, `EntityDef.cs`, `CommandDef.cs`, `FeatureDef.cs`,
  `AppModel.cs` (D3).
- `src/Karu.Model/MetamodelBuilder.cs`: contracts, `computed`/`stored`, entity and command `rules`.
- Tests:
  - `tests/Karu.Model.Tests/CommandLoadingTests.cs`: the `CommandKeys` constant gains `, rules`, the top-level keys
    message gains `, contracts`, and the `cmd-schema-rules` row is removed. Delete the folder
    `tests/Karu.Model.Tests/fixtures/cmd-schema-rules/` (`rules` is legal now; group 3 covers its new errors).
  - `tests/Karu.Model.Tests/ContractSchemaTests.cs` (new), with fixtures `tests/Karu.Model.Tests/fixtures/ext-valid/`
    (catalogue with Product; contracts `IsPremium`, `PremiumNeedsWarranty`, `ProductLabel` and `ProductIsComplete`;
    stored `premium`, a non-stored `label: { type: string, computed: ProductLabel }` declared before `sku`, entity rules
    and a command with `rules: [ProductIsComplete]`). Every contract in it is used, so group 3 finds no warning. Also
    `ext-schema-kind-handler/` and `ext-schema-output-enum/`, each with `expected.txt`.
  - `tests/Karu.Metamodel.Tests/ContractMetamodelTests.cs` (new).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Metamodel.Tests`,
then the backend gate.

- [ ] 1.1 Add the D2 schema keywords. Verify that `SchemaKeywordTests` passes (five files, no forbidden keyword), that
      `ModelLoaderTests`'s field allowed-keys assertion still passes, and that `ContractSchemaTests` covers "Unknown kind"
      (`ext-schema-kind-handler`: schema error at `handler` listing `calculation, rule`) and an `output: enum` value
      error listing the six output types.
- [ ] 1.2 Add the metamodel types of D3 with their constructor guards. Verify in `ContractMetamodelTests` on code-built
      defs: `stored` without `computed` throws; a computed field with `required` throws; a calculation without output
      throws; `HasColumn` and `EntityDef.Columns` leave out the field that is not stored; and the scenario "Display
      field skips a field that is not stored". Verify that `dotnet build Karu.slnx` compiles with no edits outside this
      group's files.
- [ ] 1.3 Build contracts, computed fields and rules in `MetamodelBuilder`. Verify on `ext-valid`: "Contracts load",
      "Stored computed field loads" (computed by `Catalogue.IsPremium`, stored, read-only, not required), "Entity rules
      load", the metamodel part of "Rules accepted on a command" (`Catalogue.ProductIsComplete`), and that `label` is
      computed and not stored.
- [ ] 1.4 Add the D4 constants to `Codes.cs`. Verify with
      `grep -c "KARU9[0-2][0-9]" src/Karu.Model/Diagnostics/Codes.cs` (18), then run the backend gate.

## 2. SDK and in-process invoker

Files:
- `src/Karu.Extensions.Sdk/Karu.Extensions.Sdk.csproj` (new, no references), `EntityRecord.cs`, `Schemas.cs`
  (`FieldKind`, `FieldSchema`, `EntitySchema`, `ContractSchema`, `ContractKind`), `Contracts.cs` (`KaruContractAttribute`,
  `ICalculation`, `IRule`, `Calculation<TOut>`, `Rule`), `RuleResult.cs`, `WireFormat.cs`, `Invocation.cs`
  (`IExtensionInvoker`, `InvocationResult`), `Exceptions.cs` (D5).
- `src/Karu.Extensions/Karu.Extensions.csproj` (new; references the SDK and `Karu.Metamodel`), `InProcessInvoker.cs`,
  `BoundContract.cs` (D7, without `SchemaMap`, which is group 4).
- `src/Karu.Extensions.Sdk/README.md` (new): the authoring API, the wire format, and the sync call note of D7.
- `Karu.slnx`: add both projects and `tests/Karu.Extensions.Tests`.
- Tests: `tests/Karu.Extensions.Tests/Karu.Extensions.Tests.csproj` (new), `EntityRecordTests.cs`, `WireFormatTests.cs`,
  `InvokerTests.cs`, `SdkBoundaryTests.cs` (new). In-test extension classes and hand-built schemas only.
- Do not touch `Karu.Metamodel` or `Karu.Model`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Tests`, then the backend gate.

- [ ] 2.1 Create the SDK project and verify "SDK project references nothing" in `SdkBoundaryTests`. It parses the
      csproj: no `PackageReference` or `ProjectReference`, and a planted reference is caught.
- [ ] 2.2 Implement `EntityRecord` (with the calculation flag), the exceptions and `WireFormat`. Verify in
      `EntityRecordTests` and `WireFormatTests`:
      - "Read typed values", "Read a reference", "Misspelt field" (exact message and known-field list), "Null read as
        a value type", "Calculation reads a computed field", "Unknown input property";
      - "Exact decimal" (`3703703670370390.32` round trip as raw JSON text);
      - dates, UTC datetimes with `Z`, enums as strings, and `EntityRecord.Create` → `ToJson` → `FromJson` giving
        equal values.
- [ ] 2.3 Implement the attribute, base classes and `RuleResult`, plus `InProcessInvoker` and `InvocationResult`.
      Verify in `InvokerTests`:
      - "Calculation implementation", "Error on a field", "Rule outcome round trip" (byte-identical JSON),
        "Exception becomes a failure", "Error on an unknown field";
      - a calculation returning null gives `Value` JSON null;
      - an unknown contract name gives a failure, not an exception.
- [ ] 2.4 Write the SDK README. Verify it states the D5 type mapping and the wire format of the spec, then run the
      backend gate.

## 3. Contract rules in the validator

After group 1.

Files:
- `src/Karu.Model/Rules/ContractRules.cs` (new): KARU901, 902, 903 (entity fields), 904, 905, 906, 908 per D4 and
  D12.
- `src/Karu.Model/Rules/ModelRules.cs`: call `ContractRules.Check` after `ReferenceRules`.
- `src/Karu.Model/Rules/CommandRules.cs`: KARU903 for `computed`/`stored` on inputs, KARU904 for `rules` on
  `kind: delete`, KARU808 for a computed `sets` target, KARU907 for `availableWhen` paths.
- `src/Karu.Model/Rules/QueryRules.cs`: KARU907 for query `select`/`where`/`orderBy` and `readonlyWhen` paths that end
  on a field that is not stored.
- `src/Karu.Model/Rules/UiRules.cs`: KARU907 for grid columns, `userFilters` and view `where`; KARU505 for a page named
  like a contract.
- `src/Karu.Model/Rules/NameRules.cs`: KARU305 for contract names; KARU505 for a contract named like an entity, query
  or command.
- Tests: `tests/Karu.Model.Tests/ContractRuleTests.cs`, `ComputedFieldRuleTests.cs`, `RuleTargetTests.cs`,
  `ReadsRuleTests.cs` (new), and one fixture per case under `tests/Karu.Model.Tests/fixtures/ext-*/`, each with an
  `expected.txt` (copies of `ext-valid` with one edit), so the generic expected.txt test pins the location.
  Multi-feature cases (`reads`, cycles) get a second feature folder in the fixture.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [ ] 3.1 Contract shape and reads. Verify, with code, location and pinned message each: "Calculation without output",
      "Rule with output", "Input in another feature", "Contract named like an entity", "Reads another feature's
      entity" (no diagnostic), "Reads a query", "Two features read each other" (exactly one KARU906 naming
      `orders → inventory → orders`), "Read of the own feature", "Declared but unused" (KARU908 warning), and that
      `ext-valid` loads with no diagnostics.
- [ ] 3.2 Computed fields. Verify "Output type differs", "Computed by a rule", "Required computed field", "Stored
      without computed", "Computed command input", a computed `ref` field, a computed `enum` field, and `renamedFrom` on
      a field that is not stored, each with its D4 message.
- [ ] 3.3 Rules lists. Verify "Rule on another entity", "Calculation listed as a rule", "Rules on a delete command",
      an unknown rule with a did-you-mean, a rule listed twice, and the load part of "Rules only" (KARU807 unchanged).
- [ ] 3.4 Paths to fields that are not stored. Verify "Query selects a field that is not stored" and KARU907 for a
      `where`, an `orderBy`, a `readonlyWhen`, an `availableWhen`, a `userFilters` item, a grid column and a view
      `where`, with the KARU808 message for `sets: { label: $now }`. Verify that a stored computed field is accepted in
      all of these (the load part of "Query filters on a stored field"). Run the backend gate.

## 4. Discovery, matching and `karu validate`

After groups 1 and 2.

Files:
- `src/Karu.Extensions/SchemaMap.cs`, `ExtensionAssemblyLoader.cs`, `ContractMatcher.cs`, `MatchProblem.cs`,
  `SourceLocator.cs` (new; D6, D7).
- `src/Karu.Model/Karu.Model.csproj`: a `ProjectReference` to `Karu.Extensions`. `src/Karu.Model/Extensions/ExtensionLoader.cs`
  (new; D6).
- `src/Karu.Cli/Program.cs`: only `Validate` (D11).
- `src/Karu.Extensions.Sdk/README.md`: a section on the extensions folder, building, and the KARU911–920 list.
- Fixtures under `tests/Karu.Extensions.Tests/fixtures/`, each a complete model (app.yaml, `features/catalogue`, and
  `infra/datasources.yaml`):
  - `good/` with `extensions/Good.Extensions/` (`IsPremium`, `PremiumNeedsWarranty`);
  - `mismatch/` with `extensions/Mismatch.Extensions/`: a wrong kind, a wrong output (decimal), the misspelt
    `Catalogue.IsPremum`, a class without the attribute, and a class without a parameterless constructor; its YAML
    declares a contract left unimplemented;
  - `twin/`, holding only `extensions/Twin.Extensions/` with a second `Catalogue.IsPremium`. Tests copy it beside
    `Good.Extensions` into a temp model.

  Each fixture project references `src/Karu.Extensions.Sdk`.
- `tests/Karu.Extensions.Tests/Karu.Extensions.Tests.csproj`: references `Karu.Model`, the fixture projects with
  `ReferenceOutputAssembly="false"`, and the fixture exclusions of the shared rules.
- Tests: `tests/Karu.Extensions.Tests/SchemaMapTests.cs`, `DiscoveryTests.cs`, `MatchingTests.cs`,
  `SourceLocationTests.cs` (new). `tests/Karu.Cli.Tests/ExtensionValidateTests.cs` (new), with
  `tests/Karu.Cli.Tests/Karu.Cli.Tests.csproj` referencing the `good` and `mismatch` fixture projects with
  `ReferenceOutputAssembly="false"`. Tests that change files (stale, not built, garbage DLL, twin) work on temp copies.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Tests && dotnet test tests/Karu.Cli.Tests`,
then the backend gate.

- [ ] 4.1 `SchemaMap`. Verify that `deletedAt` is left out, that the field kinds map as D5 says, that a computed flag
      is set, and the contract output mapping.
- [ ] 4.2 Discovery and loading. Verify "Test project skipped", "Folder without project file", "Not built" (KARU912
      message and location), "Sources newer than the build" (touch a `.cs` in a temp copy), "Release build is newer"
      (copy the Debug DLL into a temp `bin/Release/net10.0` with a later write time), "Not an assembly" (garbage
      bytes, KARU914), that the DLL file can be deleted while loaded, and that `typeof(Rule)` from the loaded
      assembly is the host's.
- [ ] 4.3 Matching and source locations. On `mismatch`, verify in one run "Contract without implementation" (at the
      YAML contract), "Wrong kind", "Wrong output", "Misspelt contract name", KARU920 for both unusable classes, and
      "All mismatches reported at once". Verify "Two implementations" with the temp `good` + `twin` model, and "Source
      line from the PDB" (`<file>:<line>:1`, with the line of the `Calculate` method read from the fixture source).
      With the PDB deleted, the location is the DLL at 1:1.
- [ ] 4.4 `karu validate`. Verify in `ExtensionValidateTests`: `good` prints `model is valid` and exits 0; `mismatch`
      prints the diagnostics in file/line order with the summary line and exits 1; "Model errors come first" (a schema
      error plus an unbuilt project gives only the schema error); a model with no `extensions/` folder and no
      contracts behaves as before (the existing `CliTests` stay green). Update the SDK README, then run the backend
      gate.

## 5. Storage of computed fields

After group 1.

Files:
- `src/Karu.Data/Migrations/ModelSnapshot.cs`, `src/Karu.Data/Schema/SchemaOperation.cs` (`ForNewEntity`),
  `src/Karu.Data/Migrations/SnapshotDiff.cs` and `AlterDiff.cs` (only where they read `entity.Fields` for columns),
  `src/Karu.Data.Sqlite/SqliteDdlGenerator.cs`, `src/Karu.Data.PostgreSql/PostgreSqlDdlGenerator.cs`: columns come from
  `EntityDef.Columns` (D9).
- `src/Karu.Data/Query/QueryResolver.cs`, `src/Karu.Data/Query/UserFilters.cs`: select, sort and filter only fields
  with a column.
- `src/Karu.Data/Records/FieldRules.cs`: the `readOnly` message for computed fields.
- Tests: `tests/Karu.Data.Tests/ComputedStorageTests.cs` (new, code-built Product with a stored `premium` and a
  non-stored `label`), `tests/Karu.Data.Sqlite.Tests/ComputedDdlTests.cs`, `tests/Karu.Data.PostgreSql.Tests/ComputedDdlTests.cs`
  (new, server-free DDL), `tests/Karu.Cli.Tests/ComputedMigrationTests.cs` (new, on a temp copy of the sample with
  the field and contract added to the copy; `migrations add` loads no extensions).
- Do not touch `RecordService` or `CommandService` (group 6).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests && dotnet test tests/Karu.Cli.Tests`,
then the backend gate.

- [ ] 5.1 Snapshot and DDL. Verify "Field that is not stored has no column" on both dialects. Verify that the stored
      `premium` is a nullable boolean column, that the snapshot holds `premium` with `required: false` and no `label`,
      and that the existing DDL and snapshot goldens are unchanged.
- [ ] 5.2 Alter migrations. Verify "Adding a stored field to an existing entity" in `ComputedMigrationTests`
      (`0002_*` adds the nullable `premium` on both dialects, no review placeholder, snapshot updated). Verify that
      making an optional bool field `computed` and `stored` with the same type writes no script (`migrations add`
      reports nothing to do).
- [ ] 5.3 Resolver and body rules. Verify in `ComputedStorageTests`:
      - ById, List and Matching select no `label` column;
      - a `/api/data` list request sorting or filtering on `label` returns the existing invalid-sort or filter error;
      - sorting on `premium` is accepted;
      - `FieldRules.Validate` turns a body with `premium` into `readOnly` with
        `Premium is calculated and cannot be set.` (the field-rules part of "Body sets a computed field").

      Run the backend gate.

## 6. Save pipeline: calculations

After groups 2, 4 and 5.

Files:
- `src/Karu.Data/Karu.Data.csproj`: a `ProjectReference` to `Karu.Extensions`.
- `src/Karu.Data/Records/RecordCalculations.cs` (new; not a `Karu.Data.Extensions` namespace, which would shadow `Karu.Extensions`), shared by both services: proposed record → `EntityRecord`
  JSON via `SchemaMap`, invoke, `WireFormat.Read`, fit check (D8 step 3, D9). `src/Karu.Data/Records/ExtensionFailedException.cs` (new).
- `src/Karu.Data/Records/RecordService.cs`, `src/Karu.Data/Commands/CommandService.cs`: the optional
  `IExtensionInvoker? extensions` last parameter, stored calculations on create, update and command, and read
  calculation of fields that are not stored. `CommandService`'s read-back `new RecordService(...)` passes the invoker.
- Tests: `tests/Karu.Data.Sqlite.Tests/Records/CalculationTests.cs` and
  `tests/Karu.Data.PostgreSql.Tests/Records/CalculationTests.cs` (new). In-test calculations (`IsPremium`, a status
  reader, a `label` joiner, a thrower, a 3-decimal one) are bound with `InProcessInvoker` and `SchemaMap` on code-built
  models. The schema comes from the providers' DDL.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests`,
then the backend gate.

- [ ] 6.1 Proposed record and stored calculations on create and update. Verify on both providers: "Create sets the
      stored value", "Update recalculates", "Invalid body calls no calculation" (a counting invoker sees zero calls),
      and that a model without computed fields never calls the invoker. An entity with computed fields and no invoker
      throws `InvalidOperationException`.
- [ ] 6.2 Commands. Verify "Command recalculates" on both providers (the calculation sees status `Active`). The guarded
      update writes the computed column, and a concurrent state change (the existing `BeforeWrite` seam) still returns
      `NotAvailable` and writes nothing.
- [ ] 6.3 Reads and limits. Verify "Read calculates the value" for get, list and the create and update responses, and
      "Query filters on a stored field" through `RecordService.Query` with a code-built `PremiumProducts` query, on both
      providers. Verify "Referenced record changes" (rename the brand, the stored value is unchanged) and "Existing rows
      after the migration" (a row inserted with SQL and `premium` NULL reads null, and gets its value after an
      update).
- [ ] 6.4 Failures. Verify "Calculation throws" at the service level (`ExtensionFailedException` naming the contract,
      no row written) and "Too many decimals" (`1.005` into scale 2 throws, nothing written), on both providers. Run
      the backend gate.

## 7. Test helpers

After groups 2 and 4.

Files:
- `src/Karu.Extensions.Testing/Karu.Extensions.Testing.csproj` (new; references `Karu.Model`),
  `ExtensionTestHost.cs`, `RuleOutcome.cs`, `ExtensionTestException.cs` (D13).
- `src/Karu.Extensions.Sdk/README.md`: a "Testing extensions" section with the D13 example.
- `Karu.slnx`: add the project and `tests/Karu.Extensions.Testing.Tests`.
- Tests: `tests/Karu.Extensions.Testing.Tests/Karu.Extensions.Testing.Tests.csproj` (new; references
  `Karu.Extensions.Testing` and, as a normal assembly reference,
  `tests/Karu.Extensions.Tests/fixtures/good/extensions/Good.Extensions/Good.Extensions.csproj`, plus the mismatch
  fixture project), `ExtensionTestHostTests.cs` (new). The model folder is
  `tests/Karu.Extensions.Tests/fixtures/good`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Testing.Tests`, then the backend gate.

- [ ] 7.1 `ExtensionTestHost.Load` and `Record`. Verify "Record built with a misspelt field" (same message as the SDK),
      "Assembly does not match the model" (the mismatch assembly against the `mismatch` fixture throws with the KARU918
      text), that a model with errors throws with its diagnostics, and that contracts the assembly does not implement
      are not errors.
- [ ] 7.2 `Calculate` and `Check`. Verify "Unit test of a calculation" and "Unit test of a rule" against `good` and
      `Good.Extensions`, and that an extension exception surfaces as `ExtensionTestException` with the failure text.
      Check that the project file references no test framework, then run the backend gate.

## 8. Save pipeline: rules

After group 6.

Files:
- `src/Karu.Data/Records/RecordRules.cs` (new): D8 step 4, with the rule order and the `rule` error mapping.
- `src/Karu.Data/Records/RecordService.cs`, `src/Karu.Data/Commands/CommandService.cs`: call the rules after the
  calculations. They also calculate the fields that are not stored for the rules' input.
- Tests: `tests/Karu.Data.Sqlite.Tests/Records/RuleTests.cs`, `tests/Karu.Data.PostgreSql.Tests/Records/RuleTests.cs`
  (new), on code-built models with in-test rules (`PremiumNeedsWarranty`, `HasDescription`, a record-level rule, two
  failing rules).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests`,
then the backend gate.

- [ ] 8.1 Entity rules on create and update. Verify on both providers "Entity rule on create", "Entity rule on update",
      "Field errors stop before rules" (a counting invoker), "Errors of several rules" (rule order) and "Record-level
      error". A rule sees `premium` freshly calculated and `label` calculated.
- [ ] 8.2 Command rules. Verify "Command rule" (`CommandStatus.Invalid`, the state stays Draft), that entity rules run
      before the command's on a custom command, and that an explicit `kind: update` command's rules run on update after
      the entity's.
- [ ] 8.3 Failures and parity. Verify that a rule error on an unknown field throws `ExtensionFailedException` and
      writes nothing. Verify "Rejected create on PostgreSQL" (the same `FieldError` list as SQLite, no new row). Run
      the backend gate.

## 9. Runtime startup, extension failures and UI metadata

After groups 3, 4 and 6. Runs beside group 8. Do not touch `Karu.Data`.

Files:
- `src/Karu.Runtime/RuntimeHost.cs` (D11), `src/Karu.Runtime/ApiEndpoints.cs` (D10: 500 `extensionFailed` and
  logging).
- `src/Karu.Ui/EffectiveUi.cs` (D10: read-only computed fields on detail pages, computed fields left off create
  pages, not-sortable columns, no user filters on fields that are not stored).
- `src/Karu.Runtime/README.md`: an "Extensions" hand-verification section.
- Fixture `tests/Karu.Runtime.Tests/fixtures/extensions/` (new): catalogue Product with a stored calculation, a field
  that is not stored, and a calculation that throws for sku `BOOM`, plus `extensions/Runtime.Extensions/`.
  `tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj` gets the fixture exclusions and a
  `ReferenceOutputAssembly="false"` reference to the fixture project. Migrations are generated at test time by
  `TestSupport.CopyFixture`.
- Tests: `tests/Karu.Runtime.Tests/ExtensionStartupTests.cs`, `ExtensionApiTests.cs` (new),
  `tests/Karu.Ui.Tests/ComputedFieldUiTests.cs` (new, code-built model).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Runtime.Tests && dotnet test tests/Karu.Ui.Tests`,
then the backend gate.

- [ ] 9.1 Startup. Verify "Runtime refuses a contract without implementation" (delete the implementation's DLL in a
      temp copy: exit 2 with KARU912; a YAML-only extra contract: exit 2 with KARU915). The fixture starts and serves
      with the extension, and a KARU913 warning is logged, not fatal.
- [ ] 9.2 HTTP. Verify over the fixture: "Calculation throws" (500 body exactly as the spec, no row, log contains the
      exception text, body does not), "Body sets a computed field" (422 `readOnly`), "Read calculates the value"
      (GET by id and `/api/data` list), and a stored value in the POST 201 body.
- [ ] 9.3 UI metadata. Verify in `ComputedFieldUiTests` the code-built forms of "Premium read-only on the detail page"
      and "Product form fields" (no `premium` on the create page). The not-stored `label` column is not sortable on a
      computed list page and is not offered as a filter. Existing `Karu.Ui.Tests` stay green. Run the backend gate.

## 10. Sample extension, docs and end-to-end

After groups 1 to 9. Integration only: earlier groups own their unit tests.

Files:
- Sample:
  - `samples/backoffice/features/catalogue/catalogue.app.yaml` (D14);
  - `samples/backoffice/extensions/Catalogue.Extensions/` (`Catalogue.Extensions.csproj`, `IsPremium.cs`,
    `PremiumNeedsWarranty.cs`);
  - `samples/backoffice/extensions/Catalogue.Extensions.Tests/` (xunit, through `Karu.Extensions.Testing`);
  - `Karu.slnx` (`/samples/` folder);
  - `samples/backoffice/migrations/` (the new `0002` scripts for both dialects and the snapshot, generated by
    `karu migrations add samples/backoffice add_premium`).

  `catalogue.ui.yaml` is unchanged.
- `web/e2e/serve.sh`: build the sample extension project. `web/e2e/extensions.spec.ts` (new).
- Sample-based tests (D15): grep `tests/` and `web/e2e/` for `"warrantyMonths", "status"`, `(status)`,
  `ActiveProducts` counts and `FIELDS` first, and update only the matches. At least:
  - `tests/Karu.Model.Tests/PilotModelTests.cs`;
  - `tests/Karu.Runtime.Tests/SampleUiTests.cs`;
  - the provider `SampleMigrationTests` (scripts 0001 and 0002);
  - any `tests/Karu.Ui.Tests` or `tests/Karu.Cli.Tests` assertions on the pilot's Product fields;
  - `web/e2e/smoke.spec.ts` (`FIELDS`, detail sections).
- Docs:
  - `docs/adr/0004-extension-model-data-access.md` and `docs/adr/0005-in-process-extensions.md` ("More Information"
    amendments dated 2026-11-02: built in change add-extension-sdk, `EntityRecord` name, invoker shape kept);
  - `docs/design/pilot-model/README.md` (questions 4 and 6 settled as built; build order step 5 partly done:
    handlers, events and subscribers remain);
  - `docs/design/karu-design-plan.md` (Extension SDK section: the SDK is a project reference, test helpers exist);
  - `README.md` (quickstart builds the solution before `validate`; the tests table gains the new projects);
  - `AGENTS.md` (the model-validation line becomes
    `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice`,
    because validate now needs the built extension);
  - `src/Karu.Extensions.Sdk/README.md` (a walkthrough of the sample).

Test: the backend gate with `KARU_TEST_POSTGRES` set, then
`export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice`
and `cd web && npm ci && npm run build && npx playwright test`.

- [ ] 10.1 The sample extension and its unit tests. Verify that `Catalogue.Extensions.Tests` covers both helper
      scenarios of extension-sdk ("Unit test of a calculation", "Unit test of a rule") and the boundary prices 999.99
      and 1000.00. Verify "Valid sample with extensions" (`karu validate samples/backoffice` prints `model is valid`).
- [ ] 10.2 The sample YAML and migration. Verify that `0001_create_catalogue.sql` and its goldens are byte-identical,
      that `0002_add_premium.sql` exists for both dialects with only the nullable column, and that the metamodel scenarios
      "Product in the pilot model" and "Pilot contracts built" pass in `PilotModelTests`.
- [ ] 10.3 Sample-based assertions. Update the D15 matches. Verify the ui-metadata scenarios "Product list columns",
      "Product form fields", "Product detail sections" and "Premium read-only on the detail page" against the pilot.
      Verify over HTTP with the real sample (in `SampleUiTests` or a new `SampleExtensionApiTests.cs`): "Entity rule on
      create" and "Create sets the stored value". Run them on PostgreSQL too (`PostgresApiTests` style).
- [ ] 10.4 End-to-end. `serve.sh` builds the extension, and `extensions.spec.ts` covers three cases:
      - a product created at `1500.00` with warranty 6 shows the rule message at the warranty field and is not saved;
      - with warranty 24 it saves, and the detail page shows `Premium` read-only and checked;
      - the existing smoke tests stay green on both viewport projects.

      Narrow every list assertion by the test's own SKU prefix.
- [ ] 10.5 Docs. Make the D14 and Migration Plan edits listed above. Verify with
      `grep -rn "Phase 3\|not built yet\|build step 5" docs/design/pilot-model/README.md docs/adr/0004* docs/adr/0005*` that no
      stale claim is left, and that the README and AGENTS validation commands run as written on a clean build.
- [ ] 10.6 Run the backend gate with `KARU_TEST_POSTGRES` set and confirm that `Karu.Data.PostgreSql.Tests`,
      `Karu.Cli.Tests` and `Karu.Runtime.Tests` report 0 skipped. Run the model validation and the frontend gate, and
      check that `git status` shows only intended changes under `samples/backoffice` (no `bin/`, `obj/` or `data/`).
