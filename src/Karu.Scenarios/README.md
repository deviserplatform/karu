# Scenario execution

`Karu.Scenarios` composes the existing engine without starting `RuntimeHost`. It references `Karu.Model`, `Karu.Data`, `Karu.Data.Sqlite` and `Karu.Extensions`, plus the installed `Microsoft.AspNetCore.App` configuration framework. It adds no packages, Runtime dependency or extension-testing dependency.

## Preparation and case ownership

`ScenarioPreparation.Prepare(folder)` loads the whole model; its `LoadedModel` overload permits a caller that already validated the model to retain the same positioned cases. Preparation builds the metamodel (or reuses a whole-model build via `PrepareValidated`), requires a declared SQLite datasource, and calls the full `ExtensionLoader.Load` matcher once. Extensions must already be built by the developer. Missing output retains KARU912, stale output retains KARU913, and unusable output retains the loader's diagnostics. Preparation never runs dotnet, MSBuild or a shell to compile extensions. Its only subprocess is read-only Git commit discovery when `KARU_MODEL_COMMIT` is not supplied; non-Git fixture folders use the stable `scenario-local` marker.

A successful `ScenarioPreparationResult` owns a disposable `ScenarioPreparedSuite`. Its `Cases` retain manifest/file declaration order and source nodes. `OpenCase` accepts a case from that suite and returns a disposable `ScenarioContext`; an optional invoker decorator supports later rule observation without replacing the engine. Dispose each context after use, then the suite. The suite also closes any still-live contexts before disposing matched prototype instances and configuration. ScenarioRunner composes these APIs into real case execution; consumers select cases and report the returned results.

Each context receives fresh matched contract and port-adapter instances, an `InProcessInvoker` and `PortGateway`. Matching may instantiate prototypes during preparation; prototypes are not execution instances. Successfully constructed disposable/async-disposable collaborators are released even when a later constructor or composition operation fails. Cleanup attempts all resources and removes the private directory even if one disposer throws. A cleanup failure is reported as a `ScenarioFailure`, never success. An extension whose own constructor throws after acquiring a resource remains responsible for releasing that resource before throwing.

Bindings sharing one matched adapter instance share its one fresh clone within each case, preserving Runtime's within-case behavior without sharing that clone across cases.

Preparation uses an ownership callback on `ExtensionLoader.Load` and its contract/channel/port/job/identity matchers to retain every successfully constructed prototype, including instances rejected by later matching checks. Job constructor-validation instances are owned too, but no job is executed. Failed preparation disposes these instances and reports cleanup problems alongside the original diagnostics. Existing loader/matcher overloads keep their original behavior; the callback adds no partial-matching or runtime bypass.

Scenario preparation supplies a safe exception-description policy to that overload: constructor/load diagnostics retain their codes and source positions but suppress raw exception details, which can contain credentials, SQL or host paths before settings are resolved. Copied-project PDB locations are displayed relative to the model's extension project. Existing validation/runtime loader overloads retain their diagnostic text. Connector calls after composition still use the configured `SecretRedactor`.

## Storage boundary

Every case explicitly constructs `SqliteProvider` for a unique temporary file under `Path.GetTempPath()`. There is no `:memory:` database, deployment datasource selection, or use of `KARU_DATASOURCE`, `KARU_DATABASE` or PostgreSQL deployment connections. Multiple engine connections see the same case-local database. A PostgreSQL-only model is refused.

Committed reviewed `migrations/sqlite` scripts and `migrations/model-snapshot.json` are required. Context creation applies the existing migration runner, checks migration/snapshot status, checks SQL query columns, and initializes platform migrations, entity/approval/channel registries. It never generates application schema. Missing, unreviewed, broken or mismatched migrations and SQL-column failures are setup failures, with safe source locations. Deployment database files, committed migration bytes and extension output remain untouched. Context disposal removes the database directory, including WAL/SHM; it never clears other databases' pools or sweeps unrelated temporary directories.

Context creation alone does not execute `given`, `when` or `expect`; ScenarioRunner invokes the separate seeder, action and observation services.

## Time and identities

One `FixedScenarioTimeProvider` supplies the default `2026-01-01T00:00:00Z` or the case's timezone-bearing `now`, normalized to UTC. It is passed to records, commands, decisions and the platform user store. Business timestamp storage retains the existing millisecond truncation; the clock itself retains its full supplied precision and never advances. `$now` command sets use this clock. Existing field-default restrictions remain unchanged (no new datetime-default syntax). Migration journal bookkeeping is not business time.

All configured dev users are signed in in configuration order through `PlatformUserStore.SignIn`, including their stored roles. Distinct roles used by case steps then receive synthetic users in ordinal role order:

- name: `scenario-role:<Role>`
- subject: `scenario:role:<Role>`
- roles: exactly that ordinary declared role

Named subjects remain `dev:<name>`. Every execution caller has an explicit subject; none is System or unrestricted. `PlatformUserDirectory` sees both named and synthetic actors. An `any` step may therefore have several assignments; an `all`/`atLeast` step deliberately includes the whole provisioned eligible population, not just the user named in a later decision. Cases do not share users or persisted roles.

## Development connectors, not a web host

Configuration is rooted at the model folder, without changing the process current directory or `ASPNETCORE_ENVIRONMENT`. It reads base JSON, Development JSON and colon-mapped environment variables, then adds the Development `karu-<app>` user-secrets store, matching Runtime's late store addition. Consequently a store value for a normal configuration key overrides the environment value. Secret references separately follow `SettingResolver`: environment first, then that user-secrets store only; ordinary JSON configuration is not a secret fallback.

Only settings required by the bound adapters are resolved. Missing values retain KARU709 at `infra/connectors.yaml` with safe setting/secret names rather than values. `SecretRedactor` sanitizes connector failure details before they cross the gateway's reporting boundary. Use synthetic test data; real personal information and secrets do not belong in fixtures or expectations.

The sample's configured `FakeTaxRegistry` works without HTTP/OIDC services. Development uses the declared adapter; it does not silently substitute a fake for a real binding. Authors must choose fake bindings themselves. A real connector can affect a remote service, and extension static/global state can survive across cases: neither is rolled back by the private database. This is database isolation, not a process sandbox.

No web identity provider, `JobHost`, Quartz scheduler, escalation timer or external notification delivery worker is constructed. Normal engine transactions still store approval, notification and delivery-intent rows. Pending external delivery does not block a case, and advancing clocks/timers or external delivery assertions are not supported.

## Foundation verification

From the repository root:

    export PATH=$HOME/.dotnet:$PATH
    dotnet build Karu.slnx
    dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~ScenarioContext|FullyQualifiedName~ScenarioClock|FullyQualifiedName~ScenarioIdentity|FullyQualifiedName~ScenarioConnector'

The tests use prebuilt sample output and explicitly test-built disposable connector/calculation probes. The probes check per-case state, sync/async disposal, failed full matching (including unbound instances), safe constructor diagnostics, reported preparation-cleanup failures, Runtime-compatible configuration/secret precedence and redacted failures. Storage tests fingerprint committed migration scripts/snapshots and cover SQL columns, deployment environment/sentinel isolation, multiple connections and real WAL/SHM cleanup. Clock tests exercise `$now`, audit, approvals, decisions, notifications and persisted user times without sleeping.

## Direct setup and scalar selectors

`ScenarioSeeder.Seed(feature)` inserts the case's complete `given` in a single setup transaction through provider write builders and Dapper. It does not call save services. State and stored computed values can be supplied intentionally; omitted enum defaults apply and omitted nullable computed fields remain null. Required storage fields, scalar types, precision/scale, uniqueness and foreign keys still hold. Conditional requirements, rules, calculations, handlers, events, approvals, audit and notifications never run during setup. Explicit null or omitted optional value objects keep all their parts null, including enum parts with defaults. Required value objects must be supplied even when their parts are optional. Nested value parts flatten into their declared columns; nested child rows receive their own generated ids and the owner's link. Generated/platform fields and non-stored calculations cannot be seeded.

The seeder resolves references across the entire fixture plan before writing, including later rows and cross-feature/self references. Required dependencies determine insertion order; nullable links can be patched inside the same transaction. Unsatisfiable required cycles fail at a reference node. Any insertion or reference failure rolls back every fixture write with foreign keys enabled. For example, a missing Category parent reports `expected: exactly one live Catalogue.Category matching 'Missing'` and `actual: Matched 0 distinct fixture/stored records.` A duplicated name reports the offending unique field without exposing SQL.

`ScenarioRecordResolver` is shared by setup, actions and expectations. Its compiler-backed observation ignores caller row filters but excludes soft-deleted rows. Scalar selectors search every declared stored scalar unique field of the target entity with compatible YAML types. The same row matching both Customer.number and Customer.email counts once; two different rows matching those fields are ambiguous and fail regardless of row order. Numeric unique integers require YAML integers; generated ids never act as fallback keys. An entity with no eligible unique key cannot be selected. Reusing a key from a soft-deleted record resolves only the live replacement. No preferred unique field or latest/first-row shortcut exists.

Focused setup verification:

    dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~ScenarioSeed|FullyQualifiedName~ScenarioReference|FullyQualifiedName~ScenarioIdentity'

## Engine actions and refusal provenance

`ScenarioSteps.Execute(feature, step)` creates an explicit persisted caller and checks `Access.Allows` before CRUD/custom-command storage dispatch, as the API does. CRUD uses `RecordService` and automatically respects explicit kind commands; custom commands use `CommandService`. System-only commands remain forbidden at the external boundary even when ordinary access checks are disabled. Resolving a live unique key never bypasses the engine's caller-specific row filter: hidden records fail as not found.

Approval selection searches only the owning feature's definitions declaring the requested step. It requires one distinct live target, one applicable request across its history, and the actor's own assignment. It then calls `ApprovalDecisionService.Decide`, including its persisted-role, ownership, read-permission, state and model-commit checks. Missing/non-owner assignments and ambiguous or missing requests are execution failures. Comments default to the engine's empty string. Each action uses a normal root transaction; a failed later action never undoes earlier successful commits. Completion, subscriber, approval audit and notification writes retain their normal rollback boundary.

Wrap each case's real invoker with `new ScenarioRuleObserver(inner, suite.Model)`. The observer forwards each invocation once, resets before every step and records only failed rule outcomes. Attribution requires corresponding actual `rule` errors, including owned-child field prefixes; identical messages from different rules keep their declared identities. Passing rules, wrapped subscriber errors and previous steps cannot claim a named refusal. An extension failure always produces an unexpected failure, even after observed rule failures. Per-step gateway call logs also detect connector failures when an extension catches `PortException` and returns a normal handler refusal; those cannot satisfy an expected business rejection. Gateway observation reuses its existing logging hook and records no input values. No `FieldError`, SDK wire format or engine callback changes are involved.

Outcomes distinguish success, business rejection with actual errors, forbidden access, and unexpected execution failure. Normal field/rule/availability/reference refusals retain their error codes; `notFound`, `modelChanged`, selector failures, connector/extension/storage exceptions and missing assignments cannot satisfy expected rejection or forbidden assertions. Reserved `notAvailable`/`referenced` selectors match actual engine codes. Unexpected exceptions expose safe positioned descriptions, without raw SQL, connection strings or extension exception text. Final-step matching and reporting belong to ScenarioRunner and ScenarioReporter, keeping action dispatch separate from expectations.

Focused action verification:

    dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~ScenarioStep|FullyQualifiedName~ScenarioAuthorization|FullyQualifiedName~ScenarioRuleProvenance|FullyQualifiedName~ScenarioApprovalStep'

Tests use real sample engine composition in disposable copies. A prebuilt group-owned rule probe supplies same-message, passing, throwing, child and subscriber rules; the test builds it explicitly, while the runner still never compiles extensions. The two-step and `all` approval fixtures leave the actual sample unchanged.

## Partial observations and case orchestration

`ScenarioExpectations.Check(feature)` observes all live rows in one consistent read snapshot through the provider's query compiler and Dapper. UI permissions and row filters do not narrow postconditions. Every partial expected row must match exactly one record on its listed fields; unrelated fields/records are ignored. Duplicate expected rows are independent assertions, and an empty row list is vacuously true rather than an absence assertion. Soft-deleted records never match.

Value parts remain nested, and child matches remain under their selected owner. Scalar comparison preserves YAML types and uses provider conversions for exact decimal scale, logical dates and UTC timestamps; arbitrary quoted strings do not become integers or booleans. References use the same live unique-value resolver as setup/actions. Stored computed fixtures are observed directly. A non-stored calculation runs only when requested, after ordinary stored identity constraints have excluded unrelated candidates, using the existing SDK schema/wire conversion and field validation. Observations never save or recalculate stored fields.

Approval assertions select one live target/request/step and project business states. Active storage is Requested; a rejected decision in a Rejected request projects Rejected even though that step is stored Cancelled. Other Cancelled, Waiting, Approved and Skipped states retain their meaning. Several `any` assignees do not make one step ambiguous; several applicable request histories do. Notification matching requires exactly one stored message for the exact named or synthetic recipient and rendered text. Pending external deliveries neither block nor require polling.

`ScenarioRunner.Run(suite, selectedCases)` owns each fresh case context through setup, actions, observations and disposal, continuing through independent cases. Only the final action can satisfy an expected refusal; earlier refusals and unexpected execution failures stop that case. Expected errors are partial selectors. Row postconditions still run after a normal final outcome, including an expected refusal, and independent mismatches are collected. Cleanup exceptions change a would-be pass to failure while remaining cases continue.

`ScenarioReporter.Write(results, writer)` reports one PASS/FAIL line per case in declaration order, followed by positioned expected/actual details for every mismatch and an agreeing summary. Incorrect field values use their precise expectation line when the stored identity selects one candidate. Actual candidate projections follow model field order; output excludes stack traces, SQL, connection strings and host paths. Control characters are escaped so a case name cannot add result lines. Use synthetic fixture data, since authored values may appear in a mismatch.

The passing output pinned by the reporting tests is:

    PASS features/catalogue/catalogue.scenarios.yaml:2 Engine actions
    1 scenario(s), 1 passed, 0 failed

Failure tests pin one `FAIL` line, a source location and `expected:`/`actual:` for each mismatch, deterministic output across repeated fresh runs, and `1 scenario(s), 0 passed, 1 failed`. A real throwing adapter disposer proves cleanup cannot produce a false PASS and still removes the private database.

Focused observation/runner verification:

    dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~ScenarioExpectation|FullyQualifiedName~ScenarioPlatformExpectation|FullyQualifiedName~ScenarioExecution|FullyQualifiedName~ScenarioReporting'
