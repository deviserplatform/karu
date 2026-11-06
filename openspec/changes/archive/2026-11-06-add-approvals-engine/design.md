# Design

## Context

See proposal.md for motivation and the delta specs for behavior. Current implementation anchors:

- `RuntimeHost.Build` checks application migration status before serving; it never applies application migrations. No platform migration sequence, persisted user store or audit writer exists today.
- `CommandService.Run` and `RecordService` own connections and transactions. `SavePipeline` already implements create/update/delete/custom-command cores inside caller-owned `SaveScope`; `EventDispatcher` executes subscribers through that same scope (ADR-0028).
- `Caller.Unrestricted` currently bypasses ordinary permission checks. It must not acquire the new System privilege. `Access`, `RecordActions` and user metadata share authorization decisions.
- `SessionEndpoints` issues a cookie for a configured dev name; `DevIdentity` reads current users/roles from the immutable identity configuration. The current identity schema has only name and roles.
- `schemas/app.schema.json`, `MetamodelBuilder` and the contract kinds do not yet support approvals. The SDK and generator already support calculations, rules, command handlers and event subscribers through one JSON invoker. `renamedFrom` currently applies only to fields.
- The sample has Draft → Active → Discontinued and a directly Manager-runnable `PublishProduct`. Application table/column renaming is not expanded by this change.

## Goals / Non-Goals

Goals: preserve the existing transaction ownership boundary; make all approval-related writes transactional and attributable; keep provider differences behind the data/provider seams; make rollout, concurrency and identity behavior testable before switching the shared sample.

Non-goals: notifications or notification tables, escalation/Quartz, delegation/reassignment, OIDC integration, general CRUD audit, table rename DDL, approval pages, renderer implementation, new packages. No application metamodel reference to identity/UI/infrastructure types. YAML is configuration; iteration, resolution and progression live in platform C# or resolver extensions.

## Decisions

### D1. User-confirmed behavior and conservative boundaries

The planning clarification settled:

1. Creating a Product in default Draft counts as entry and starts its Manager approval. PublishProduct remains Draft → Active and becomes System-only. No PendingApproval state.
2. Only already-signed-in persisted users may be assigned. Snapshot at activation; recheck current role at decision. No eligible users or an unsatisfiable atLeast rolls back activation, including the state-entry write.
3. Add minimal transactional approval/completion audit storage now; do not expand to general CRUD audit.
4. Add registry-only entity and approval-definition renamedFrom hints, preserving registry IDs but not renaming business tables.
5. A different running model commit causes 409 modelChanged on decisions, leaving the request pending; state-exit/soft-delete cancellation still works.

Additional bounded choices: exactly one state machine per approval entity (reject ambiguity rather than invent trigger.field); completion commands are custom commands on the same entity and permission [System]; no standalone Admin cancellation API in this slice. A permitted command leaving the state or Admin soft delete provides cancellation. Rejected sample Draft records do not automatically restart approval on ordinary update; a later supported state re-entry starts a new run. There is no new resubmit mechanism.

Rejected alternatives: pending-state sample, preprovisioning configured users, executing stale definitions under a new commit, full executable snapshots, generalized workflows and entity-table rename support. These would change the agreed scope or semantics.

### D2. Runtime-owned pure SQL migrations

Add versioned embedded scripts under proposed new `src/Karu.Data.Sqlite/migrations/sqlite/` and `src/Karu.Data.PostgreSql/migrations/postgresql/`. Keep SQL as files, embedded by each existing provider project. Introduce small platform-migration/provider SQL contracts in `Karu.Data` and implementations in each dialect project, plus a shared `PlatformMigrationRunner` under proposed `src/Karu.Data/Platform/`.

The provider exposes script resources, journal SQL, lock acquisition and provider-specific inserts/IDs; no provider-name branching spread through the engine. Extend `IDialectProvider` in one group and update every implementation/test double in that same group. No new package, no driver references from shared data, and no compiler-library types escaping its existing abstraction.

Platform data access follows the existing query-compiler/Dapper boundary. Add neutral platform-query operation descriptions and an overload on the platform-owned compiler interface; implement compilation in `src/Karu.Data.SqlKata/SqlKataQueryCompiler.cs`, with parameterized SqlKata queries over fixed allowlisted platform tables/columns. Add dedicated platform write/lock SQL to provider seams, not interpolated SQL in runtime endpoints. DDL remains pure versioned SQL. Do not manufacture application EntityDef instances for platform tables: that would incorrectly add deletedAt and apply business naming rules.

A dedicated `karu_platform_migrations` journal records version/name, checksum and applied UTC time; verify checksums and reject unknown future versions or altered applied scripts. Acquire a database-scoped initialization lock before creating the journal/checking versions. On PostgreSQL use a transaction advisory lock; on SQLite acquire the write reservation before schema inspection. One initialization transaction applies all pending versions with their journal entries and runs a registry-sync callback before committing, retaining the lock throughout. A failure rolls back the whole initialization attempt. Fresh databases still need operator-applied application migrations first.

Startup order: validate model/extensions/environment → select/register provider → existing application migration status gate → initialize platform schema → synchronize registries → register services/map endpoints. Any platform migration/registry failure becomes exit 3 with a safe script/name diagnostic. Do not change CLI application-migrate behavior, model snapshots, or catalogue migration numbering. Do not silently recreate the dev database.

### D3. Storage layout and deliberate audit addition

Use the six tables, columns, foreign keys, status CHECK constraints and unique indexes in platform-tables.md. Keys are generated 64-bit integers. Include pending-request partial uniqueness `(definition_id, record_id) WHERE status = 'Pending'`, unique `(request_id, step_no)` and `(step_id, approver_id)`, an assignment pending/approver lookup index, and request/step foreign-key indexes. No cascade deletion or deleted_at columns. Polymorphic record_id is not a business-table FK.

Store rules canonically in the snapshot column as `any`, `all` or `atLeast N` (positive decimal integer); CHECK validity in SQL as well as the model. Step numbers are one-based declaration order. Create all step snapshots as Waiting when a request starts; assignments are created only as steps activate. Also snapshot `approver_kind` (Role|Resolver) and nullable `approver_role` on each step, with a CHECK requiring a nonempty role only for Role. This preserves current-role eligibility checks and pending-list filtering without consulting a changed or removed definition; resolver subject choices remain frozen in assignments. Active rejection uses step Cancelled because the agreed closed step-status set has no Rejected; the request and deciding assignment carry Rejected. Approved/Skipped steps and already-settled assignments are never overwritten by later cancellation.

Add `karu_approval_audit` in the same versioned feature migrations, with `id`, `request_id` FK, nullable `assignment_id` FK, `action` CHECK, nullable `actor_id` FK→user, `actor_kind` CHECK User|System, nullable `command_name`, nullable `target_entity_type_id` FK, nullable `target_record_id`, nullable `comment`, `request_model_commit`, `execution_model_commit`, `occurred_at`. Paired target columns are both set or both null. Actions: Requested, StepActivated, StepSkipped, Decided, Completed, Cancelled, CommandExecuted, RecordCreated, RecordUpdated, RecordDeleted. Audit rows are append-only by platform code, not publicly writable.

For user decisions actor_id is the deciding user; completion pipeline writes have actor_kind System and retain that user as the initiating actor_id. Subscriber target writes are identified with command/target fields; implicit subscriber creates are RecordCreated. Automatic all-skipped completion retains the triggering user's ID, or a null actor only for trusted platform work that truly has no initiating user. `requested_by` remains a required FK: starting a new approval needs an initiating persisted identity, including nested platform writes; lack of it returns approvalUnavailable. No system pseudo-user is fabricated. Audit contains no arbitrary record JSON or command inputs; comment is included only on the decision and completion records where applicable.

Names and subjects compare ordinal/case-sensitive (SQLite BINARY and PostgreSQL deterministic case-sensitive comparison); dates are UTC with millisecond precision, text on SQLite and timestamptz on PostgreSQL. Reuse provider type handlers and explicit conversions. Tests must cover 64-bit IDs, timestamps, case-distinct names, constraint failure, rollback, exact step thresholds and deterministic paging.

### D4. Registry identity and rename hints

The application metamodel owns only strings/resolved definitions, not persistence IDs. The synchronizer maps qualified names to persistent IDs. Upsert every current entity type, then every approval definition, leaving absent historical rows alone.

At entity or approval-definition level `renamedFrom` accepts an old PascalCase local name or `<Feature>.<Name>`; qualify local names using the current feature. Reject self-reference, duplicate old claims, another current declaration, malformed names and cycles before building. Runtime synchronization follows these rules inside one transaction:

- Current name exists and old name is absent: retained hint is already applied; preserve current ID.
- Old exists and current does not: update old row's qualified_name and preserve its ID.
- Neither exists: insert the current name; the hint does not require fabricated historical rows.
- Both exist with different IDs: registryConflict; never merge histories.
- Approval definition resolves to a different entity-type ID than an existing row: registryConflict, even without history, rather than repointing records.

Entity rename hints affect registry identity only. Storage name remains derived from the new entity name; application migration tooling still rejects removed/table-renamed entities. Registry tests that simulate renamed entities must supply an already-compatible application schema, not assume the hint migrates a table. Keep hints out of the application storage snapshot and preserve existing field rename behavior. Retaining/removing a registry hint is schema-neutral.

### D5. Identity and role resolution stay outside the application model

Add a shared platform user store accepting stable subject/display/email; call it on successful `POST /api/session` before cookie issuance. Subject is `dev:` plus the exact configured name, display_name is the name, email is null. Upsert first_seen once, refresh last_seen on successful sign-in; GET session/dev-user enumeration/logout never create rows. Existing session response stays unchanged. A cookie from before platform-user storage was introduced must sign in again: approval routes answer 401 unauthenticated until its subject has been persisted by POST session. Neither approval GET nor role enumeration may provision a user implicitly.

Inject a runtime-owned identity-directory adapter into approval services through data-owned neutral DTO/interface types (proposed `IApproverDirectory`): enumerate currently configured subjects for a role, resolve current configured subject, and test current roles. Join those subjects to persisted users in the active transaction. No identity roles are stored in karu_user and the application graph never references `IdentityDef`/`DevUserDef`.

Preserve a real authenticated initiating caller on writes even when ordinary access checks are off; `AccessGate.GetCaller` must not erase a configured signed-in name merely because the model has no roles. Access.Allows may still allow ordinary actions in that mode. An anonymous unrestricted caller is never a persisted initiating identity or platform origin.

An active role step freezes its eligible assignees. Later sign-ins do not enlarge it. Revoked roles or removed users cannot decide and do not appear in pending lists; thresholds are not silently lowered. Resolver assignments freeze subject selection and recheck that the subject is still a configured identity, not rerun arbitrary code at every list/decision. Record read permission is also required. A stuck assignment is resolved by cancellation, not delegation in this change.

### D6. Resolver SDK and typed authoring

Add `ApproverResolver` to both metamodel and SDK kind enums, untyped `IApproverResolver`/`ApproverResolver` with `IReadOnlyList<string> Resolve(EntityRecord record)`, and an invocation result variant encoded as `{"contract":"Catalogue.AccountManagerOf","kind":"approverResolver","approvers":["dev:manager.dev"]}`. Successful resolver results have no value/valid/changes/writes fields. Round-trip validation rejects missing/wrong-shaped arrays, null/non-string/blank subjects and conflicting result variants. Empty arrays are valid resolver results but cannot activate a required step. Deduplicate by ordinal subject before threshold checks. Unknown/unprovisioned/removed subjects are extensionFailed, not implicit user creation.

Use the current `IExtensionInvoker.InvokeAsync` channel; no direct reflection invocation in the engine. Update `Schemas`, `Invocation`, `Karu.Extensions` binding/schema mapping/in-process invocation, `ExtensionLoader` matching and source-location lookup (`Resolve`), and kind-switch exhaustiveness in all consumers. Existing kind diagnostics remain; a referenced resolver is used for KARU908. Input is the live record as read inside the transaction including calculated readable fields. Resolver code is pure selection, cannot return writes and must not make external calls inside this transaction.

Extend generator Projection/Resolution/Emission with a proposed ResolverEmission and typed base implementing the untyped adapter using the existing entity view. Update compiler consumer tests for all five kinds with `UseSharedCompilation=false`; keep the SDK dependency-free. Add a Resolve helper to `ExtensionTestHost`, with typed/untyped/wire tests and fixture-based rename safety. The sample need not implement a resolver merely to demonstrate role assignment.

### D7. Platform execution is not unrestricted user access

Reserve `[System]` as the exact sole permission entry of a custom command. It cannot appear in app roles, dev-user roles, entity CRUD lists or mixed lists. Model semantic validation accepts it only in that shape; completion targets require it.

`Access.Allows(command, caller)` checks System-only before no-role/unrestricted bypasses. Every external caller, including `Caller.Unrestricted`, is denied. Never infer platform authority from the name System, roles, headers, JSON or cookies. Save scopes gain an internal platform execution origin/flag set only by trusted approval completion and existing subscriber paths; keep initiating user separately for `$user` and audit. Completion goes through normal availability, input, reference, calculation, rules, handler, guarded-write and event logic. The System flag bypasses only ordinary user role authorization, not business checks. No new public privileged HTTP entry point. Metadata and `_actions` automatically filter System commands through the same access decision; CLI preview without --user must filter them too.

### D8. One transaction owner and deliberately coarse write serialization

Introduce an approval-aware transaction factory/scope seam in data/provider contracts. In the runtime, acquire a database-wide transaction-scoped writer gate before any target/approval reads: PostgreSQL advisory transaction lock with a fixed platform write key, SQLite immediate write transaction. All top-level record/command writes and approval decisions use it, including when current definitions were removed but historical pending requests remain; nested subscriber/completion writes reuse the scope and never acquire a second gate or open another connection. This is stronger than per-record locking but avoids lock-order deadlocks across nested writes and multiple approval definitions. Standalone service consumers without platform collaborators preserve their existing transaction behavior.

Use a bounded 5-second acquisition timeout, map contention to 503 approvalBusy, and do not automatically retry extension/pipeline work. Keep conditional Pending-status updates and affected-row checks as defense in depth; partial uniqueness is the last line of defense, not the concurrency algorithm. A later throughput change can replace the coarse PostgreSQL gate with ordered target locks under the same behavioral contract. Reject the alternative of calling public CommandService.Run from completion: it commits independently today and would violate atomicity.

Pass approval context, actor, active commit, request audit correlation and platform origin through `SaveScope`. Add optional approval collaborator parameters so existing tests/models remain source-compatible. Extend the internal pipeline, not a second save implementation. Top-level wrappers own rollback/commit and only read back after commit. Audit database errors are fatal and may not be caught and ignored. PostgreSQL aborted transactions must not be queried further; rollback first, then map errors.

A top-level approval operation has a shared bounded internal chain counter for approval-trigger/completion recursion (16 activations/completions), separate from the existing five-level domain-event limit. Overrun is extensionFailed with a safe error and logged chain; rollback the entire root operation. This prevents all-skipped or mutually triggering completion loops without changing ADR-0028 event depth semantics.

### D9. Activation, progression and cancellation hooks

The engine reads only the metamodel and neutral collaborators. On entry create a request with required requested_by and the running commit (reuse `ModelCommitResolver`'s exact resolved value, including its existing unavailable sentinel), snapshot ordered step name/rule, and activate sequentially. Evaluate conditions using the existing database-neutral condition/query compilation path against the current in-transaction record, with ADR-0002 null/case semantics. No new expression evaluator in YAML.

False condition: mark Skipped with completion timestamp and audit, continue. True: resolve role/resolver subjects, validate/provisioning eligibility, deduplicate, ensure atLeast fits count, insert Pending assignments, mark Active and stop. All skipped runs onApproved immediately. For a successful approval below threshold only the assignment and decision audit settle. At threshold mark step Approved, cancel remaining Pending assignments and consider the next step. First rejection marks request Rejected, deciding assignment Rejected, active/waiting steps Cancelled and remaining Pending assignments Cancelled, then runs onRejected.

When completing, tentatively set the request terminal before invoking its completion command, in the same transaction, so that command's transition out does not cancel its own completed request. A failure rolls terminal state back. Other definitions' Pending runs on the same record still cancel if that write exits their trigger. Completion runs only once per request.

Hook after every successful write (create, update, custom command, soft delete), including subscriber and completion writes, before returning its core outcome. Compare previous and new state/live flags: creation into default is entry; unchanged state never retriggers; live exit/delete cancels first, then new-state entry definitions start in declaration order. Existing ordinary updates cannot mutate state fields, but hooks still cover deletion and handler/save paths. All hooks and audit writes precede root commit and share scope. Completion and regular command events continue to run in declared order/depth-first as today; hook processing occurs immediately after the write and before that write's emitted events, so subscriber-induced exits see and can cancel any newly started request. Verify the final root state, not an assumed pre-subscriber state.

Every decision validates ownership, eligibility, read permission, Pending assignment/Active step/Pending request, live target, current trigger state and model commit under the writer gate before mutation. After deploying a new commit no completion is attempted, even if only documentation changed. Cancellation uses stored definition/entity registry identity and snapshotted trigger metadata where needed; because the existing request table lacks trigger-state snapshots, persist a deliberate request snapshot `trigger_field` and `trigger_state` in the feature migration. This small addition is necessary to cancel old pending requests even if the current definition/trigger was removed or changed. Registry identity plus record_id locates the target; unsupported table renames still need compatible business schema. Do not load or execute old model code.

### D10. API contract and error precedence

Add a dedicated proposed `ApprovalEndpoints.cs`, reuse existing runtime error shape `{errors:[{field,code,message}]}`, JSON parsing patterns and extension failure sanitization. Require configured authenticated persisted identity on both routes regardless of ordinary access-check mode.

GET `/api/approvals/pending?page=1&size=25`: default page 1, size 25, max 100; no sort/filter parameters. Return `{items,total,page,size}`. Each item: `assignmentId`, `requestId`, `definition` (current qualified registry name), `entity` (qualified registry name), `recordId`, `stepName`, `requestedAt` (UTC ISO-8601), `modelCommit`. Order requested_at ascending then assignment ID ascending; count uses identical eligibility/read/live filters, before paging. A modelChanged request remains listed so users can observe it; decision explains refusal. Do not include other assignees, their comments or business record contents.

POST `/api/approvals/{assignmentId}/decision`: `{decision:"Approved"|"Rejected",comment?:string}`; default empty, preserve whitespace, maximum 2000 .NET/JSON UTF-16 code units. No other keys. Return 200 `{assignmentId,requestId,status}` (request status Pending|Approved|Rejected), only after commit. No idempotency token/replay: repeated decisions conflict.

Authorization/error precedence: authenticate → find owned assignment (same 404 for invalid ID, missing and somebody else's assignment) → current eligibility/read check → parse body → in-transaction recheck all authorization/state, then model commit and business work. Never reveal existence through a different unauthorized error. Only true owner sees eligibility/state/model errors. GET filters missing/soft-deleted/unreadable targets out.

Pinned new messages (existing command/rule/subscriber errors retain their current shapes and messages):

| Status/code | Field | Message |
| --- | --- | --- |
| 401 unauthenticated | null | Sign in to use this application. |
| 404 notFound | null | Approval assignment was not found. |
| 403 forbidden | null | You may not decide this approval. |
| 400 invalidPaging | page or size | Page must be a positive integer. / Size must be an integer between 1 and 100. |
| 400 unknownParameter | supplied name | Unknown approval query parameter '<name>'. |
| 400 malformedJson | null | The request body is not valid JSON. |
| 422 unknownField | supplied name | Unknown approval decision field '<name>'. |
| 422 invalidDecision | decision | Decision must be 'Approved' or 'Rejected'. |
| 422 invalidComment | comment | Comment must be a string of at most 2000 characters. |
| 409 approvalNotPending | null | This approval is no longer pending. |
| 409 modelChanged | null | The model has changed since this approval was requested; cancel this run before starting another. |
| 422 approvalUnavailable | null | Approval '<definition>' step '<step>' has too few eligible signed-in approvers. |
| 422 approvalUnavailable (missing initiator) | null | Starting an approval requires a signed-in platform user. |
| 503 approvalBusy | null | Approval work is busy; try again. |
| 500 approvalFailed | null | Approval work failed; nothing was committed. |
| startup registryConflict | n/a | Registry '<name>' conflicts with its previous identity. |

Missing decision maps invalidDecision; explicit null comment maps invalidComment. Existing command validation errors (422), unavailable commands (409), subscriber refusals (422 subscriber), exceptions (500 extensionFailed), and ordinary record notFound retain their current formats. Route any approval-related failure from record writes through the same mapper, not only the decision endpoint. Log safe correlation and full internal cause; never send SQL, connection strings or exception details to callers. Unexpected storage/audit failures map approvalFailed after rollback.

Accepted implementation divergences: the read-only owner/eligibility/read check that precedes body parsing lives in `src/Karu.Data/Approvals/ApprovalDecisionService.cs`, outside group 14's file list, so 404/403 still precede body errors in the order above. A body that is valid JSON but not an object (for example `[]` or `"x"`) returns 422 invalidDecision rather than 400 malformedJson; malformedJson is reserved for unparseable JSON.

### D11. Sample and compatibility ownership

Late sample group adds ProductApproval triggered by Draft, Manager any, onApproved PublishProduct, and onRejected `{command: RejectPublication,input:{reason:$comment}}`. Add System-only handler-only RejectPublication with optional string reason (max 2000). Its small generated-base handler returns success with no record changes: the platform audit is the rejection record, so no new Product field/DDL is needed. Add its unit test and keep existing four sample contract implementations and typed-rename experiment intact. Removing an obsolete PublishProduct primary hint is configuration cleanup only; no new UI keyword/page.

Existing generic command/renderer specs use isolated fixtures for user-runnable PublishProduct and remain valid; sample-dependent metadata/actions must exclude it. Retain or construct a separate no-approvals lifecycle fixture for generic command tests rather than weakening System checks. Sample/API tests must sign Manager in before creation, use pending/decision API to reach Active, and inject failing completion rules/handlers/subscribers only into isolated model copies. Browser e2e changes are API-based setup/expectations or a dedicated non-approval fixture for generic command button coverage, not renderer implementation. Shared smoke DB assertions are narrowed to records created by each test, not global empty lists.

Update docs/design/platform-tables.md with audit, the two request trigger snapshot columns and the two step eligibility snapshot columns; annotate the Phase 3/sample operating instructions and pilot Q18 with the settled resolver/delegation boundary. Approval notifications remain a future separate change.

## Risks / Trade-offs

- [No signed-in role users] → sign-in required before triggering a step; deterministic 422 and transactional rollback rather than unassigned approvals.
- [Role revoked after assignment] → recheck and hide ineligible tasks, never lower thresholds; Admin state-exit/delete cancellation is the current recovery path.
- [Every deployment blocks old decisions] → explicitly user-approved fail-closed policy; drain/cancel runs before deploying, preserve starting commit and historical snapshots.
- [Coarse PostgreSQL writer lock reduces throughput] → short, database-only transactions and 5-second bound; no external calls. Per-record locking is a later optimization, not a prerequisite.
- [Recursive completion or nested subscribers] → bounded approval chain plus existing event-depth limit, rollback on overflow.
- [Registry rename mistaken for DDL support] → explicit schema/migration refusal scenario, no snapshot suppression of actual table-name changes.
- [Minimal audit differs from platform-wide audit aspirations] → scoped table and write correlation now, future general audit may integrate without rewriting stored decisions.
- [Hooks change shared sample behavior] → sample switches only after engine/API groups; every earlier group uses dedicated fixtures and stays green.

## Migration Plan

1. Build/test each dependency-ordered group; no sample switch before engine, permissions and API are complete.
2. Apply application migrations as before. Deploy binaries with embedded platform scripts; startup takes initialization lock, applies only platform scripts and syncs registries. Existing application data/snapshot is unchanged.
3. Sign in relevant dev users to provision subjects before initiating approvals. Existing Draft records are not backfilled into runs at startup; only future creation/actual re-entry triggers work.
4. Drain or cancel pending approvals before changing the deployed model commit. Requests started under the resolver's unavailable commit sentinel carry that sentinel; changing from it to a real commit also fails closed.
5. Back up before deployment. Roll back binaries without deleting platform tables/journal/history; old binaries ignore the added tables but cannot enforce approval gating. Do not run old binaries concurrently with approvals-enabled ones, and do not reopen user-runnable publication permissions as a silent recovery strategy. No destructive automatic down migration.

## Implementation slices

Tasks use 16 small numbered groups: 1 platform SQL; 2 schema/metamodel shape; 3 semantic validation/hints; 4 registry and first sign-in startup; 5 System enforcement; 6 resolver runtime SDK; 7 generator/test helpers; 8 transaction/locking scope; 9 repositories/audit; 10 activation/progression; 11 atomic decisions/completion; 12 state hooks/cancel; 13 pending API; 14 decision API; 15 sample/consumer alignment; 16 integration-only gates. Keep the sample stable through group 14. Each slice owns its tests/docs and explicit file list; see tasks.md for dependency waves and exact verification commands.
