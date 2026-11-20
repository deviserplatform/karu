# Tasks: add-scenario-tests

## Dependency overview

    wave 1:  1 Scenario schema, positioned document loading and authoring grammar
    wave 2:  2 Contextual name validation (after 1)
             3 Runner composition, private database, clock and users (after 1)
    wave 3:  4 Fixture insertion and shared unique-value resolution (after 2, 3)
    wave 4:  5 Engine-backed steps, authorization and outcome attribution (after 4)
    wave 5:  6 Expectations, orchestration and reporting (after 5)
    wave 6:  7 karu test CLI (after 6)
    wave 7:  8 Backend sample-consumer compatibility (after 7)
             9 Browser sample-consumer compatibility (after 7)
    wave 8:  10 Executable sample, two-step sample switch, pilot examples and docs (after 8, 9)
    wave 9:  11 Integration only (after 10)

Groups in the same wave own disjoint files/tests. Group 2 owns ScenarioRules, Codes and the semantic section of the format doc; group 3 owns the new runner project, shared runner contracts and runner README. Groups 8 and 9 touch only their respective backend/browser helpers, tests and docs. Group 10 alone switches the actual sample and changes sample-derived schema/metadata assertions after both compatibility groups. Shared runner contracts land in group 3; later groups must report a necessary contract amendment to the parent instead of independently editing another concurrent group's files.

Shared rules:
- Read AGENTS.md, proposal.md, design.md and all four delta specs. Apply only after a separate user request; no implementation is authorised by this proposal. During delegated apply, do not edit openspec/ and commit `add-scenario-tests: group <n>`.
- No new NuGet/npm package or version change. A new project/framework reference to already-installed code is allowed as D5, not a new package. No schemaVersion bump, new app/UI/infra keyword, raw application SQL, application migration/snapshot change, or Phase 5.3 CI/app-kit work.
- Exact backend gate B, from repository root: `export PATH=$HOME/.dotnet:$PATH && : "${KARU_TEST_POSTGRES:?Set KARU_TEST_POSTGRES to the dev PostgreSQL connection string}" && dotnet build Karu.slnx && dotnet test Karu.slnx`. Start `podman start karu-postgres` first as documented in src/Karu.Runtime/README.md; set KARU_TEST_POSTGRES to its dev connection string without printing credentials. Every group leaves B green in addition to its focused tests. PostgreSQL tests run when the variable is set and are reported skipped otherwise; a completed apply gate requires provider coverage to execute. Inspect the full summary and reject new or provider-disabled skips; only the two exact pinned baseline exceptions in design D11 are permitted (decided during apply).
- Exact frontend gate F, from root: `(cd web && npm ci && npm run build && npx playwright test)`. Groups 9 and 10 run F; parent runs B after each merged wave and F after waves 7–9. Only one shared PostgreSQL-mutating backend suite and one fixed-port Playwright suite run at once. Coordinate gates even when independent edits run concurrently.
- Give builds/tests 600 s; on this host use tracked background jobs with logs/exit codes for long commands because foreground calls may be killed earlier. Do not infer pass from an unfinished log.
- Sample/model/migrations stay unchanged until group 10. Earlier groups use their own fixtures/temporary copies, explicitly build fixture extension projects in test setup, and verify the runner never builds them. Never use Karu.Extensions.Testing fakes as production step engines or modify that library's dependency graph.
- Existing files below were located. Paths explicitly marked new are proposed additions. If another affected file is found, report its exact dependency before extending ownership. Keep each group within one Sonnet session (150 turns); stop and request a split rather than expanding scope or leaving an untested half-feature. Each group lands its own tests/docs; group 11 is verification only.

## 1. Scenario schema, loader and authoring grammar

Dependencies: none.

Files:
- New schemas/scenarios.schema.json.
- src/Karu.Model/ModelLoader.cs and src/Karu.Model/Schema/SchemaCheck.cs.
- New src/Karu.Model/Scenarios/ScenarioDocument.cs and ScenarioParser.cs (positioned immutable document/step/assertion representation; no execution).
- tests/Karu.Model.Tests/SchemaKeywordTests.cs; existing SchemaDefinitionsTests.cs only if the new schema requires a resource assertion update, with no guard weakening.
- New tests/Karu.Model.Tests/ScenarioSchemaTests.cs, ScenarioLoadingTests.cs and owned fixtures under fixtures/scenario-schema-*/ and fixtures/scenario-layout-*/.
- New docs/design/scenario-test-format.md: D2/D3 grammar, examples, shared schema association and structural diagnostics. Semantic name section belongs to group 2.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests --filter 'FullyQualifiedName~ScenarioSchema|FullyQualifiedName~ScenarioLoading|FullyQualifiedName~SchemaKeyword|FullyQualifiedName~SchemaDefinitions|FullyQualifiedName~ModelLoader|FullyQualifiedName~YamlTree'`, then B.

- [x] 1.1 Add the draft-07 subset schema for required name/given/when/expect, optional timezone-bearing now, single/list steps and D3's exact six action shapes. Verify positive examples, single/list equivalence and all forbidden/ambiguous/unknown-key forms in ScenarioSchemaTests, including enum [true] instead of const, identity alternatives, missing record/step/state, empty when and results/live/deleted forms.
- [x] 1.2 Register and embed the ninth schema and recognise only the owning feature's exact scenario filename on LoadedFeature. Verify no-file compatibility, misnamed/unlisted warnings, no new stray warning for valid files, source order and line/column preservation, and exactly one schemaVersion error before scenario I/O. Run the schema subset and embedded byte-equality checks with the updated nine-file inventory.
- [x] 1.3 Parse immutable scenario cases/steps/assertions while retaining source nodes and original YAML scalar types. Verify YAML 1.2 on/yes text, decimal/date strings, nested maps/lists, unsafe YAML/duplicate keys and malformed document diagnostics; no migration snapshot/application/UI/infra object includes scenario content.
- [x] 1.4 Document only the supported grammar with the distributed schema mapping (no root VS Code kit/spike edits). Verify every example through the schema tests, including empty given, empty suites and optional comments; keep main application/UI/infra schemas byte-identical and B green.

## 2. Validation of every contextual name

Dependencies: after group 1. Runs beside group 3 with disjoint ownership.

Files:
- New src/Karu.Model/Rules/ScenarioRules.cs and src/Karu.Model/Scenarios/ScenarioNames.cs (or equivalently scoped semantic resolver).
- src/Karu.Model/Rules/ModelRules.cs, src/Karu.Model/Diagnostics/Codes.cs.
- New tests/Karu.Model.Tests/ScenarioNameTests.cs, ScenarioDiagnosticTests.cs and fixtures/scenario-name-*/.
- New tests/Karu.Cli.Tests/ScenarioValidateTests.cs (existing validate command only).
- docs/design/scenario-test-format.md: semantic validation/KARU328 section only.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests --filter 'FullyQualifiedName~ScenarioName|FullyQualifiedName~ScenarioDiagnostic|FullyQualifiedName~ReferenceAndQuery|FullyQualifiedName~PilotModel' && dotnet test tests/Karu.Cli.Tests --filter FullyQualifiedName~ScenarioValidate`, then B.

- [x] 2.1 Resolve every entity, command/input, field/value part, child collection, expected field path, rule contract, approval step/state, user and role against its actual operation context, with ADR-0015 qualification. Verify each misspelling/wrong kind/unqualified cross-feature name yields KARU328 at the exact node with the D4 hint/ordered candidates, without recursive metamodel construction or application dependency edges.
- [x] 2.2 Refuse platform given rows, standalone children, explicit kind commands used as custom steps, System role impersonation, duplicate case names, invalid now, conflicting refusal flags and malformed semantic projections. Verify applicable rule contracts and reserved notAvailable/referenced selectors, user/role recipients, synthetic-recipient roles used by steps, built-in step states and no cascading diagnostics from invalid declarations.
- [x] 2.3 Keep runtime values separate from name validation: permit missing required action input/fields for negative cases and references created by earlier steps, but validate fixture storage literal types/enums and all referenced field names. Verify `karu validate` reports a typo with exit 1 and no DB/configuration resolution/step execution; valid existing models remain unchanged. Document exact KARU328 examples and run B.

## 3. Runner foundation: composition, migrated database, clock and identities

Dependencies: after group 1. Runs beside group 2; tests call independently built preparation/context APIs, not the unfinished CLI. The complete ScenarioRunner orchestration lands in group 6.

Files:
- New src/Karu.Scenarios/Karu.Scenarios.csproj, ScenarioPreparation.cs, ScenarioContext.cs, ScenarioResult.cs, ScenarioLocation.cs, FixedScenarioTimeProvider.cs, ScenarioIdentity.cs, ScenarioConnectors.cs and README.md.
- Karu.slnx and src/Karu.Cli/Karu.Cli.csproj (project reference only; no command dispatch yet).
- New tests/Karu.Cli.Tests/ScenarioContextTests.cs, ScenarioClockTests.cs, ScenarioIdentityTests.cs, ScenarioConnectorTests.cs and helper ScenarioFixture.cs with owned fixtures/scenarios/context/ and fixtures/scenarios/connectors/.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~ScenarioContext|FullyQualifiedName~ScenarioClock|FullyQualifiedName~ScenarioIdentity|FullyQualifiedName~ScenarioConnector'`, then B.

- [x] 3.1 Establish the package-free project and shared preparation/context/result contracts. Reuse ModelLoader, MetamodelBuilder and ExtensionLoader with full matching, not ExtensionTestHost's partial matching. Verify missing/unusable/stale output retains existing diagnostics, no child build process is launched and each per-case invoker/gateway is disposed. Document the reuse boundary and project/framework references; build the whole solution.
- [x] 3.2 Create private file-backed SQLite contexts explicitly, apply committed migrations, check snapshot/status, initialise platform migrations/registries/channels and check SQL columns. Verify normal migrations, missing/unreviewed/broken scripts, snapshot mismatch, SQLite-only refusal, KARU_DATASOURCE/KARU_DATABASE/PostgreSQL env isolation, multi-connection visibility and unchanged deployment sentinel/database files. Verify disposal/cleanup after preparation failure and successful context use, including WAL/SHM.
- [x] 3.3 Thread one FixedScenarioTimeProvider through all engine/user/context construction, defaulting to 2026-01-01T00:00:00Z and normalising explicit offsets. Verify business timestamp/default/override/millisecond behaviour without sleeping or advancing time; no scheduler/escalation/delivery worker/OIDC provider starts even if model declarations contain them.
- [x] 3.4 Provision all dev users and per-case synthetic used-role users via PlatformUserStore.SignIn, then PlatformUserDirectory and explicit Caller.Subject. Verify stored roles, subject namespaces, deterministic identity order, no System/unrestricted actor, both named/synthetic eligible recipients and no cross-case users. Document the all/atLeast population consequence.
- [x] 3.5 Compose Development configuration, SettingResolver, SecretRedactor, PortGateway and InProcessInvoker directly without RuntimeHost or deployment datasource selection. Verify fake-port success without external services, secret/config precedence, safe KARU709 names, constructor/connector failure cleanup and no secret values in diagnostics. Document fake-binding responsibility and database-vs-external/global-state isolation limits. Run B.

## 4. Direct fixture rows and shared unique-value selectors

Dependencies: after groups 2 and 3.

Files:
- New src/Karu.Scenarios/ScenarioSeeder.cs, ScenarioRecordResolver.cs and ScenarioValues.cs.
- New tests/Karu.Cli.Tests/ScenarioSeedTests.cs, ScenarioReferenceTests.cs and owned fixtures/scenarios/seed/ and fixtures/scenarios/references/ (extensions built explicitly by tests where necessary).
- src/Karu.Scenarios/README.md: direct setup/reference semantics and failure examples.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~ScenarioSeed|FullyQualifiedName~ScenarioReference|FullyQualifiedName~ScenarioIdentity'`, then B.

- [x] 4.1 Implement direct root/child insertion in one setup transaction through provider writes/value conversion and Dapper, with compiler-backed reads. Verify complete stored rows, defaults, explicit state/stored computed fixtures, omitted nullable computed fields, nested value flattening and child owner links, with zero rules/calculations/handlers/events/approvals/notifications/audit from given. Do not call normal save services to seed.
- [x] 4.2 Implement dependency-ordered forward/cross-feature/self-reference setup, deferred nullable references where needed, and clear refusal of unsatisfiable required cycles, duplicates/type/required storage/constraint errors. Verify all setup rolls back, foreign keys stay enabled and source-node errors identify the offending fixture/reference rather than an unrelated scenario line.
- [x] 4.3 Share live-only unique-value resolution across seed/steps/assertions: search all type-compatible stored unique fields, de-duplicate the same row reached through two fields, and fail missing/multiple matches or absent unique keys without generated-id fallback. Verify Customer number/email ambiguity, numeric unique keys, soft-deleted reuse, row-order independence and no first-row/latest-run shortcuts. Document the chosen ambiguity contract and run B.

## 5. Normal engine steps, permissions and refusal provenance

Dependencies: after group 4.

Files:
- New src/Karu.Scenarios/ScenarioSteps.cs, ScenarioRuleObserver.cs and ScenarioOutcomes.cs.
- New tests/Karu.Cli.Tests/ScenarioStepTests.cs, ScenarioAuthorizationTests.cs, ScenarioRuleProvenanceTests.cs, ScenarioApprovalStepTests.cs and group-owned fixtures/scenarios/steps/ including prebuilt fixture extensions.
- src/Karu.Scenarios/README.md: action dispatch/authorization and expected-refusal classification.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~ScenarioStep|FullyQualifiedName~ScenarioAuthorization|FullyQualifiedName~ScenarioRuleProvenance|FullyQualifiedName~ScenarioApprovalStep'`, then B.

- [x] 5.1 Dispatch custom commands/CRUD through RecordService and CommandService with explicit callers and reference ids, applying Access.Allows before storage just as ApiEndpoints does. Verify allowed/forbidden CRUD/custom/explicit-kind behaviour, System-only command denial even in no-role mode, row-filter-hidden records, normal validation and no leaked seeder privilege. Re-run direct engine side-effect checks for calculated fields/handlers/events/subscribers/audit.
- [x] 5.2 Resolve approval target/request/step plus actor assignment without bypassing ApprovalDecisionService authorization. Invoke Decide with Approved/Rejected and empty-string default comment. Verify two sequential steps, any/all eligibility with provisioned actors, comments, non-owner/missing/ambiguous target errors, cancellation and completion transaction rollback with notifications/audit unchanged. Use a temporary two-step fixture, not the real sample yet.
- [x] 5.3 Add a forwarding per-step IExtensionInvoker observer that preserves named failed-rule provenance without modifying FieldError/API/SDK. Verify it forwards exactly once, resets per step, distinguishes two same-message rules and a passing rule, observes nested completion/subscriber outcomes and never swallows an extension failure. Correlate actual refusal errors before satisfying a named-rule assertion.
- [x] 5.4 Normalise success/business rejection/forbidden/unexpected failure. Verify invalid fields/rules and reserved notAvailable/referenced codes, while missing selectors/notFound/modelChanged/connector/extension/infrastructure exceptions stay failures. Document normal transaction boundaries; verify a failed later action does not undo earlier committed actions. Run B.

## 6. Partial expectations, runner orchestration and reporting

Dependencies: after group 5.

Files:
- New src/Karu.Scenarios/ScenarioExpectations.cs, ScenarioApprovalExpectations.cs, ScenarioNotificationExpectations.cs, ScenarioReporter.cs and ScenarioRunner.cs.
- New tests/Karu.Cli.Tests/ScenarioExpectationTests.cs, ScenarioPlatformExpectationTests.cs, ScenarioExecutionTests.cs, ScenarioReportingTests.cs and owned fixtures/scenarios/expectations/ and fixtures/scenarios/execution/.
- src/Karu.Scenarios/README.md: partial matching, projected states, refusal sequencing and output.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~ScenarioExpectation|FullyQualifiedName~ScenarioPlatformExpectation|FullyQualifiedName~ScenarioExecution|FullyQualifiedName~ScenarioReporting'`, then B.

- [x] 6.1 Implement exact-one live partial matching with unfiltered platform observation, typed comparisons, unique-value references and nested value/owned-child matches. Verify omitted fields/unrelated rows ignored, zero/ambiguous matches fail, child owner isolation, empty row-list vacuity rather than absence, duplicates, null/decimal/date/time/string semantics, requested non-stored calculations and soft-deleted exclusion.
- [x] 6.2 Implement Approval business-state projection and Notification recipient/rendered-message matching via compiler-backed platform reads. Verify Requested/Active mapping, Waiting, Approved, Rejected from a cancelled rejected step, Cancelled/Skipped, several any assignments, ambiguous request histories, named/synthetic recipients, exact message and duplicate matches. External Pending delivery must not block or require polling.
- [x] 6.3 Assemble real ScenarioRunner preparation -> new context -> given -> steps -> expect -> disposal using group 3 contracts. Verify only the final step can satisfy expected refusal, earlier failure stops its case, unexpected success fails, errors are partial selectors, row postconditions also run, all independent cases continue and repeated identical cases have fresh data/time/users with no resource leak.
- [x] 6.4 Emit one PASS/FAIL per executed case in declaration order and precise file:line plus expected/actual for setup, action, assertion and cleanup failures. Verify several mismatches are reported, output is stable across runs, all-case counts agree, no false PASS on exceptions, connector details are redacted and no stack traces/SQL/connection strings appear. Document actual tested output and run B.

## 7. karu test command and CLI contract

Dependencies: after group 6.

Files:
- src/Karu.Cli/Program.cs (dispatch, usage and orchestration only).
- New tests/Karu.Cli.Tests/ScenarioCommandTests.cs and fixtures/scenarios/command/.
- README.md: command list, extension build prerequisite, feature selection, SQLite-only/fake-binding caveats and exit codes.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~ScenarioCommand|FullyQualifiedName~ScenarioValidate|FullyQualifiedName~CliTests'`, then B.

- [x] 7.1 Add `test <folder> [feature]`, preserving Program.Run TextWriter injection and existing commands. Verify exact manifest-name selection (`catalogue`/`customers`), unknown feature/argument count/options exit 2, whole-model validation before any selected case, cross-feature dependencies and deterministic stdout/stderr contracts.
- [x] 7.2 Wire only the completed real runner, returning 1 for validation/preparation/case failure and 0 for a passing suite; a valid selection with zero cases reports zero without opening databases/resolving runner-only settings. Verify absent/empty scenario files, mixed passing/failing cases, later-case continuation, failure location/expected/actual, missing output without building it and no jobs/OIDC/network requirement in fake fixtures.
- [x] 7.3 Document developer builds separately from karu test and exercise the documented command against group-owned executable fixtures. Verify validate's exact KARU328 typo/exit behaviour and deliberately corrupted expectation's nonzero result. Run B; do not add actual sample scenario files until group 10.

## 8. Backend sample-consumer compatibility before the sample switch

Dependencies: after group 7. Runs beside group 9. The real sample is still one step; support both one-step and temporary two-step copies without weakening assertions.

Files:
- tests/Karu.Runtime.Tests/TestSupport.cs; new SampleApprovalSupport.cs (explicit Manager then Finance publication helper, separate from single-decision helper).
- tests/Karu.Runtime.Tests/SampleApprovalApiTests.cs, SampleEscalationApiTests.cs, SampleEventApiTests.cs, SampleConditionsApiTests.cs, SampleRowFilterApiTests.cs, SampleAuditApiTests.cs, SampleOidcApiTests.cs, SampleStoredRoleApiTests.cs and SampleUiTests.cs, only sample-derived decision/completion or sign-in assumptions.
- tests/Karu.Cli.Tests/SampleApprovals.cs and sample-copy consumers CliTests.cs, ComputedMigrationTests.cs, MigrateReviewTests.cs and MigrationsAlterTests.cs only where a copied/rewound sample must strip future scenario files or handle definition-only text safely.
- New tests/Karu.Runtime.Tests/ScenarioSampleCompatibilityTests.cs and tests/Karu.Cli.Tests/ScenarioRewindCompatibilityTests.cs using temporary sample copies; no actual sample edits.
- src/Karu.Runtime/README.md: distinguish deciding a step from completing publication in test/API authoring guidance; final real sample instructions belong to group 10.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter 'FullyQualifiedName~ScenarioSampleCompatibility|FullyQualifiedName~SampleApproval|FullyQualifiedName~SampleEscalation|FullyQualifiedName~SampleEvent|FullyQualifiedName~SampleConditions|FullyQualifiedName~SampleRowFilter|FullyQualifiedName~SampleAudit|FullyQualifiedName~SampleOidc|FullyQualifiedName~SampleStoredRole|FullyQualifiedName~SampleUi' && dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~ScenarioRewindCompatibility|FullyQualifiedName~CliTests|FullyQualifiedName~ComputedMigration|FullyQualifiedName~MigrateReview|FullyQualifiedName~MigrationsAlter'`, then B.

- [x] 8.1 Separate existing single-assignment Decide helpers from full sample publication setup. Update affected sample setup calls to provision Finance and perform distinct correctly authorized decisions only when the definition has FinanceReview. Verify current one-step sample remains green and temporary two-step copies stay Draft after Manager, publish after Finance and retain initiating/deciding actors, audit, events and row-filter behaviour on SQLite and PostgreSQL.
- [x] 8.2 Adapt API/identity/escalation expectations so they test the selected definition explicitly, never auto-approve arbitrary steps using one Manager. Verify Finance OIDC persisted roles where OIDC is used, step-local escalation advancing to Finance, rejection at either step, unchanged non-sample fixture tests and no additional user permission bypass.
- [x] 8.3 Prepare migration rewind/copy helpers for FinanceReview and newly present scenario files while preserving exact historical model/DDL goldens. Verify both current and temporary future sample copies rewind without dangling scenario references; keep migration scripts/snapshot byte-identical. Document the helper boundary and run B.

## 9. Browser sample-consumer compatibility before the sample switch

Dependencies: after group 7. Runs beside group 8; only this group runs the browser server in this wave. Keep one-step mock cases valid and the actual sample unchanged.

Files:
- web/e2e/fixtures.ts (keep its single-decision helper; add explicit step-aware sample publication setup if needed), web/e2e/smoke.spec.ts and events.spec.ts where real sample publication is required.
- web/e2e/serve.sh if the existing fake OIDC identities need Finance setup; inspect and extend only the existing fixture identity path.
- New web/e2e/sample-approval-compatibility.spec.ts (two-step metadata/API fixture using correct separate users; no production test route or app-code edit).
- web/README.md: real-runtime setup vs mocked one-step approval fixtures and sample helper semantics.

Test: `(cd web && npm ci && npm run build && npx playwright test e2e/sample-approval-compatibility.spec.ts e2e/smoke.spec.ts e2e/events.spec.ts e2e/my-approvals.spec.ts e2e/record-approvals.spec.ts e2e/approval-dialog.spec.ts e2e/dialog-focus.spec.ts)`, then B and F.

- [x] 9.1 Make real-runtime sample Active-product setup handle one or two declared steps with explicit Manager/Finance sessions and caller restoration, while retaining the single-decision helper for mocked approval UI tests. Verify both viewport projects, present one-step smoke and two-step compatibility fixture; do not globally turn every Manager approval into full publication.
- [x] 9.2 Preserve identifiers, UI requests, cancellation/focus behaviour and view/filter list isolation. Verify the compatibility fixture shows Finance waiting and Draft after Manager, then publication after Finance, and that all mock-only one-step tests keep their original behavioural checks. Document helpers and run F without changing renderer code, dependencies or the actual sample.

## 10. Executable scenarios, approved sample switch and pilot/docs close

Dependencies: after groups 8 and 9. This is the only group that edits the actual sample declarations. Earlier runner groups already own runner tests/docs.

Files:
- samples/backoffice/features/catalogue/catalogue.app.yaml: FinanceReview after ManagerReview, both any, Product read permission for Finance, related comments only; preserve current state machine, Manager escalation, notifications and seven dev users.
- New samples/backoffice/features/catalogue/catalogue.scenarios.yaml and features/customers/customers.scenarios.yaml.
- docs/design/pilot-model/features/orders/orders.scenarios.yaml, docs/design/pilot-model/README.md, docs/design/karu-design-plan.md, docs/design/karu-phase-5-plan.md and docs/adr/0017-testing-model-logic.md (support/build-status/format pointers, no rewrite of unrelated decisions).
- tests/Karu.Model.Tests/PilotModelTests.cs; new tests/Karu.Ui.Tests/SampleScenarioApprovalUiTests.cs for the actual sample's two-step metadata (leave code-built one-step ApprovalUiTests.cs intact); tests/Karu.Cli.Tests/ApprovalUiCommandTests.cs; tests/Karu.Runtime.Tests/SampleUiTests.cs and SampleApprovalApiTests.cs only for final sample-derived expected steps/labels/permissions not already made definition-aware in group 8.
- New tests/Karu.Cli.Tests/SampleScenarioTests.cs and PilotScenarioFormatTests.cs.
- New web/e2e/sample-two-step.spec.ts (real sample, separate session decisions and intermediate state); existing smoke/fixtures helpers from group 9 are consumed rather than broadly rewritten.
- README.md, src/Karu.Runtime/README.md and web/README.md: final actual sample commands/steps, dev provisioning vs scenario pre-provisioning, no jobs in scenario runs and follow-up limitations.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests --filter FullyQualifiedName~PilotModel && dotnet test tests/Karu.Ui.Tests --filter 'FullyQualifiedName~ApprovalUi|FullyQualifiedName~SampleScenarioApprovalUi' && dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~SampleScenario|FullyQualifiedName~PilotScenarioFormat|FullyQualifiedName~ApprovalUiCommand' && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- test samples/backoffice && dotnet run --project src/Karu.Cli -- test samples/backoffice catalogue && dotnet run --project src/Karu.Cli -- test samples/backoffice customers`, then B and F (including sample-two-step.spec.ts).

- [x] 10.1 Switch the sample to ManagerReview -> FinanceReview, grant only Finance Product read, retain System-only completion, current users and Manager P2D escalation. Update all final step-count/labels/permission expectations. Verify normal and escalated Manager decisions leave Draft/Finance pending, Finance approval alone completes, Finance rejection leaves Draft/comment audit, and no migration/snapshot/entity-field changes occurred.
- [x] 10.2 Add valid independent catalogue/customer scenarios for the exact coverage in D10, including rule refusal, transition, System-command forbidden, intermediate/final two-step decisions, Finance rejection, stored notification, cross-feature unique references, nested value/children and fake connector/conditional-field refusal. Verify all suite/feature commands above pass twice on fresh databases with fixed timestamps and one result line per enumerated case. New sample scenario tests assert meaningful case names/coverage, not merely zero exit.
- [x] 10.3 Correct every pilot order example to the settled grammar: complete unique reference dependencies and nested lines, record on every Approval row, submission before rejection, normal delete shape and no seeded Approval/results/live/deleted syntax. Verify schema and contextual names against a projection of the pilot's declarations; do not call full pilot runtime validation or claim its missing extension contracts are built. Keep its original feature/step names and explain positive assertions cannot prove absence.
- [x] 10.4 Add real sample browser proof for both decisions, Finance My approvals/read visibility and intermediate Draft status in both viewports, with unique per-test SKU and no exact-global-list assertions on the shared smoke database. Verify B/F and all existing sample-based OIDC/audit/events/escalation/migration cases, with no new or provider-disabled skips (only design D11's pinned backend exceptions and existing viewport-specific browser skips), fake approvals, weakened expectations or app-code change.
- [x] 10.5 Update ADR-0017 More Information and Phase 5.2/build-step-9 support status, the pilot's stale introduction/support table and actual authoring/run instructions. Verify every documented runnable command on the backoffice sample, explicitly distinguish the design-only full pilot and extension prebuild from runner execution, list excluded assertions/jobs/channels, and re-run B/F. Do not add CI/governance work or archive this change here.

## 11. Integration and acceptance evidence only

Dependencies: after group 10. No implementation/test/doc ownership; if an integration defect is found, return it to its owning group and rerun acceptance.

Files: none planned; record evidence in the apply session, not a new code/log artifact or an unrequested commit.

Test: `export PATH=$HOME/.dotnet:$PATH && : "${KARU_TEST_POSTGRES:?Set KARU_TEST_POSTGRES to the dev PostgreSQL connection string}" && openspec validate add-scenario-tests --strict && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- test samples/backoffice && dotnet run --project src/Karu.Cli -- test samples/backoffice catalogue && dotnet run --project src/Karu.Cli -- test samples/backoffice customers`, then F.

- [x] 11.1 Run the exact backend/integration command and F; inspect complete exit codes/counts and require PostgreSQL coverage to execute with no new or provider-disabled skips, allowing only the two exact pinned backend exceptions in design D11 (decided during apply). Verify repeated scenario suite results, private-database cleanup, no job/escalation/external delivery process, and unchanged deployment DB/model migrations/snapshots/packages. Record the actual commands, totals and named baseline exceptions.
- [x] 11.2 In disposable sample copies only, deliberately change one expected status and separately mistype one command. Verify test exits 1 with the precise scenario file:line and expected/actual, validate exits 1 with KARU328 at the typo, then remove the copies. Re-run the clean sample suite and confirm source sample bytes unchanged.
- [x] 11.3 Review the branch against all four delta specs, inspect git diff for forbidden keyword/package/migration changes, and verify every tracked implementation task and test has evidence. Finish with `openspec validate add-scenario-tests --strict`; report any remaining failures honestly rather than marking this integration group complete.

## Workflow follow-up

- The artifacts are planning only. Implementation needs a separate apply request and a clean committed planning tree under the normal delegated workflow.
- Archive/sync specs, squash history, commit, push and PR creation occur only when separately requested; none is an implementation checkbox here.
