# Tasks

## Dependency overview and execution rules

The requested six themes are split into 16 session-sized groups: platform migrations/registry (1, 4), schema/metamodel (2, 3, 6, 7), engine (8–11), system permission/cancel (5, 12), decision API (13, 14), sample (15); group 16 is integration only.

Dependencies: 1 and 2 are independent; 3 after 2; 4 after 1 and 3; 5 after 3; 6 after 3; 7 after 6; 8 after 4 and 5; 9 after 8 and 6; 10 after 9; 11 after 10; 12 after 11; 13 after 12; 14 after 13; 15 after 7 and 14; 16 after 15.

Safe waves (shared-file ownership is disjoint within each wave):
- Wave A: group 1 and group 2.
- Wave B: group 3.
- Wave C: group 4, group 5 and group 6.
- Wave D: group 7 and group 8.
- Wave E: group 9.
- Wave F: group 10.
- Wave G: group 11.
- Wave H: group 12.
- Wave I: group 13.
- Wave J: group 14.
- Wave K: group 15.
- Wave L: group 16.

Shared rules: read proposal/design/specs and AGENTS.md before implementation; no implementation edits under openspec/. New names below are proposed additions, not claims of existing symbols. Use existing packages only. Keep application metamodel independent of UI/identity/infrastructure. Keep sample YAML and application snapshots unchanged through group 14. Every group lands its own tests/docs; do not defer them to group 16. If delegated commits are requested use `add-approvals-engine: group <n>`. Parent runs `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test Karu.slnx` after every merged wave. PostgreSQL integration tests run when KARU_TEST_POSTGRES holds a connection string and otherwise report explicit skips; server-free SQL/shape tests always run. Final acceptance requires real PostgreSQL execution with no skipped approval/platform integration cases. Preserve existing fixture models and ordinary behavior unless a task explicitly owns a consumer adjustment.

## 1. Platform SQL, migration runner and provider/query foundations

Dependencies: none. Files: new `src/Karu.Data/Platform/PlatformMigrationRunner.cs`, platform migration/query/provider contracts in that directory; `src/Karu.Data/Dialect/Contracts.cs`; `src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs`; new provider platform SQL/resource implementations and `migrations/sqlite/0001_approvals.sql` under `src/Karu.Data.Sqlite`, corresponding PostgreSQL files under `src/Karu.Data.PostgreSql`; their existing provider classes and csproj resource entries; new `PlatformMigrationTests.cs` / `PlatformSqlTests.cs` in each dialect test project; existing provider test doubles affected by contract extension; `docs/design/platform-tables.md` storage description. No runtime wiring or sample edits.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj && dotnet test tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj && dotnet test tests/Karu.Data.Tests/Karu.Data.Tests.csproj && dotnet build Karu.slnx`

- [ ] 1.1 Add pure versioned SQL for the six specified tables plus scoped audit, trigger_field/trigger_state request snapshots, approver_kind/approver_role step snapshots, status/foreign-key/partial unique constraints and lookup indexes; verify new PlatformMigrationTests enforce duplicate pending runs, duplicate step/assignment, invalid status/rule/source snapshot, foreign-key failure, no deleted_at and 64-bit/time precision on both dialects.
- [ ] 1.2 Implement embedded script loading, separate checksummed journal and one locked initialization transaction with an optional registry callback, handling altered/future versions and rollback; verify fresh/repeated/concurrent initialization, failed script and callback rollback in PlatformMigrationTests, with provider-gated PostgreSQL execution.
- [ ] 1.3 Add neutral fixed-platform query descriptions and parameterized SqlKata compilation for identity/registry operations, provider writes/generated IDs/locking seams and all impacted provider/test-double implementations; verify always-on PlatformSqlTests, a clean whole-solution build, and document the scoped audit/snapshot additions without changing model-migration behavior.

## 2. Application schema and immutable metamodel shape

Dependencies: none. Files: `schemas/app.schema.json`; new approval types under `src/Karu.Metamodel`; `AppModel.cs`, `FeatureDef.cs`, `EntityDef.cs`, `ContractDef.cs`, `CommandDef.cs`; `src/Karu.Model/MetamodelBuilder.cs`; minimal exhaustive kind-switch compatibility arm in `src/Karu.Extensions/SchemaMap.cs` (group 6 replaces it); new `tests/Karu.Metamodel.Tests/ApprovalMetamodelTests.cs`, `tests/Karu.Model.Tests/ApprovalSchemaTests.cs` and local fixture folders; existing contract schema assertions only where allowed-kind lists change. No semantic-rule implementations yet, no sample changes.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests/Karu.Metamodel.Tests.csproj && dotnet test tests/Karu.Model.Tests/Karu.Model.Tests.csproj && dotnet build Karu.slnx`

- [ ] 2.1 Define resolved approval/step/rule/source/completion binding types with immutable ordered collections, trigger field, registry rename hints and a distinct System-only permission representation; verify ApprovalMetamodelTests preserve order, defensive copies and layer boundaries with source-compatible optional additions.
- [ ] 2.2 Extend the editor/runtime schema for approvals, role|resolver sources, any|all|positive-atLeast rules, conditions, command/$comment bindings, registry hints and approverResolver declarations; verify ApprovalSchemaTests accept valid shapes and reject empty steps, malformed sources/rules/bindings, escalation/delegation/reassignment and extra keys using the existing permitted schema-keyword subset.
- [ ] 2.3 Add builder support for the new immutable graph, the metamodel kind and a temporary explicit unsupported runtime-kind arm where necessary to keep consumers compiling until group 6; verify code-built graph assertions and schema-level fixtures now, with end-to-end semantically validated approval YAML assertions in group 3 after System validation exists. Verify whole-solution build without adding SDK references to the metamodel or making the shared sample depend on new behavior.

## 3. Approval, permission-token and rename semantic validation

Dependencies: after group 2. Files: new `src/Karu.Model/Rules/ApprovalRules.cs` and registry-hint validation; `ContractRules.cs`, `AccessRules.cs`, `RenameRules.cs`, relevant rule registration in `ModelLoader.cs`/`MetamodelBuilder.cs`, `Diagnostics/Codes.cs`; new `tests/Karu.Model.Tests/ApprovalRuleTests.cs`, registry-hint tests and fixture folders; existing `AccessRuleTests.cs`, `ContractRuleTests.cs`, `ContractSchemaTests.cs`, entity-rename rejection fixture/assertions actually affected; `schemas/app.schema.json` only for shape corrections. No extension loading/runtime authorization edits.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests/Karu.Model.Tests.csproj && dotnet test tests/Karu.Metamodel.Tests/Karu.Metamodel.Tests.csproj && dotnet build Karu.slnx`

- [ ] 3.1 Validate unique approval element/step names, own-feature entity with exactly one state machine, known trigger state, declared ordinary role or matching resolver input/kind, and System-only same-entity custom completion targets; verify ApprovalRuleTests include positioned multi-error and did-you-mean cases, cross-kind collisions and ambiguous state machines.
- [ ] 3.2 Validate completion required-input coverage and string-only $comment bindings, resolver declarations/usage and the exact sole [System] token exception while rejecting System app/dev roles, CRUD/mixed permissions; verify focused valid/invalid rule tests and retain standard-command permission errors.
- [ ] 3.3 Validate/qualify registry-only renamedFrom hints without changing field hints or business storage names; preserve the old entity-rename scenario as a migration-refusal case and verify hints alone do not alter snapshots. Inspect existing unknown-key fixtures and replace any newly legal placeholder with a still-unsupported key; run the group gate and document diagnostic allocation in the model tests/fixture expectations.

## 4. Startup registries and first-sign-in users

Dependencies: after groups 1 and 3. Files: new `src/Karu.Data/Platform/PlatformUserStore.cs`, `PlatformRegistrySynchronizer.cs`, neutral directory DTO/interface; platform operation additions/provider SQL as needed; `src/Karu.Runtime/RuntimeHost.cs`, `SessionEndpoints.cs`, new `DevApproverDirectory.cs`; new `tests/Karu.Runtime.Tests/PlatformStartupTests.cs`, `ApprovalIdentityTests.cs`, `RegistrySyncTests.cs`; `SessionApiTests.cs` only for preserved JSON/provisioning assertions; `src/Karu.Runtime/README.md`. No Access/AccessGate or command pipeline edits (owned by groups 5/8).

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj && dotnet test tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj && dotnet test tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj`

- [ ] 4.1 Wire platform initialization only after the existing application-migration and environment gates; synchronize entity/definition registries in the initialization callback with insert/preserve/rename/collision/rebinding rules. Verify RegistrySyncTests and PlatformStartupTests for repeated and concurrent startup, historical links, retained hints, removed definitions and exit-3 rollback; do not assume entity hints rename application tables.
- [ ] 4.2 Persist dev:<exact-name> user before issuing a sign-in cookie, preserve first_seen/ID, refresh last_seen and keep display/email and session JSON as designed; verify ApprovalIdentityTests cover concurrent sign-in, failed upsert/no cookie, anonymous GET/dev-user enumeration/no provisioning and current-role enumeration excluding unsigned-in users. Document that pre-upgrade cookies require POST session again, never implicit provisioning by approval GET.
- [ ] 4.3 Supply the runtime identity-directory adapter through neutral data interfaces, never the application model; verify no-role/no-identity startup and existing session/runtime suites, and document platform automatic migrations versus still-manual application migrations and the dev-user provisioning boundary.

## 5. Platform-only System authorization

Dependencies: after group 3. Files: `src/Karu.Metamodel/Access.cs`; `src/Karu.Runtime/AccessGate.cs`, command authorization in `ApiEndpoints.cs`; `src/Karu.Data/Commands/RecordActions.cs` and `src/Karu.Ui` only if existing shared Access calls need correction; `src/Karu.Cli` preview caller path only if required to preserve System exclusion; new `tests/Karu.Runtime.Tests/SystemCommandApiTests.cs`, new System access tests in metamodel/data/UI suites. Do not edit RuntimeHost/SessionEndpoints in this wave.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Metamodel.Tests/Karu.Metamodel.Tests.csproj && dotnet test tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj && dotnet test tests/Karu.Ui.Tests/Karu.Ui.Tests.csproj && dotnet test tests/Karu.Cli.Tests/Karu.Cli.Tests.csproj`

- [ ] 5.1 Deny external callers System commands before every unrestricted/no-role bypass, preserving real authenticated initiating identity even when ordinary checks are off; verify direct-call tests for Admin, unrestricted, no-role mode and spoofed System names/roles/headers, including no write or extension invocation.
- [ ] 5.2 Exclude System-only commands from metadata and _actions via the shared access decision, including CLI previews without --user; verify fresh System-specific tests rather than changing the sample yet, and preserve ordinary CRUD/command behavior with the group gate. Document the privilege boundary in code/API comments; internal trusted execution wiring is group 8.

## 6. Resolver SDK, JSON invoker and implementation matching

Dependencies: after group 3. Files: `src/Karu.Extensions.Sdk/Contracts.cs`, `Schemas.cs`, `Invocation.cs`; `src/Karu.Extensions/{SchemaMap,BoundContract,InProcessInvoker}.cs`; `src/Karu.Model/Extensions/ExtensionLoader.cs`; other existing contract kind-switch sites located before editing; new `tests/Karu.Extensions.Tests/ApproverResolverTests.cs`, resolver wire/matching fixtures and source-location assertions; `src/Karu.Extensions.Sdk/README.md`. No generator/testing helper edits (group 7), RuntimeHost edits (group 4), or Model Rules edits (group 3).

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Tests/Karu.Extensions.Tests.csproj && dotnet test tests/Karu.Model.Tests/Karu.Model.Tests.csproj && dotnet build Karu.slnx`

- [ ] 6.1 Add the untyped resolver base/interface and SDK kind, implement the exclusive approvers-string-array JSON result and invocation through the existing channel, replacing group 2's unsupported mapping arm; verify resolver/exception/blank-subject/malformed-variant and exact round-trip tests without new SDK dependencies.
- [ ] 6.2 Match resolver implementations and report missing/wrong-kind/duplicate diagnostics, Resolve portable-PDB location and correct unused tracking; verify resolver-specific matching fixtures, load/startup-compatible diagnostics and SDK docs. Do not silently treat unknown subjects as provisioning; persistence eligibility belongs to engine activation.

## 7. Typed resolver generator and extension test helper

Dependencies: after group 6. Files: `src/Karu.Extensions.Generator/{Projection,Resolution,ModelGenerator,Emission}.cs`, new `ResolverEmission.cs`; `src/Karu.Extensions.Testing/ExtensionTestHost.cs`; new `tests/Karu.Extensions.Generator.Tests/ResolverGenerationTests.cs`, resolver consumer fixture; existing `ConsumerBuildTests.cs`, `AnalyzerPackageTests.cs`, all-kinds consumer fixture; new resolver tests in `tests/Karu.Extensions.Testing.Tests`; generator/SDK authoring README sections. No data/runtime or shared sample changes.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Extensions.Generator.Tests/Karu.Extensions.Generator.Tests.csproj -p:UseSharedCompilation=false && dotnet test tests/Karu.Extensions.Testing.Tests/Karu.Extensions.Testing.Tests.csproj && dotnet build Karu.slnx`

- [ ] 7.1 Emit a typed resolver base over existing generated entity views and inherited binding; verify ResolverGenerationTests cover typed/untyped parity, invalid input references, collisions and an isolated field-rename compile failure/restored success without editing tracked YAML.
- [ ] 7.2 Add the Resolve test helper and extend cold packaged/project consumers to all five kinds; verify no generator load/crash diagnostics with UseSharedCompilation=false, preserve old sample rename safety, and document typed resolver authoring with the group gate.

## 8. Shared transaction, writer gate and trusted execution scope

Dependencies: after groups 4 and 5. Files: `src/Karu.Data/Dialect/Contracts.cs`, provider transaction/lock implementations; `src/Karu.Data/Records/{SaveScope,SavePipeline,RecordService}.cs`, `src/Karu.Data/Commands/CommandService.cs`, `src/Karu.Data/Events/EventDispatcher.cs`; `src/Karu.Runtime/RuntimeHost.cs` service construction; new `ApprovalTransactionTests.cs` in both dialect test projects; new neutral scope contracts under Data/Approvals if needed. No generator or extension helper edits.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj && dotnet test tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj && dotnet test tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj`

- [ ] 8.1 Introduce root-owned provider transactions using SQLite immediate and PostgreSQL transaction advisory locking, a 5-second bound and no automatic pipeline retry; enable all runtime write paths, including no-current-definition historical cases, while preserving optional standalone consumers. Verify separate-connection gate/timeout tests, models without collaborators and unchanged existing command/save tests.
- [ ] 8.2 Extend SaveScope with internal trusted platform origin, initiating persisted actor, running commit, approval audit correlation and shared bounded approval-chain state; keep nested subscriber/completion work on the same connection/transaction and preserve event-depth rules. Verify ApprovalTransactionTests show only the root commits and externally supplied Caller.Unrestricted never creates platform authority; document scope ownership in source comments.

## 9. Approval repositories and transactional audit

Dependencies: after groups 8 and 6. Files: new `src/Karu.Data/Approvals/ApprovalRepository.cs`, status/result DTOs, `ApprovalAuditWriter.cs`; neutral platform query/write operations and compiler/provider implementation additions; new `ApprovalRepositoryTests.cs` / `ApprovalAuditTests.cs` in both dialect test projects. No runtime routes or state hooks.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj && dotnet test tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj && dotnet test tests/Karu.Data.Tests/Karu.Data.Tests.csproj`

- [ ] 9.1 Implement parameterized compiled platform reads/writes for requests, step snapshots, assignments and guarded Pending transitions, taking the caller-owned scope; verify repository tests cover partial uniqueness, constraints, ordinal subjects, 64-bit IDs, UTC precision and rollback on both providers, without application EntityDef/soft-delete behavior for platform rows.
- [ ] 9.2 Implement append-only scoped audit actions/targets/actor kinds and failure propagation, with no credential/full-record payloads; verify ApprovalAuditTests exercise rolled-back lifecycle/command entries, actor/commit/comment preservation and injected audit failure. Document repository transaction requirements and audited-data limits in source comments.

## 10. Request activation and sequential progression

Dependencies: after group 9. Files: new `src/Karu.Data/Approvals/ApprovalEngine.cs`, approver resolution/condition adapters and activation/progression helpers; new `ApprovalActivationTests.cs` in both dialect suites and dedicated fixture models as needed. Shared sample unchanged; production SavePipeline hooks not enabled yet.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj && dotnet test tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj`

- [ ] 10.1 Create requests/Waiting snapshots with trigger field/state and starting commit, evaluate typed conditions against in-transaction data, snapshot role/resolver subjects and activate one step only; verify default-state entry core, step order, empty/insufficient users, resolver duplicates/unknown users, conditional skip and ADR-0002 null/case parity with focused activation tests.
- [ ] 10.2 Implement any/all/atLeast counts and first-rejection progression as internal operations with a transaction-sharing completion callback; verify two-step and all-skipped cases, unchanged earlier decisions after failed later activation, terminal pending-assignment cancellation and the approval-chain bound. Test callback failure rollback now, and document activation/eligibility semantics in source comments.

## 11. Atomic decision and completion command execution

Dependencies: after group 10. Files: new `src/Karu.Data/Approvals/ApprovalDecisionService.cs`; engine/progression code from group 10; `SavePipeline.cs`, `SaveScope.cs` and event dispatcher audit correlation; new `ApprovalDecisionTests.cs`, `ApprovalConcurrencyTests.cs`, `ApprovalRollbackTests.cs` in both dialect suites, dedicated rule/handler/subscriber test fixtures. No HTTP mapping yet.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj && dotnet test tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj && dotnet test tests/Karu.Extensions.Tests/Karu.Extensions.Tests.csproj`

- [ ] 11.1 Recheck owned eligible assignment, target readability/liveness/state and model commit inside the writer gate, then decide/progress and invoke the real completion pipeline as trusted platform with $comment input; verify role-revocation, missing user, modelChanged, any/all/atLeast, exact rejection comment, automatic empty comment and settled-decision conflict cases in ApprovalDecisionTests.
- [ ] 11.2 Append completion and nested-write audit entries with the initiating approver and System origin; verify failing input, availability, calculation, rule, handler, subscriber, storage and audit all roll back the attempted assignment/step/request/business/audit work, preserve earlier committed decisions and permit retry. Verify ordinary rule/subscriber/extension errors retain their existing shapes via ApprovalRollbackTests.
- [ ] 11.3 Exercise two real connections deciding a final any step, duplicate same-assignment submissions and serialized nested writes on both providers; verify exactly one terminal command/audit/subscriber effect and 409-equivalent service conflict for the loser in ApprovalConcurrencyTests. Document the coarse-lock throughput trade-off in source comments.

## 12. State-entry and cancellation integration across every save path

Dependencies: after group 11. Files: `src/Karu.Data/Records/{SavePipeline,SaveScope,RecordService}.cs`, approval engine cancellation/hook collaborator; `src/Karu.Data/Commands/CommandService.cs` only if wrapper integration needs it; `src/Karu.Runtime/RuntimeHost.cs` registration; new `ApprovalStateHookTests.cs` / `ApprovalCancellationTests.cs` in both dialect suites, new runtime fixture tests; runtime failure mapping support needed by root record/command routes; `src/Karu.Runtime/README.md` cancellation/upgrade notes.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj && dotnet test tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj && dotnet test tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj`

- [ ] 12.1 Hook create/default-state entry and actual transition entry after successful writes but before emits, including nested subscriber writes; verify one request per definition, no ordinary-update retrigger, atomic failed activation and all-skipped completion rollback through public RecordService/CommandService paths, with no sample switch.
- [ ] 12.2 Cancel Pending runs on trigger exit/soft delete using stored trigger snapshots and registry identity even if current definitions disappeared or changed; verify retained decided history, no terminal command on cancel, completion not self-cancelled, multiple definitions, rollback of a failed exit/delete, and a fresh run on real re-entry.
- [ ] 12.3 Verify decision-versus-exit/delete races through separate connections and the shared writer gate, map hook failure/timeout/storage errors consistently after rollback, and document old-commit cancellation and no automatic backfill/resubmit behavior. The full group gate must preserve existing non-approval fixture behavior.

## 13. My pending approvals API

Dependencies: after group 12. Files: new `src/Karu.Runtime/ApprovalEndpoints.cs` list route and neutral query service; `RuntimeHost.cs` mapping; platform pending-query compilation additions; new `tests/Karu.Runtime.Tests/ApprovalPendingApiTests.cs`, `PostgresApprovalPendingApiTests.cs` and independent approval API fixture; API README section. Decision route remains unmapped until group 14.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj && dotnet test tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj && dotnet test tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj`

- [ ] 13.1 Add authenticated persisted-identity GET /api/approvals/pending with exact item/envelope keys, requestedAt/assignmentId order and page 1/size 25/max 100; verify ApprovalPendingApiTests include live/read/current-role eligibility using step source snapshots even after definition removal, signed-in-only snapshots, cross-user privacy, modelChanged items still listed, pagination totals and deterministic timestamp ties.
- [ ] 13.2 Reject anonymous access even in no-role mode and malformed/unknown paging parameters with the pinned messages; verify SQLite/PostgreSQL API parity and no platform-only command/action exposure. Document the API shape and API-only user workflow, without adding renderer code.

## 14. Decision API and external error contract

Dependencies: after group 13. Files: `src/Karu.Runtime/ApprovalEndpoints.cs`, shared error mapping and RuntimeHost service mapping if necessary; new `tests/Karu.Runtime.Tests/ApprovalDecisionApiTests.cs`, `PostgresApprovalDecisionApiTests.cs`, isolated API extension fixtures; runtime API README. Existing generic `ApiEndpoints.cs` only for shared hook-failure mapping parity if not complete in group 12.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj && dotnet test tests/Karu.Data.Sqlite.Tests/Karu.Data.Sqlite.Tests.csproj && dotnet test tests/Karu.Data.PostgreSql.Tests/Karu.Data.PostgreSql.Tests.csproj`

- [ ] 14.1 Map POST /api/approvals/{assignmentId}/decision with exact decision/comment schema, preserved comment/default/bounds and successful request-status response after commit; verify all pinned validation/status/message cases, malformed/unknown JSON, missing field, invalid ID, unauthorized probing, role loss, unreadable target, settled decision and modelChanged behavior.
- [ ] 14.2 Verify end-to-end successful and failed onApproved/onRejected with rules/handlers/subscribers/audit injection on both providers, checking exact assignment/request/business/audit rows after each response; exercise direct System-command denial, concurrency loser and 503 lock contention through HTTP. Document error precedence and safe logging; no SQL, secrets or extension exception detail in API errors.

## 15. Approval-gated sample and affected consumer alignment

Dependencies: after groups 7 and 14. Files: `samples/backoffice/features/catalogue/catalogue.app.yaml`, optional removal of obsolete PublishProduct action hint in `catalogue.ui.yaml`; new generated-base rejection handler and unit test under sample Catalogue.Extensions projects; sample/runtime usage docs and `docs/design/pilot-model/README.md` Q18 boundary. Existing sample consumers confirmed by discovery: `tests/Karu.Model.Tests/PilotModelTests.cs`; `tests/Karu.Runtime.Tests/{TestSupport,SampleUiTests,SampleMigrationTests,SampleExtensionApiTests,SampleEventApiTests}.cs`; new `SampleApprovalApiTests.cs`; CLI/UI/sample/generator assertions only where affected by sample contract/action count; `web/e2e/{actions,detail,events,extensions,readonly,smoke,views,fixtures}.ts` and `serve.sh` only for API setup or expectations (no renderer source changes). Application migration scripts/snapshot remain unchanged because no business field is added.

Exact gate: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet test samples/backoffice/extensions/Catalogue.Extensions.Tests/Catalogue.Extensions.Tests.csproj && (cd web && npm ci && npm run build && npx playwright test)`

- [ ] 15.1 Add Draft-triggered Manager any ProductApproval, make PublishProduct System-only, and add handler-only System RejectPublication with reason $comment and no business mutation; verify the new handler unit test, sample validation, typed generation and SampleApprovalApiTests prove Draft-before-decision, Active-after-approval, Draft-after-rejection with auditable comment and Admin soft-delete cancellation.
- [ ] 15.2 Update sample-based setup to sign in before create and approve through the API before tests requiring Active; keep generic user-command button semantics on isolated no-approvals fixtures instead of bypassing System. Verify all affected backend metadata/action/contract-count expectations and isolated typed-rename safety; do not rewrite sample DDL/snapshot for platform tables.
- [ ] 15.3 Adjust only browser fixture/setup/expectation code affected by the sample switch, narrowing shared-database assertions to each test's own records; run the complete frontend gate in this single group. Verify no approvals renderer/page/component or new package was introduced, and document first-sign-in prerequisites, API requests, rejection/no-resubmit limitation and stuck-run cancellation.

## 16. Integration-only acceptance gate

Dependencies: after group 15. Files: none expected; collect verification outputs in the session scratch/results directory. If a gap needs code/tests/docs, return it to its owning group rather than adding unowned implementation here.

Exact backend/model gate: `export PATH=$HOME/.dotnet:$PATH && test -n "$KARU_TEST_POSTGRES" && openspec validate add-approvals-engine --strict && dotnet build Karu.slnx && dotnet test Karu.slnx --logger trx --results-directory "$TMPDIR/karu-approvals-results" && dotnet run --project src/Karu.Cli -- validate samples/backoffice`

Exact frontend gate: `cd web && npm ci && npm run build && npx playwright test`

- [ ] 16.1 Run the backend/model gate with a real PostgreSQL connection in KARU_TEST_POSTGRES; inspect TRX programmatically and fail acceptance if any PostgreSQL approval/platform case is skipped or absent. Verify both providers cover creation, multi-step rules/skips, role loss, same-assignment/concurrent final decisions, failed completion/subscriber/audit rollback, pending uniqueness, registry rename/collision and old-commit/removed-definition cancellation. Report actual counts and failures, never infer parity from skipped tests.
- [ ] 16.2 Run the frontend gate once after integration and check `git diff --check`, package manifests and touched paths; verify no renderer implementation/new dependency/unrelated changes and every spec scenario has an owning completed group/test. Review any design divergence with the user before marking complete; do not archive or commit unless separately authorized.
