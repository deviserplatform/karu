# Design: add-scenario-tests

## Context

See proposal.md for motivation and the delta specs for observable behaviour. This is Phase 5.2, pilot build step 9, not an implementation of the five-feature pilot.

Observed seams:
- ModelLoader.cs reads only the exact app/UI filenames and query SQL, warning KARU604 for other feature files. LoadedFeature already carries positioned YAML and separate SQL resources. SchemaCheck.cs explicitly registers eight schema kinds; Karu.Model.csproj embeds schemas/*.schema.json. SchemaKeywordTests.cs pins the eight filenames and checks the subset/embedded equality.
- ModelRules.Apply runs after loading. MetamodelBuilder.Build(loaded) produces the application model and separate identity/connector/notification/job definitions. Scenarios must stay outside AppModel, UI/infra definitions and migration snapshots; do not create a reverse metamodel dependency.
- ExtensionTestHost in Karu.Extensions.Testing calls InProcessInvoker through the JSON wire protocol, but accepts a supplied assembly, permits partial contract matching, returns fake subscriber writes and does not own a database or normal write transactions. FakePort/FakeJobContext are extension-unit-test helpers, not runner substitutes.
- RuntimeHost.Build composes the real RecordService, CommandService, ApprovalDecisionService, PlatformUserStore, PlatformUserDirectory and ApprovalRuntimeContext with one TimeProvider. It also resolves the deployment datasource, requires already-applied application migrations and starts HTTP identity/delivery/jobs: starting that whole host is not a safe scenario shortcut.
- Crucially, ApiEndpoints.cs calls Access.Allows before calling RecordService/CommandService. Those service entry points are not a complete external authorization boundary. CommandService.Run accepts custom commands only; explicit kind commands run through standard CRUD.
- RecordRules.cs reduces named rule outcomes to FieldError(field, "rule", message), dropping the rule's identity. Rule-name assertions therefore need runner-local invocation observation, not message parsing or guessed attribution.
- ApprovalRepository/ApprovalRecordService expose requests, steps and assignments. A requested step is stored as Active, future steps as Waiting; rejection stores a Rejected assignment and request but a Cancelled active step. The scenario's business-facing state must be projected explicitly.
- PlatformUserStore.SignIn persists user and roles atomically. PlatformUserDirectory reads durable roles in the write transaction. DevIdentity.SubjectFor uses dev:<name>. This is the correct provisioning path, not Upsert alone.
- MigrationRunner, MigrationStatus, PlatformMigrationRunner and PlatformRegistrySynchronizer provide the migration/registry pipeline. SqliteProvider.Writes, Values and QueryCompiler plus Dapper provide direct setup without hand-written entity SQL.
- samples/backoffice currently has only ManagerReview, any, with P2D escalation to Admin. Finance exists in the manifest/devIdentity but cannot read Product. Numerous sample helpers assume Manager approval publishes; SampleApprovals.cs also rewinds exact YAML text for migration goldens. Those consumers must move with the sample, not break early waves.

The requested ADRs are 0015, 0017, 0022, 0025 and 0027; ADR-0011 constrains schemas. ADR-0028 amends subscriber timing: subscribers execute inside the business transaction, external notification delivery after commit.

## Goals / Non-Goals

Goals: a data-only scenario contract; position-preserving validation; real engine behaviour with explicit authorization; deterministic isolated storage and clocks; a CLI suitable for the next CI stage; green intermediate waves.

Non-goals: generating application schema instead of applying committed SQL; PostgreSQL scenario execution; jobs/time advancement; external delivery assertions; HTTP/browser testing inside karu test; new application/UI/infra keywords; loops, variables, expressions, aliases, queries, snapshots, golden files or result-per-step syntax in scenario YAML; packages or a root VS Code app-repository kit. Existing browser regression flows do change when the approved sample gains a step.

## Decisions

### D1. Confirmed scope choices

The user explicitly approved these during proposal clarification:
1. Extend the real sample ProductApproval with FinanceReview after ManagerReview, both any. Publication waits for both; update affected tests and docs late. Rejected: hiding the requested two-step example only in a private fixture.
2. Scalar references/selectors search all eligible unique fields and require exactly one distinct live target. Missing/ambiguous resolution fails; approval selection narrows by applicable definitions and named step. Rejected: prohibiting Customer because it has number and email unique.
3. Provision every devIdentity user and deterministic synthetic users for roles used by the scenario before its steps. Synthetic callers are real persisted actors with exactly one role and participate in approvals/notifications. Rejected: an in-memory role bypass invisible to the directory.

### D2. Separate positioned documents and shared schema

Add an optional Scenarios YAML property to LoadedFeature, analogous to Ui, with source nodes intact. Parse the exact <folder>.scenarios.yaml only after schemaVersion succeeds; no scenario file is valid and adds no warning. Misnamed files still get KARU604. Store a parsed/validated ScenarioSuite under Karu.Model/Scenarios, not Karu.Metamodel. The loader/name validator may use the application YAML declarations and existing name-resolution helpers; it must not recursively call MetamodelBuilder.Build from ModelRules.Apply.

Use the existing YamlTree and diagnostics infrastructure (YAML 1.2, duplicate/anchor/alias/merge refusal), and register SchemaCheck.Scenarios. The embedding glob already includes the new file. Update SchemaKeywordTests and Embedded_schemas_are_the_files_under_schemas from eight to nine and keep SchemaDefinitionsTests green. Do not alter app.schema.json, ui.schema.json, manifest.schema.json or infrastructure schemas to allow scenario keys.

Use draft-07 properties/additionalProperties/definitions, required, enum and oneOf/anyOf for fixed action/identity/error alternatives; literal true uses enum [true], never const. Dynamic entity/row field maps are open only structurally and are fully name-checked semantically. Pattern/name validity belongs to semantic validation where the shared subset cannot express it. Reject extra action keys and both identity alternatives. `scenarios: []` and `given: {}` are valid; a case needs a nonempty name, given, when and expect; an empty expectation map and empty partial row are refused (no accidental vacuous case). Names are unique per file; now needs an explicit timezone and is normalised to UTC.

Document the VS Code association **/*.scenarios.yaml -> scenarios.schema.json using the actual distributed schema path. There is no root .vscode/settings.json today; do not change spike copies or introduce the Phase 5.3 repository kit. An author can use the documented mapping with the shipped schema.

Rejected: putting scenarios into AppModel, extending application schemas, schema-only name checking, and a second YAML parser.

### D3. Exact surface grammar

The following are format examples, not implementation edits:

    scenarios:
      - name: A rule refusal
        now: '2026-01-01T09:00:00Z'
        given:
          Brand: [{ name: Lumina }]
          Category: [{ name: Televisions }]
        when:
          create:
            entity: Product
            set: { sku: TV-1, name: Television, brand: Lumina, category: Televisions, price: '1500.00', warrantyMonths: 0 }
          as: { user: manager.dev }
        expect:
          rejected: true
          errors: [{ rule: PremiumNeedsWarranty }]

Use exactly the following six step shapes everywhere in schema, docs and samples; no alternate spelling is accepted:

    { command: RepriceProduct, on: TV-1, input: { percent: '10.00' }, as: { role: Manager } }
    { create: { entity: Product, set: { sku: TV-1, name: Television, brand: Lumina, category: Televisions, price: '100.00', warrantyMonths: 12 } }, as: { user: manager.dev } }
    { update: C-1, entity: Customers.Customer, set: { name: Ada Lovelace }, as: { role: Support } }
    { delete: TV-1, entity: Product, as: { user: admin.dev } }
    { approve: { record: TV-1, step: ManagerReview, comment: Ready }, as: { user: manager.dev } }
    { reject: { record: TV-1, step: FinanceReview, comment: Not ready }, as: { user: finance.dev } }

`input` is optional only on custom command; omitted means {}. `set` is required (an empty map is allowed so normal required-field refusal can be tested). `comment` is optional and normalises to the engine's empty string, not null (ApprovalDecisionService.Decide rejects null). Update/delete carry the scalar record in the action value, matching the pilot's update convention. `command` resolves a custom command only; an explicit kind command must use the matching CRUD shape. Correct pilot DeleteOrder command steps to delete steps.

`given` and entity `expect` map local or qualified entity names to row lists. Value objects use nested maps; children use the declared collection name and row list under the root. No standalone child entity, platform fixtures, expression expansion or ID aliases. `expect` may combine row assertions with a final refusal, but rejected and forbidden are exclusive. Errors is a nonempty list of exactly { rule: name } or { field: path }, and is legal only with rejected: true. No message regex, error-code key, count, absence, live/deleted or results keyword.

`expect.Approval` rows require all of record, step and state; `expect.Notification` rows require to and message. `to` accepts an exact devIdentity name, or { role: X } to identify the synthetic actor for a role used by this case. Role here never means expand to everyone with the role; use one row per desired recipient. This avoids introducing a synthetic-user spelling into YAML. Local business entities named Approval/Notification are reached through qualified entity keys; unqualified keys in expect are reserved projections, and given refuses the platform projection forms.

### D4. Name checking and diagnostic contracts

Add Codes.ScenarioReference = KARU328 (unused next values code at inspection), covering scenario semantic names and contextual misuse, with YAML node positions. Fixed shape failures keep existing KARU1xx/2xx codes. Use one semantic category rather than many new codes. Example message templates:
- `scenario '<case>': command '<name>' was not found in <Feature>; did you mean '<suggestion>'?`
- `scenario '<case>': <context> has no field '<name>'; fields: <ordered names>`
- `scenario '<case>': user '<name>' is not a devIdentity user`
- `scenario '<case>': role '<name>' is not a declared ordinary role`
- `scenario '<case>': <reason>` for contextual misuse (including a kind command, standalone child, platform given key, illegal projection state, duplicate scenario name or invalid now).

Suggestions are present only when supported by the existing resolver and a close name; cross-feature unqualified references receive a qualify-it hint. Enumerate legal names in declaration order. Diagnostics use model-relative file(line,column) and the existing Diagnostic formatter; do not expose absolute host paths or secrets. Gate semantic checks on trustworthy YAML/schema and declaration contexts to avoid cascades.

Validate given/expect row fields (nested value parts and children), create/update set keys, command inputs, expected field paths, declared rule contracts of kind rule applicable to the operation/descendant context, entity enum literals, approval step/state, identities and roles. Fixture primitive values must fit field storage types; do not execute business rules during validate, require every reference value to already be in given, or reject missing command-required input that the case is meant to test. A reference introduced by an earlier create can resolve only at execution. Scenario cross-feature names never add production dependency edges.

For `errors.rule`, named C# rule contracts are the main case. Also accept the existing built-in refusal identifiers `notAvailable` and `referenced` as reserved selectors for those actual engine error codes (not arbitrary unknown names). `readonlyWhen` is not an extension rule name; the pilot example becomes rule: notAvailable. Field selectors match the exact runtime field path, including command input, nested value parts or collection indices where the engine reports them; validate root/part/collection names rather than allowing typos in indexed paths. Do not parse rule names from human error messages.

### D5. Runner assembly and composition

Add a package-free Karu.Scenarios class-library project referencing the existing Model, Data, Data.Sqlite and Extensions projects (no Runtime or Extensions.Testing dependency), and register it in Karu.slnx. Use the installed Microsoft.AspNetCore.App framework reference for the same configuration/user-secrets APIs already used by Runtime, not a new NuGet package. CLI references the new project; existing Karu.Cli.Tests hosts runner integration tests, so no new test-package declarations are needed.

Expose immutable scenario/results/location types, a prepared suite and a per-case disposable execution context. Group 3 owns these shared contracts first; later groups implement seed, actions and expectations in separate files. Prefer optional collaborators or separately testable services until the final ScenarioRunner orchestration lands; do not wire a fake passing runner into the CLI early.

Load/validate the whole model and extensions once per invocation using ModelLoader, MetamodelBuilder and ExtensionLoader.Load, with require-all matching as runtime uses. Karu never invokes dotnet, MSBuild or shell commands to build an extension. Build output errors/stale warnings retain the existing KARU912/913 contracts. Load only when structural/name validation succeeds. Per scenario instantiate the invoker/gateway context anew from matched contracts; extension static/global state and external connector side effects are outside database isolation and must be documented.

Port settings follow SettingResolver.Resolve: configuration via appsettings.json, appsettings.Development.json, environment variables (colon mapping), and the Development user-secrets store karu-<app>; secret lookup stays environment then that store only. Build a configuration rooted at the model folder without mutating the caller's current directory or global ASPNETCORE_ENVIRONMENT. Reuse SettingResolver, PortGateway, InProcessInvoker, SecretRedactor and ConnectorPositions rather than starting ConnectorStartup's WebApplicationBuilder. Missing required settings retain KARU709 and safe names, never values. The sample FakeTaxRegistry must work without real HTTP/OIDC services. Development selects configured bindings; it does not silently replace a real adapter with a fake. A configured real connector can have external effects: authors choose a fake in Development and the docs warn that the runner cannot roll them back.

Do not construct JobHost, Quartz scheduler, JobStartup, escalation service timers, identity provider settings or NotificationDeliveryWorker. NotificationService still writes normal in-app and delivery-intent rows with the business transaction; no external delivery is awaited. Reject startup/configuration failures as failures, not expected business refusals.

Rejected: starting RuntimeHost (deployment connections, jobs and HTTP), faking RecordService, or expanding ExtensionTestHost into an infrastructure host with new transitive SDK-consumer dependencies.

### D6. Private SQLite lifecycle and time

Use a unique temporary directory under Path.GetTempPath (which this host redirects to its scratch area) and a SQLite file, not :memory: (services open multiple connections). Never pass through DataSources.Select defaults/environment: explicitly create SqliteProvider at the private path, regardless of KARU_DATASOURCE, KARU_DATABASE or PostgreSQL deployment settings. Require the model to declare SQLite and have reviewed migrations/sqlite plus the committed snapshot; a PostgreSQL-only model fails with a clear SQLite-only message. Do not fabricate migration SQL or modify the model to select SQLite.

Per case: register handlers; MigrationRunner.Migrate the committed SQLite scripts; check MigrationStatus against the model/snapshot; run PlatformMigrationRunner.Initialize with PlatformRegistrySynchronizer and channel names; prepare/check SQL query columns as runtime does; provision users; seed in one transaction; execute steps as separate normal root transactions; evaluate assertions in a consistent read context. Fail setup at the case's location with the failing migration/fixture location where available. Missing/unreviewed/broken migrations fail, not skip.

Dispose transactions, readers, gateway, connections and providers on every path, clear only relevant SQLite pooling resources if necessary, then remove the private directory including WAL/SHM. Cleanup failure is a scenario failure and is reported safely, not swallowed as success. Continue to the next independent case. Do not copy or touch data/backoffice.db, migrations or extensions output. Tests fingerprint deployment sentinels and count created/deleted private contexts.

A small FixedScenarioTimeProvider supplies `now` (default 2026-01-01T00:00:00Z), normalised to UTC, to RecordService, CommandService, ApprovalDecisionService and PlatformUserStore and any context timestamp helpers. Stored timestamps retain existing millisecond truncation. Migration journal bookkeeping need not use this business clock. No advance-time syntax, delays or timer execution; test $now, audit, approval and notification timestamps explicitly.

### D7. Identities and direct given data

Provision configured dev users in configuration order with SignIn(dev:<name>, <name>, null, roles), then distinct roles used by steps in ordinal order. Synthetic actor names are scenario-role:<Role>, subjects scenario:role:<Role>; they cannot collide with dev:<name>. Caller.Subject is always explicit. Set no unrestricted/System bypass. Persist only one synthetic user per used role per case. Notification expectation {role:X} validates that X is used as a step role. All users and roles are visible to PlatformUserDirectory, so an any step may have more assignees than the examples assert; an all step intentionally includes every provisioned eligible user.

Use ApprovalRuntimeContext with the same model commit for every action in that case, normal notifications binding and no delivery signal. Resolve commit read-only once (prefer the existing supplied KARU_MODEL_COMMIT/Git convention; fall back to a stable runner-local marker for non-Git fixture folders), never infer privilege from it. Do not add a scenario keyword for commit.

Direct setup is a dedicated seeder, not RecordService.Create/SavePipeline. Validate storage types, enum values, required stored inputs and DB constraints; fill platform live/deletedAt and generated ids internally, apply existing literal enum defaults, flatten value parts and attach child owner links. Allow explicit state and stored computed values to construct a fixture; do not calculate omitted stored computed fields or invoke requiredWhen/readonlyWhen/business contracts. Omitted nullable stored computed fields remain null. Reject id/deletedAt fixture assignments. Required business state can intentionally be seeded without side effects; authors must use a when transition/create to start an approval.

Resolve fixture reference dependencies before inserting, including rows declared later and same-entity acyclic references. Topologically insert roots/rows and then children in one setup transaction; if required-reference cycles cannot be satisfied, fail at their reference nodes rather than depending on input order or disabling FK constraints. Nullable-reference cycles may be patched after inserts through the provider write builder inside the same setup transaction. No disabling foreign keys, approval/audit hooks or synthetic business writes. Use provider.Writes.Insert/Update, provider.Values and Dapper. Reads go through QueryCompiler; no new hand-written application SQL.

### D8. Selectors, action authorization and outcome attribution

The shared resolver uses every declared stored scalar unique field except platform fields; it performs type-aware comparisons and de-duplicates entity/id matches. A numeric scalar is a unique int value only when the field type is int, not a generated id fallback. For known-entity selectors/ref fields, scope to that entity. For approval steps/projections, scope to approval definitions in the scenario's own feature declaring the named step, then their target entities. More than one distinct eligible entity/id or applicable request fails; never silently take latest/first. Decision resolution selects the caller's assignment for the one target/request/step (a non-owner decision must still be refused by the engine, not granted by a broad repository lookup). A missing target/request is a runner failure, not an expected rejected/forbidden result.

Resolve business row identity using live-only platform observation, then run the normal caller-specific engine so its row filter still decides visibility. Before any action/storage dispatch apply Access.Allows as ApiEndpoints does, including the System boundary in no-role models. CRUD calls RecordService with explicit Caller; custom command calls CommandService.Run with explicit Caller; approve/reject calls ApprovalDecisionService.Decide. Standard CRUD uses the explicit kind replacement automatically. Never pass a user-selected System name to internal completion/job paths. Reference inputs are resolved to ids before submitting normal JSON validation.

A runner-local observing IExtensionInvoker decorator forwards each call exactly once to the normal InProcessInvoker and records contract + rule outcome for the current step, including nested subscriber/completion invocations. Reset the observation per step. Only a normally returned refusal with actual errors can match errors.rule; a failed observed rule must be the source of a matching actual rule error, not just a rule that ran earlier. Invocation failures and extensions throwing always fail even if a rule was observed before them. No global RuleError/FieldError/API changes or new callback in the save pipeline are needed. Test two rules returning identical text, a passing rule, nested failures and final-completion rollback.

Normalise to Success, Rejected (validation/business conflict with errors), Forbidden, or UnexpectedFailure. Match field selectors against actual FieldError.Field; match declared rule selectors through attributed observations, or reserved notAvailable/referenced against exact actual codes. Do not convert notFound, modelChanged, migration errors, missing assignment resolution, connector/extension exceptions or any arbitrary exception into rejection. Earlier failure stops that case; only the last step may match a refusal and then run all row assertions. Earlier successful root transactions stay committed; rollback assertions observe only the failed step's rollback, not a suite-wide rollback.

### D9. Expectations and safe reporting

Entity assertions observe all live database records, not the final caller's UI permissions/row filter. Use unfiltered platform reads through existing compiler/reader services, filling non-stored calculations only if requested. For every partial expected row find exactly one matching record; recursively compare named value parts and child rows under that one owner. References compare their unique scalar values, not generated ids or display labels. Empty row lists are vacuously satisfied, not an absence assertion; duplicate listed rows are independent assertions, not an exact cardinality or distinctness constraint.

Compare with existing field conversion semantics: ordinal strings and enum names, bool/int typed values, decimal numeric equality at declared precision/scale (no new epsilon/double comparison), ISO date/datetime normalised to logical date/UTC, null only to null. Preserve YAML string identity, including on/yes, and nested error paths. Do not coerce arbitrary strings into unrelated logical types. Capture actual candidates as stable model-field-ordered projections; no opaque generated ids in the expected side.

Approval rows project one stored request/step, not one assignment. Public states are Waiting, Requested, Approved, Rejected, Cancelled, Skipped. Requested maps to Active; Approved/Waiting/Skipped map directly. Rejected means this step has a rejected decision and its request is Rejected (even though stored step status is Cancelled). Other cancelled steps project Cancelled. More than one applicable run remains ambiguous; no new run-selector keyword in this slice. Notification rows match exactly one durable notification for the resolved user and rendered body; ignore other users/messages/delivery states. Read via the existing platform compiler/repositories, not external delivery/polling.

A ScenarioResult carries name, primary source location, phase, actual outcome/errors and zero or more assertion mismatches. Reporter emits `PASS <relative-file>:<line> <name>` or `FAIL ...`, then indented `expected: ...` and `actual: ...` for each failure, with the most precise YAML action/value/expectation node. Failures in setup/runtime use expected setup/action success versus the safe actual failure. Continue through remaining assertions when possible and through later cases; never let one case suppress its line or later cases. Use stable scalar formatting, no terminal stack traces/SQL/configuration dumps. Apply SecretRedactor to connector-origin details; expectation field values are user-authored test data and may print, so docs forbid real personal data/secrets in fixtures.

### D10. CLI, sample integration and rollout

Keep Program.Run(args, stdout, stderr) and its existing exit contracts. Add test with exactly a folder and optional manifest feature name (`catalogue`/`customers`), matching existing `karu ui` feature resolution. Cross-feature element references still use PascalCase qualifiers (`Catalogue.Product`/`Customers.Customer`), not folder slugs. Usage/unknown feature returns 2, validation/composition/case failures 1, no selected cases prints `0 scenario(s)` and returns 0 after validating the model without requiring runner-only settings or a database. PASS/FAIL lines and expected/actual go to stdout; invocation/preflight diagnostics to stderr. Model validation includes every scenario even when selection executes only one feature. Tests pin exact names rather than silently normalising source identifiers.

Before changing the sample, update backend and browser helpers to handle one or multiple steps explicitly (do not make a helper auto-approve every step on behalf of the same Manager). Build temporary two-step sample copies to verify compatibility while the real sample is still one step. Then introduce the real FinanceReview after ManagerReview, give Finance Product read only, preserve current dev users, existing state machine and Manager P2D escalation; no UI/model keyword or schema/migration changes. Every live sample Active-product setup signs in Finance and makes both decisions with correct separate users, then restores the original caller. OIDC flows must persist a Finance identity/role too rather than falling back to a dev bypass. Manager escalation only advances to Finance, never directly publishes.

Sample scenarios use seeded Brand/Category for a premium warranty refusal; seeded Active Product then DiscontinueProduct for a transition; direct System PublishProduct for forbidden; create then Manager and Finance decisions with intermediate/final assertions in separate cases; Finance rejection with comment; ProductAwaitsApproval notification for manager.dev; customer BlockCustomer input and blocked state, conditional taxNumber field refusal, nested billing/addresses and fake VerifyTaxNumber. Do not require every normal field on partial expectations. No fixture Approval rows.

Correct all pilot orders examples to this grammar, filling customer/value objects, product/reference dependencies and lines where rules require them, exercising submission before rejection, and identifying record on every Approval expectation. Preserve the design target's feature/step names and annotate unimplemented pilot contracts rather than claiming karu test can execute it. Delete examples use delete rather than explicit kind command dispatch; split/remove results and live/deleted assertions. A draft soft-delete and a final notAvailable refusal can be expressed but the supported positive-row expectations do not prove absence; tombstone proof stays in runner engine tests.

Dependency/waves: group 1 documents/schema/loader; groups 2 (names) and 3 (runner foundation) after 1 with disjoint files; group 4 (fixtures/resolution) after 2,3; group 5 (actions) after 4; group 6 (expectations/reporting) after 5; group 7 (CLI) after 6; groups 8 (backend helper compatibility) and 9 (browser helper compatibility) after 7 with disjoint files; group 10 changes sample/scenarios and sample-derived assertions/docs after 8,9; group 11 is integration only. Every group has its own tests/docs; no docs-only trailing group.

### D11. Regression-gate baseline exceptions (decided during apply)

The user approved retaining the two deliberately pinned baseline skips from commit `bad8a8c`, rather than expanding this change to resolve the separate D9 stale-pending-approval re-entry finding:
- `Karu.Data.Sqlite.Tests.ApprovalCancellationTests.Reentry_after_out_of_band_exit_replaces_the_stale_pending_run_instead_of_failing`
- `Karu.Data.PostgreSql.Tests.ApprovalCancellationTests.Reentry_after_out_of_band_exit_replaces_the_stale_pending_run_instead_of_failing`

These are the only permitted backend skips. PostgreSQL regression coverage still requires `KARU_TEST_POSTGRES` and a reachable server; new skips and skips caused by disabled/unconfigured provider execution fail acceptance. Report both exact exceptions and their counts in every full gate. Keep the stale-run finding unresolved and visible; do not remove its assertions, unskip it without a fix, or claim a zero-skip backend run. The required frontend gate retains its existing viewport-specific skips and must introduce no new skips.

## Risks / Trade-offs

- Direct setup can construct business-invalid states -> intentional fixture power; validate storage shape and constraints, keep normal engines exclusive to when, document the distinction.
- Named rules are absent from FieldError -> runner-local invocation attribution tests, not protocol changes or string matching.
- Synthetic actors change all/atLeast counts -> provision deterministically before execution, document full eligible population; prefer named dev users in approval samples.
- Scalar matches can be ambiguous across unique fields or approval definitions -> fail explicitly, never first/latest; broader selector syntax is a later change.
- Two-step sample ripples through many tests and exact migration rewinds -> compatibility groups before the sample switch; keep model/migration bytes unchanged until the owning group and gate SQLite plus PostgreSQL and real-browser smoke afterwards.
- SQLite REAL and decimal readback -> reuse existing converters/scale; cases cover decimal boundaries and dates without claiming PostgreSQL runner parity.
- Real connector and extension globals escape database isolation -> Development fake bindings, explicit warning, no claim that process globals or remote services reset per case.
- Frozen clock prevents retry/escalation progress -> deliberately do not start workers/jobs or promise timer coverage.

## Migration Plan

Planning only now. During apply, add loader/schema first without sample changes; add runner/tests and CLI; make existing sample helpers step-aware; switch sample and add scenarios in the late integration group. No migration script/snapshot regeneration, data recreation, entity changes or production database operations are required. The additional approval step is an existing application declaration, registered on fresh test databases. On existing running dev databases, follow the existing model-commit handling for pending approval runs: finish/cancel old runs under the existing policy; do not rewrite their historical steps. Rollback removes scenarios/runner/CLI and restores the sample definition; never roll back by altering historical platform approvals.

## Open Questions

No blocking contract or scope questions remain after D1. Deferrable follow-ups, excluded from this change: explicit named selectors for ambiguous/multiple approval runs; absence/count assertions for soft deletes; clock advancement/jobs; external-channel delivery assertions; process-isolated extension execution. The pilot README introduction is stale (it says the running sample has only flat entities/no references); correct that status paragraph while updating the scenario support row, but do not promote the whole pilot to implemented.
