# Approval transaction foundation

## Repository and audit storage

ApprovalRepository and ApprovalAuditWriter take an IDialectProvider and require the
root's DbConnection and DbTransaction on every call. They never open a connection,
acquire a second gate, commit, roll back or retry. Passing an unrelated/completed
transaction is rejected. Storage errors propagate; roll back before any additional
PostgreSQL query. This layer does not expose HTTP endpoints or start approvals.

CreateRequest(connection, transaction, ApprovalRequestCreate, steps) writes a Pending
request and ordered Waiting snapshots together. ApprovalRequestCreate carries the
definition/record IDs, Pending status, starting model commit, persisted requested-by
ID, UTC requested time and trigger field/state. ApprovalStepCreate carries the
one-based order, name, canonical rule (any/all/atLeast N), Role|Resolver source and
nullable role. Required keys/status/rule/source relationships are enforced by the
existing platform database constraints; no application EntityDef or deletedAt is
manufactured. UTC timestamps are truncated to milliseconds; native PostgreSQL
values are read without invoking SQLite's process-wide Dapper DateTime handler.

GetRequest/GetStep/GetAssignment return null when missing. Requests optionally
filters by definition ID, record ID and status, ordered by requested time then ID.
Steps orders by step number; Assignments and AssignmentsForUser order by ID. Current
registry facts are read with FindDefinition/GetDefinition/FindEntityType/GetEntityType, so stored
history remains usable when a current declaration disappears. Subjects remain
ordinal through the persisted user store and assignment IDs are never display names.

TransitionRequest only changes Pending to Approved|Rejected|Cancelled and requires
a completion time. TransitionStep permits Waiting to Active|Skipped|Cancelled and
Active to Approved|Cancelled. DecideAssignment changes only Pending to
Approved|Rejected, preserving the exact comment and UTC decision time. These methods
return false on a stale guard and never overwrite settled history. CancelAssignments
changes only Pending rows of a step and does not invent a human decision timestamp;
CancelSteps preserves Approved/Skipped steps. Thresholds, activation, eligibility and
pipeline execution remain the engine's responsibility.

Reads and lifecycle updates use IQueryCompiler's neutral PlatformQuery and
PlatformUpdate operations, compiled through SqlKata. Identifiers are fixed,
column/table combinations are allowlisted, status guards are mandatory on updates,
and snapshot fields/audit rows have no update operation. Inserts use provider-owned
IPlatformSql with the same fixed-table/column allowlists and generated 64-bit IDs.
No applied migration script is changed by the repository slice.

ApprovalAuditEntry contains only request/assignment/action/actor kind and ID,
optional command/paired target/comment, starting and executing commits, and UTC time.
Append is the sole mutation; ReadForRequest returns ID-ordered ApprovalAuditRecord
snapshots. User entries require an actor; System entries may have no initiating
actor only for genuinely actorless trusted work. Assignment links must belong to the
same request. Comments are restricted to decision/completion records. Arbitrary
credential, record and command-input dictionaries are not accepted.

Example inside an already-owned root transaction:

```csharp
var repository = new ApprovalRepository(provider);
var requestId = repository.CreateRequest(connection, transaction,
    new ApprovalRequestCreate(definitionId, recordId, "Pending", runningCommit,
        initiatingUserId, nowUtc, "status", "Draft"),
    new[] { new ApprovalStepCreate(1, "Review", "any", "Role", "Manager") });
var step = repository.Steps(connection, transaction, requestId)[0];
repository.TransitionStep(connection, transaction, step.Id, "Waiting", "Active", nowUtc);
// The engine resolves eligible persisted subjects before AddAssignment.
// Append lifecycle audit in this same transaction; only the root may commit.
```

ApprovalRepositoryTests cover generated IDs above Int32, large record IDs,
case-distinct subjects, UTC precision, guarded decisions/cancellation, snapshot
preservation, constraints, fresh runs and root rollback on both providers.
ApprovalAuditTests inject an actual database audit failure after staged
assignment/step/request/business work, verify complete rollback while an earlier
committed decision survives, then verify an explicit successful retry. The SQL shape
tests always run for both dialects without needing a PostgreSQL server.

## Root transaction and execution scope

RuntimeHost supplies one ApprovalRuntimeContext to both RecordService and
CommandService, even when the model has no current approval definitions. Historical
pending runs may survive definition removal. Standalone consumers may omit this
optional constructor parameter and keep their existing transactions.

Each root write opens one connection, acquires the writer gate before reads, builds
one SaveScope, and owns commit/rollback and post-commit read-back. SQLite uses an
immediate transaction; PostgreSQL uses advisory transaction lock key 721947104.
Runtime acquisition is bounded to five seconds. PostgreSQL rolls back an aborted
acquisition before returning the safe ApprovalBusyException; SQLite translates
BUSY/LOCKED and restores the connection's original timeout. Runtime maps this to
503 approvalBusy with `Approval work is busy; try again.` No pipeline or extension
is automatically retried. Coarse database-wide serialization trades throughput for
simple lock ordering across nested writes and multiple definitions.

ApprovalRuntimeContext.Scope reads the initiating persisted user through the
current transaction and the current configured identity directory. It never
provisions a user. The exact running model commit, including the unavailable
sentinel, is retained. A public Caller, including Unrestricted, never carries
platform authority.

SaveScope is internal. Its AsTrustedPlatform(requestId) clone selects platform
origin without changing the initiating Caller, persisted actor, connection,
transaction, event depth or shared approval-chain state. Use it for trusted
completion, then call the existing pipeline core; never call public CommandService
from completion. Trusted subscriber effects follow the same path. The System check
in the custom-command core allows only this provenance; normal availability, input,
references, calculations, rules, handlers, guarded writes and events still apply.

The root and every nested scope share ApprovalChainState. Advance(definition) counts
each activation/completion, with a total limit of 16 and a logged-chain-compatible
ExtensionFailedException on overflow. This is independent of the existing five-level
domain-event bound. PlatformOrigin.AuditCorrelation identifies the approval request;
subscriber effects inherit it and the initiating actor for later transactional audit.

Provider ApprovalTransactionTests pin real five-second acquisition and release.
ApprovalScopeTests exercise actor/current identity resolution without provisioning,
internal-only authority, shared actor/commit/correlation/chain state, root rollback,
subscriber System execution with preserved $user, and atomic failed nested effects
on both providers. ApprovalWriterGateApiTests exercises create/update/delete/custom
HTTP contention, safe 503 and explicit successful retry without current definitions.

## Activation and progression engine

`ApprovalEngine.Activate(scope, definition, entity, recordId, completion)`
is internal and runs after the trigger write, inside its caller-owned SaveScope. It
requires a persisted initiating actor, stores a Pending request with trigger field,
trigger state and starting model commit, then creates declaration-ordered Waiting
step snapshots. It evaluates typed `when` conditions with `QueryResolver.Matching`
inside the same transaction (ADR-0002 null/case parity). False conditions become
Skipped; the first true condition activates exactly one step. Role eligibility is the
intersection of current configured role subjects and persisted users. Resolver
selection uses `IExtensionInvoker`, ordinal-deduplicates subjects, and fails safely
for unknown/unprovisioned identities. Selected user IDs are frozen into Pending
assignments; later sign-ins cannot expand the step.

`ApprovalEngine.Decide(scope, request, active, assignment, definition, entity,
decision, comment, completion)` is an internal progression operation
for the decision service. That caller must establish ownership/eligibility and
recheck the target before invoking it. Before any mutation the core also re-reads
the supplied lifecycle DTOs and rejects stale state, mismatched request/step/assignment
lineage, a non-current definition/entity object, a different commit, or incompatible
registry/trigger/ordered step snapshot metadata. Pass declarations from that scope's
immutable model and fresh DTOs read under its writer gate. These internal consistency
failures are not a substitute for the later service's authorization and pinned
modelChanged/conflict responses. Frozen assignment thresholds are `any`=1,
`all`=all assigned, and `atLeast N`=N. Below threshold, only the assignment decision
is settled. At threshold, the step is Approved, pending siblings are cancelled, and
following snapshots are conditionally skipped or the first eligible step activated.
First rejection settles the request as Rejected, cancels active/waiting steps and
pending assignments, then calls the rejected completion.

The callback has signature
`Action<SaveScope, ApprovalRequest, ApprovalCompletionDef, string?>`. It receives a
trusted-platform scope for the same connection and transaction; it must invoke the
existing pipeline core and must not open or commit a separate service operation.
Terminal request status is staged before callback invocation. Callback, extension,
audit and database failures propagate to the root owner for rollback. The shared
ApprovalChainState bounds activation/completion recursion independently from event
depth. The engine never opens a connection, acquires another gate, commits, rolls
back, retries, or suppresses fatal storage failures. Missing initiator and too-few
users are exposed as ApprovalUnavailableException for mapping to the pinned
`approvalUnavailable` contract.

Resolver input is read by the requested record ID through `RecordReader` on the
scope's connection/transaction, then non-stored readable calculations are filled
through the existing calculation adapter. Callers supply no record dictionary;
stale values or a different embedded ID cannot select another target. The running
commit is required before activation or progression mutates anything, and is stored
verbatim, including the runtime's `unknown` sentinel. Missing internal context is a
configuration error, not a fabricated commit or a too-few-approvers refusal.

Every System lifecycle audit entry retains the initiating actor when known. The
completion callback receives the terminal request and original scope provenance,
without increasing domain-event depth. An automatic all-skipped completion supplies
the empty string for the absent human comment, ready for the concrete command-input
adapter to bind to `$comment`. Human approval/rejection comments are
passed and audited without trimming. The shared sixteen-operation limit counts
request activation and completion, so eight recursively all-skipped requests fit
one root transaction and the next activation fails with a safe extension failure.

`ApprovalActivationAcceptanceTests` exercises actual independently committed
any/all/atLeast decisions, frozen role membership, ordinal resolver selection,
root-transaction resolver/calculation freshness, all-skipped recursive callbacks at
and beyond the bound, exact callback scope provenance, rollback/retry of callback
business and audit work, repaired later activation, and rejection after earlier
committed history. These tests run on both real providers; helper-only threshold
or raw-counter assertions are not the acceptance boundary.

## Atomic decisions and completion commands

`ApprovalDecisionService(IDialectProvider dialect, AppModel model,
ApprovalRuntimeContext runtime, IExtensionInvoker? extensions = null)` owns a root
unit of work. `Decide(long assignmentId, string decision, string? comment,
Caller caller)` returns `ApprovalDecisionResult(AssignmentId, RequestId, Status)`
only after commit. `ApprovalDecisionStatus` is Pending, Approved or Rejected;
a future JSON adapter must serialize the enum name, not its numeric default.
No HTTP route or automatic state-entry hook is enabled by this slice.

The service acquires the real provider writer gate before persisted actor, target
or approval reads. It resolves the configured durable actor through the runtime
context, not a guessed subject prefix or caller role claims. Anonymous and
unrestricted callers (even an unrestricted record clone with a name) cannot become
actors. Foreign, missing and invalid assignment IDs share the same notFound error.
Current role membership for a Role snapshot and current configured identity for a
Resolver snapshot are rechecked, as is entity read permission using current roles.
Resolver selection is not rerun and frozen thresholds never shrink. Ownership and
eligibility errors precede typed-input, state and model errors. The HTTP consumer
must additionally perform its specified preliminary authorization before parsing a
raw JSON body, then rely on this in-gate recheck against races.

After verifying Pending assignment/Active step/Pending request, live target,
stored trigger state and exact model commit, the service passes current model nodes
and freshly loaded DTOs to the engine. Missing current declarations fail closed;
it never loads an old completion implementation. The coarse lock serializes all
runtime writers across records, reducing throughput but avoiding nested lock-order
cycles. The five-second acquisition limit is not an extension execution timeout.
There is no automatic retry of callbacks or extension code.

`ApprovalDecisionService.Complete(SaveScope, ApprovalRequest,
ApprovalCompletionDef, string?)` is an internal reusable callback for later state
hooks. It requires request-correlated trusted provenance and a System-only custom
command on the registered target. It binds only declared `$comment` inputs and calls
`scope.Pipeline.Run`, never public CommandService.Run or a second save algorithm.
Availability, input/reference validation, calculations, rules, handler, guarded
writes and depth-first events/subscribers remain intact. Automatic approval binds
the empty string. Existing FieldRules still normalize optional blank string inputs
to null (and reject required blanks); this does not trim the decision/completion
audit comment or bypass command validation.

Audit instrumentation runs after each successful core operation and before its
emitted events, only when an approval audit collaborator and trusted request
correlation are present. A custom Run appends one CommandExecuted, including a
handler-only command; standard Create/Update/Delete cores append RecordCreated,
RecordUpdated/RecordDeleted. A custom Run is not duplicated as a standard update.
Implicit subscriber creates therefore identify their new target, and nested custom
commands identify their command and target. Rows use System origin, retain the root
initiating actor, and read the starting commit from the persisted request. They
contain no record JSON or input dictionary. Original human comments belong to the
Decided/Completed lifecycle facts, not arbitrary nested-write payloads. Ordinary
root CRUD and trusted subscribers without request correlation remain unaudited.

The service rolls back before returning or mapping any failure; no query is issued
to prepare a response in an aborted PostgreSQL transaction. Database errors,
including connection-open failures, become ApprovalFailedException with safe text
`Approval work failed; nothing was committed.` and the internal cause for logging.
ApprovalBusyException retains the provider's bounded acquisition error. Extension
failures retain ExtensionFailedException and its safe PublicMessage. A refused
pipeline outcome becomes ApprovalCompletionException with unchanged FieldErrors and
ApprovalCompletionStatus Invalid, NotAvailable, NotFound or Referenced; the HTTP
consumer must preserve those ordinary validation/availability/subscriber shapes.

ApprovalDecisionException exposes Error, Code, Field and the pinned safe Message.
Its errors map as follows: Unauthenticated/unauthenticated (401), NotFound/notFound
(404), Forbidden/forbidden (403), Conflict/approvalNotPending (409),
ModelChanged/modelChanged (409), InvalidDecision/invalidDecision (422, decision),
InvalidComment/invalidComment (422, comment). The runtime adapter remains responsible
for JSON parsing, unknown fields and its required external response envelope.

The two providers' ApprovalDecisionTests cover current authorization, privacy,
commit refusal, threshold decisions, exact rejection comments, automatic binding,
settled conflicts and exclusion of general CRUD audit. ApprovalRollbackTests
compare real command failures with the existing uncorrelated pipeline, inject actual
database storage/audit failures, preserve earlier committed decisions and audits,
verify staged subscriber effects disappear, then explicitly retry. The concurrency
tests barrier-synchronize two open connections, verify one completion and one loser
conflict, and observe the same connection/transaction through completion and nested
writes. A held real gate also proves a waiting decision observes newly revoked roles
or cancelled state before any decision work.

## Runtime state-entry and cancellation hooks

ApprovalRuntimeContext configures ApprovalStateHooks on the shared SavePipeline.
Create, update, custom-command and soft-delete cores call it after the successful
write and before that write's events. Nested subscriber and completion writes use
these same cores and the same SaveScope: no second root service, gate, connection,
transaction or chain counter. Before/After reads use RecordReader in that transaction;
handler-only no-op commands do not fabricate a write or entry.

Creation into a default trigger state is entry. A genuine transition into a current
definition's trigger starts its request in declaration order; unchanged-state updates
never backfill or retrigger. Each later declaration checks the current persisted
state again, since a synchronous all-skipped completion may have moved the record.
Starting requires the root's persisted initiating actor; no user is provisioned by
a hook. The real ApprovalDecisionService.Complete callback runs normal validation,
availability, calculations, handlers and depth-first events in the existing core.
Its failure rolls back the original write, snapshots, assignments and audit together.

Cancellation locates Pending runs by record ID plus the stable entity registry ID,
using each request's stored trigger field/state. It does not need the current approval
definition, its former name, or the old model code/commit. Soft deletion or an observed
transition out of the stored trigger cancels Pending assignments and Waiting/Active
steps, retaining prior decisions, comments/timestamps and Approved/Skipped history.
An unchanged-state write is not a synthetic exit/backfill after deployment. The automatic cancellation
fact is System work and retains the actual root initiator when known, never a
fabricated user or the historical requested_by as a replacement. It runs neither
completion command. A completion stages its own request terminal before its transition,
so it does not cancel itself; other definitions' Pending requests still cancel.

RootSave is the one public record/command transaction owner. Runtime storage/open/
audit failures become safe ApprovalFailedException after transaction disposal and
rollback. Ordinary refused outcomes roll back before formatting. Post-commit read-back
stays outside that translation: a read-back failure cannot honestly claim the already
committed write rolled back. Standalone consumers omitting ApprovalRuntimeContext
still use their ordinary transactions and skip lifecycle hooks.

Dual-provider ApprovalStateHookTests and ApprovalCancellationTests exercise public
services, genuine create/re-entry, no backfill/retrigger, nested creates/transitions,
pre-event activation and subscriber exits, all-skipped real completion/refusal,
multiple definitions, immutable settled history, old-commit/removed/changed/renamed
definition cancellation, identity isolation across equal record IDs, storage failure
and exact retry. ApprovalStateHookConcurrencyTests opens two real connections and
forces both serialized orders for decisions versus public exit and delete. It holds
the actual provider gate, verifies the second connection blocks, and checks final
request/business/audit/effect state. Mutually triggering real completion pipelines
also prove the shared sixteen-operation bound rolls back the root independently
of event depth. Runtime HTTP fixtures prove safe errors after rollback on all root
routes and old-commit cancellation after restart without current definitions.

## Pending assignment reads

`ApprovalPendingService(provider, model, runtime)` has `Authenticate(Caller)` returning
the configured persisted PlatformUser, and `List(Caller, int page = 1, int size = 25)`
returning ApprovalPendingResult(Items, Total, Page, Size). Authentication is read-only
and never grants authority based on supplied roles or Unrestricted/name clones.
The endpoint authenticates before paging validation; List rechecks within its own
read snapshot rather than treating preflight as lasting authorization.

ApprovalPendingItem contains only AssignmentId, RequestId, Definition, Entity,
RecordId, StepName, RequestedAt (UTC), ModelCommit and Display, the target's display
text, read with RecordReader.Display in the same read transaction after the page is
selected (at most one small read per item). The neutral ApprovalPendingQuery
carries the actual actor ID, current configured roles, readable real application
entities and paging/count mode. Its fixed platform joins filter assignment/step/request
status, ownership and stored Role/Resolver eligibility. Validated model entities are
used only for live-target EXISTS predicates. All role/registry/ID values are bound;
there are no manufactured application EntityDefs for platform rows or page-then-filter
results. Count and items share the identical predicate builder. Commit mismatch and
current definition presence are deliberately not filters. Ordering uses requested_at
then assignment ID; very distant valid pages cannot overflow the compiler's offset.

IDialectProvider.BeginReadTransaction is a consistent read snapshot, not a writer
gate: SQLite defers its read transaction; PostgreSQL uses repeatable read. The default
is serializable for standalone providers. Existing custom compilers remain source
compatible through a default unsupported pending-query overload. Reads use explicit
ApprovalStorage timestamp conversion, avoiding SQLite's global Dapper timestamp
handler on native PostgreSQL values. Storage failures unwind the read transaction
before returning the existing safe ApprovalFailedException.

Both provider API suites cover private frozen assignments, exact keys, paging/ties,
status/live/read eligibility, current-role revocation versus resolver snapshots,
removed/changed/renamed definitions and visible old commits. No-role authentication
is exercised through the actual runtime; configured roleless adapter behavior and
forged caller roles are also covered at the data service boundary. Provider tests
verify one read snapshot across a separately committing real writer and SQL shape/
parameterization for both dialects.

## Record approval history reads

`ApprovalRecordService(provider, model, runtime)` serves
`GET /api/approvals/record/{feature}/{entity}/{id}`. `Authenticate(Caller)` is the
same read-only preflight as the pending service. `For(Caller, EntityDef, long id)`
returns `ApprovalRecordResult(Items)` or null when the record is missing or
soft-deleted; the endpoint checks read permission on the entity first. In one
BeginReadTransaction snapshot it checks the live record with RecordReader, resolves
the entity type with FindEntityType, reads every registered definition of that type
with `ApprovalRepository.DefinitionsForEntityType` (a PlatformQuery on the
allowlisted entity_type_id, so removed definitions keep their history), and reads
Requests(definitionId, recordId), Steps and Assignments for each. Items are ordered by
requested time then request ID descending; requester and approver names come from
karu_user.display_name.

`ApprovalRecordRequest(RequestId, Definition, Status, RequestedAt, CompletedAt,
RequestedBy, ModelCommit, Steps)`, `ApprovalRecordStep(StepNo, StepName, Status, Rule,
ActivatedAt, CompletedAt, Assignments)` and `ApprovalRecordAssignment(AssignmentId,
Approver, Status, Comment, DecidedAt, CanDecide)` serialise camelCase with explicit
nulls. CanDecide comes from the internal `ApprovalEligibility.CanDecide` predicate:
the caller's persisted user owns a Pending assignment on an Active step of a Pending
request, the stored Role is among the current configured roles (or the step is a
Resolver step), and the target is readable with those current roles. It mirrors the
pending query's filters and ignores model-commit mismatch; both provider API suites
pin the parity (canDecide assignments equal the pending items per user and record).

## Notification hooks

Notification rules (add-notifications D6/D7) fire inside the write transaction through
`scope.Pipeline.Notifications?.Fire(...)`; a null service (standalone, no runtime context)
fires nothing. `Fire` never commits, so a refusal, an exception or a failed insert rolls the
rules' rows back with the change.

- `EventDispatcher.Fire`: per emitted event, the subscribers run first (only when there are
  any; the missing-invoker error stays tied to them), then every rule of
  `AppModel.NotificationsOnEvent(event)` fires in model order with the command's entity, the
  record id and the record as written (for a delete, as it was before), with `id` added.
  A subscriber refusal returns before the rules run. Implicit CRUD emits no event, so fires none.
- `ApprovalEngine.Notify`: `requested` after the assignments of an activated step are added
  (in `Activate` and in `Decide`'s progression; `approvers` = that step's assignees, rules whose
  `step` is null or equals the step); `decided` after the assignment decision and its audit
  (approve or reject, step = the active step); `completed` in `Complete` after the completion
  command and the `Completed` audit (step filter never matches, rules with a step are refused at
  load). The requester is `request.RequestedBy`. The record is read in the transaction at that
  moment (stored values only) and only when a rule applies. An all-skipped run fires `completed` only.
- Wake-up: `RootSave` and `ApprovalDecisionService` call `ApprovalRuntimeContext.Signal?.Wake()`
  right after a successful `Commit()`; never before it, never after a rollback.
