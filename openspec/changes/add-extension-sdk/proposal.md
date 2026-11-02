# Proposal: add-extension-sdk

## Why

The model can declare structure, conditions, commands and state machines, but not logic. Pilot-model question 4 needs
calculated values that queries can filter on (`onHand - reserved <= reorderLevel` is arithmetic, which ADR-0002 keeps
out of YAML). Question 6 needs rules that may read other features' data without hidden dependencies. Design principle 3
(contracts in YAML, implementations in C#), ADR-0004 (untyped record API first) and ADR-0005 (in-process, behind one
invoker with JSON-serialisable contracts) were decided and proven in the Phase 0 extensions spike. Build step 5 of the
pilot-model README is next, and approvals (step 6) depend on it. This change builds the calculation and rule half of
that step.

## What Changes

- **Contracts in the application model.** A feature declares
  `contracts: { <Name>: { kind: calculation | rule, input: <Entity>, output: <type>, reads: [<Entity>, ...] } }`.
  `kind` is `calculation` or `rule`. `input` is an entity of the same feature. A calculation names an `output` type
  (string, int, decimal, bool, date, datetime). A rule has none. `reads` is optional and declaration-only: it lists
  application-model entities, possibly of other features, that the implementation depends on. The validator checks it
  for layer rules (application entities only) and for feature cycles. Extensions still receive only their input
  record.
- **Computed and stored fields.** A field may declare `computed: <Calculation>` and, optionally, `stored: true`.
  - A stored field is a nullable column, created by the alter migrations of add-alter-migrations. It is recalculated
    on every save of its own record (create, update, custom command), in the same transaction, so queries, filters
    and views can use it.
  - A field that is not stored has no column. It is calculated when a record is read through the data API, and may
    not appear in queries, conditions, user filters or views.
  - Clients cannot write a computed field: a body that contains one is a 422 `readOnly`.
  - The UI shows computed fields read-only on detail pages and leaves them off create pages.
- **Stated limits** (settled): a stored value is not recalculated when a referenced or read record changes. Rows
  that exist when a stored field is added keep NULL until they are next saved.
- **Rules on entities and commands.** `rules: [<Rule>, ...]` on an entity runs on every save of that entity's records.
  On a command, it runs when that command runs (custom commands, and explicit `kind: create | update`). Rules see the
  record as it would be stored, with computed fields freshly calculated. Each failure maps to a field of the entity,
  or to no field, and comes back as a 422 with code `rule`. Nothing is written. `rules` on `kind: delete` stays a load
  error for now.
- **Extension SDK.** A new project `Karu.Extensions.Sdk` with no NuGet or project references. It holds:
  - the untyped, read-only record API `EntityRecord` (`Get<T>`, `IsNull`, `Ref`, `Id`), with clear errors for
    misspelt fields (with did-you-mean), wrong types and nulls;
  - the `[KaruContract("Feature.Name")]` attribute;
  - the base classes `Calculation<TOut>` and `Rule`, and `RuleResult`;
  - the JSON wire format;
  - the `IExtensionInvoker` interface: `InvokeAsync(contract, JsonElement input) → InvocationResult` (ADR-0005).

  The SDK type is named `EntityRecord`, not `Record`, because `Record` collides with `Xunit.Record` (spike surprise 3).
  It would also collide with `Karu.Data.Records.Record`.
- **Host.** A new project `Karu.Extensions` holds the in-process invoker, assembly loading and matching of
  implementations to contracts. Decimals travel as exact JSON numbers, never through double.
- **Extensions folder convention.** Every `extensions/<Project>/<Project>.csproj` under the model root is an
  extension project. Folders ending in `.Tests` are skipped. Karu never builds them. It loads the newer of
  `bin/Debug/net10.0/<Project>.dll` and `bin/Release/net10.0/<Project>.dll` from bytes, into a load context that shares
  the SDK with the host.
- **Load-time matching** in `karu validate` and at runtime startup. New diagnostic codes in a new 9xx range give file
  and line:
  - On the YAML side: contract shape, computed field target and shape, rules target, `reads` target and cycle, a field
    that is computed but not stored used in a query, and an unused contract (warning).
  - On the implementation side, at the C# source file and line (read from the portable PDB): project not built (error)
    or older than its sources (warning), load failure, contract without implementation (located at the contract in
    YAML), implementation of an undeclared contract, wrong kind, wrong output type, duplicate implementation, and an
    unusable implementation class.
  - The runtime refuses to start (exit 2) on any error, as it does for model errors.
- **Test helpers.** A new project `Karu.Extensions.Testing`. It loads a model folder and an extension assembly, builds
  input records by field name, and runs calculations and rules through the same invoker and JSON as the runtime. It has
  no test-framework dependency.
- **Sample.** `samples/backoffice/extensions/Catalogue.Extensions` with one stored calculation and one rule on Product:
  - `premium: { type: bool, computed: IsPremium, stored: true }`, true when the price is 1000 or more;
  - `rules: [PremiumNeedsWarranty]`: a premium product needs at least 12 warranty months, error on `warrantyMonths`.

  Also an xunit test project `Catalogue.Extensions.Tests` that uses the test helpers, and the sample's alter migration
  `0002` that adds the `premium` column on both dialects.
- **Command declaration.** `rules` stops being an unknown key on commands. `handler` and `emits` remain unknown keys.
- Not in this change: the typed Roslyn source generator (ADR-0004, later), an out-of-process host, hot reload of
  extensions (ADR-0010), handlers, events and subscribers, a data-read API for `reads`, child collections, cascading
  recalculation, a recalculate command, and NuGet packaging of the SDK (it is a project reference for now).
- No new NuGet or npm package. The SDK needs none. Assembly loading and PDB reading use the .NET shared framework
  (`System.Runtime.Loader`, `System.Reflection.Metadata`). The test projects reuse the existing xunit 2.9.3,
  xunit.runner.visualstudio 3.1.5 and Microsoft.NET.Test.Sdk 18.11.0.

## Decisions relied on

ADR-0002 (no logic in YAML; conditions stay structured), ADR-0004 (untyped record API first), ADR-0005 (in-process
behind one invoker, JSON-serialisable contracts), ADR-0018 (error and label shapes; the row filter stays out of scope),
ADR-0023 (rules attach to explicit standard commands, server-side enforcement), ADR-0006 (stored columns through
generated SQL migrations, built by add-alter-migrations), and pilot-model questions 4 and 6.

## Models touched

- **Application model:** `contracts`, the field keys `computed` and `stored`, and `rules` on entities and commands.
  The application model references only its own entities and contracts. `reads` may name application entities only.
- **UI model:** no new keywords. The computed UI marks computed fields read-only and leaves them off create pages.
- **Infrastructure model:** none. The `extensions/` folder is a code convention next to the model, not a model file.

## Capabilities

### New Capabilities
- `extension-sdk`: the record API, contract base classes and rule results, the JSON wire format, the one invoker
  interface and its in-process implementation, and the test helpers.
- `extension-loading`: contract declarations and `reads` checks in the model, the extensions folder convention,
  discovery of built projects, and load-time matching of implementations to contracts with file-and-line diagnostics.
- `computed-fields`: declaring computed and stored fields, their storage and migrations, recalculation on save, read
  calculation, query restrictions and the stated staleness limits.
- `business-rules`: rules on entities and commands, when they run, how failures map to fields, and extension failures.

### Modified Capabilities
- `commands`: "Command declaration" now allows `rules`.
- `data-api`: "Update one record" no longer replaces computed fields.
- `ui-metadata`: "List page content" and "Form page content" treat computed fields as read-only or leave them out.
  The sample-derived scenarios "Product list columns" and "Product detail sections" gain `premium`.
- `metamodel`: "Entities and fields" holds contracts, computed and stored flags and rules. The pilot Product field
  list gains `premium`.

## Impact

- New projects: `src/Karu.Extensions.Sdk`, `src/Karu.Extensions`, `src/Karu.Extensions.Testing`,
  `tests/Karu.Extensions.Tests`, `tests/Karu.Extensions.Testing.Tests`,
  `samples/backoffice/extensions/Catalogue.Extensions` and `.Tests`, all in `Karu.slnx`.
- Changed: `schemas/app.schema.json`, `Karu.Metamodel` (contracts, computed, rules), `Karu.Model` (rules, codes,
  extension diagnostics), `Karu.Data` (storage of computed fields, save pipeline), `Karu.Ui` (read-only computed
  fields), `Karu.Runtime` (startup loading, 500 `extensionFailed`), `Karu.Cli` (`validate` matches extensions),
  `web/e2e/serve.sh` (builds the sample extension).
- Sample: `catalogue.app.yaml`, a new migration `0002` per dialect, and the snapshot.
- Docs: ADR-0004 and ADR-0005 amended, pilot-model README questions 4 and 6 settled and build step 5 marked partly
  done, the design plan's Extension SDK section, an SDK README, the runtime README and the root README test table.
