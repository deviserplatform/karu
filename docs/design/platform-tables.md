# Platform tables

Tables the platform owns, apart from the tables of model entities. All names start with `karu_` (a reserved
prefix, see the metamodel naming rule). They back approvals ([ADR-0025](../adr/0025-multi-step-approvals.md)),
notifications ([ADR-0027](../adr/0027-notifications.md)) and the audit trail
([ADR-0018](../adr/0018-cross-cutting-scope.md)), and the request keys of idempotent commands
([ADR-0032](../adr/0032-idempotent-commands.md)). The runtime applies seven platform migrations per provider
(`0001_approvals.sql`, `0002_audit.sql`, `0003_notifications.sql`, `0004_jobs_and_escalation.sql`,
`0005_user_roles.sql`, `0006_command_requests.sql`, `0007_record_keys.sql` in `src/Karu.Data.Sqlite` and
`src/Karu.Data.PostgreSql`), written by add-approvals-engine, add-conditions-audit-row-filter, add-notifications,
add-jobs-and-escalation, add-oidc-sign-in, add-idempotent-commands and add-record-keys. Migration 7 is described under [Record keys](#record-keys-change-add-record-keys) ([ADR-0045](../adr/0045-record-keys-and-typed-single-ids.md)).

On PostgreSQL, a data source may set `platformSchema` ([ADR-0043](../adr/0043-platform-tables-in-a-postgresql-schema.md)):
every platform table and both journals (`karu_platform_migrations`, `karu_migrations`) then live in that schema, named
through `PlatformNames`, and the scripts run under `SET LOCAL search_path` so their text and checksums stay the same.
Without it, names are unqualified and follow the connection's current schema, as before. SQLite has no schemas.

## Rules

- **Third normal form.** Every non-key column depends on the key, the whole key and nothing but the key. Each
  repeated string (an entity name, a channel name) lives once in a registry table and is referenced by id.
- **Generic by subject.** A platform row points at a model record as *(definition → entity type, record key)*. The
  record key is the record's canonical key text (ADR-0045: an integer as decimal, a uuid lowercase, a string as
  stored) and has no database foreign key, because the target table varies by entity type; the engine checks it.
  Entity type is reached through the definition, never stored twice.
- **Registries come from the model.** At startup the runtime inserts any missing `karu_entity_type`,
  `karu_approval_definition`, `karu_notification_definition` and `karu_notification_channel` rows from the metamodel.
  Rows are never deleted, and a `renamedFrom` hint (ADR-0006) updates the name of the existing row, so history
  survives renames.
- **History is append-only.** Platform tables have no soft delete (ADR-0022 applies to model entities). Status
  columns use a `CHECK` constraint; they are small closed sets.
- **Deliberate snapshots.** A few columns copy model facts so history does not change when the model does
  (marked *snapshot*). They are the only denormalisation.
- Dates are UTC text `yyyy-MM-dd HH:mm:ss.fff` on SQLite (ADR-0021); each dialect provider uses its native type.

## Entity relationships

```mermaid
erDiagram
    karu_user ||--o{ karu_approval_request : requests
    karu_user ||--o{ karu_approval_assignment : "is approver"
    karu_user ||--o{ karu_notification : "is recipient"
    karu_user |o--o{ karu_audit_entry : "acts in"
    karu_user ||--o{ karu_user_role : "holds"
    karu_user |o--o{ karu_command_request : "sent"
    karu_entity_type ||--o{ karu_command_request : "record of"
    karu_entity_type ||--o{ karu_audit_entry : "audited record of"
    karu_audit_entry |o--o{ karu_audit_entry : "caused"
    karu_audit_entry ||--o{ karu_audit_change : "changes"
    karu_entity_type ||--o{ karu_approval_definition : "applies to"
    karu_entity_type |o--o{ karu_notification : "links to"
    karu_approval_definition ||--o{ karu_approval_request : "instance of"
    karu_approval_request ||--|{ karu_approval_step : has
    karu_approval_step ||--|{ karu_approval_assignment : has
    karu_notification_definition ||--o{ karu_notification : "created by"
    karu_notification ||--|{ karu_notification_delivery : "sent as"
    karu_notification_channel ||--o{ karu_notification_delivery : "carries"
```

## Shared

| Table | Columns | Notes |
| --- | --- | --- |
| `karu_user` | `id` PK, `subject` UNIQUE, `display_name`, `email`, `first_seen_at`, `last_seen_at` | One row per identity-provider subject (ADR-0012), created at first sign-in. Also used by the audit trail. |
| `karu_user_role` | `user_id` FK→`karu_user`, `role`, PK `(user_id, role)` | Built on SQLite and PostgreSQL (add-oidc-sign-in, archived 2026-11-15). The roles a user had at the latest sign-in (platform migration 5), compared case-sensitively. They are replaced at each sign-in (never merged) and are what assignment, escalation, notifications and approval eligibility use. Checks: `role` is not empty and not `System`. Index `ix_karu_user_role_role (role, user_id)`. No soft delete. A user who signed in before migration 5 has no rows until the next sign-in. |
| `karu_entity_type` | `id` PK, `qualified_name` UNIQUE | `Orders.Order`. Registry of model entities that platform rows point at. |

## Approvals

| Table | Columns | Notes |
| --- | --- | --- |
| `karu_approval_definition` | `id` PK, `qualified_name` UNIQUE, `entity_type_id` FK | `Orders.OrderApproval`. Registry from the `approvals:` blocks. |
| `karu_approval_request` | `id` PK, `definition_id` FK, `record_key`, `status`, `model_commit`, `requested_by` FK→user, `requested_at`, `completed_at`, `trigger_field` *(snapshot)*, `trigger_state` *(snapshot)* | One run of an approval on one record. `status`: Pending, Approved, Rejected, Cancelled. UNIQUE `(definition_id, record_key)` WHERE `status = 'Pending'`, so a record has at most one open run per definition. The trigger snapshots support cancellation after the current definition is removed or changed. `model_commit` is the Git commit of the model that started it. |
| `karu_approval_step` | `id` PK, `request_id` FK, `step_no`, `step_name` *(snapshot)*, `rule` *(snapshot)*, `status`, `activated_at`, `completed_at`, `approver_kind` *(snapshot)*, `approver_role` *(nullable snapshot)* | UNIQUE `(request_id, step_no)`. `status`: Waiting, Active, Approved, Skipped, Cancelled. `rule`: any, all or atLeast n. Role sources have a nonempty role; Resolver sources have a null role. |
| `karu_approval_assignment` | `id` PK, `step_id` FK, `approver_id` FK→user, `status`, `comment`, `decided_at` | The approval decision assignment: one per approver and step. UNIQUE `(step_id, approver_id)`. `status`: Pending, Approved, Rejected, Cancelled. |
| `karu_approval_audit` | `id` PK, `request_id` FK, `assignment_id` FK NULL, `action`, `actor_id` FK NULL, `actor_kind`, `command_name` NULL, `target_entity_type_id` FK NULL, `target_record_key` NULL, `comment` NULL, `request_model_commit`, `execution_model_commit`, `occurred_at` | Append-only scoped approval audit. Action and actor kind are checked closed sets; target ID fields are both null or both present. No credentials or arbitrary record/input payloads. |

Platform migration 4 (`0004_jobs_and_escalation.sql`, change add-jobs-and-escalation) adds to these tables, see
[Jobs and escalation](#jobs-and-escalation-change-add-jobs-and-escalation):

- `karu_approval_step`: `escalate_after` (the ISO 8601 duration), `escalate_role`, `escalate_at` (when the step is due,
  set when it activates) and `escalated_at` (set once when it escalated), all NULL for a step without `escalate`
  (`escalate_role` and `escalate_at` are null exactly when `escalate_after` is; `escalated_at` needs `escalate_at`).
  Index `ix_karu_approval_step_due (status, escalated_at, escalate_at)` finds the due steps.
- `karu_approval_assignment`: `source`, `Approver` (default, every earlier row) or `Escalation`; checked.
- `karu_approval_audit.action` also allows `Escalated`.

Reading it: "what is waiting for me" is `assignment` where `approver_id` is me and `status = Pending` and its step is
Active; "approvals on this record" joins `request` by `(definition_id, record_key)`.

The tables hold no workflow logic. A later workflow engine reuses `karu_user`, `karu_entity_type` and the
registry pattern, and adds its own definition and instance tables, rather than overloading these.

## Platform approvals and audit (change: add-approvals-engine)

The runtime-owned platform migration sequence is separate from `karu_migrations`; it runs only after application migrations have been applied by the operator. `karu_platform_migrations` records each embedded version, resource name, SHA-256 checksum and applied UTC time. Initialization holds one database-scoped lock and transaction across journal creation, checksum/future-version validation, all pending scripts, and the optional registry synchronization callback. SQLite acquires its write reservation before inspecting schema; PostgreSQL holds a transaction advisory lock. A script or callback failure rolls back the complete initialization attempt.

The first platform migration adds the six shared/approval tables plus `karu_approval_audit`. Platform rows have no soft-delete column; generic `record_key` is intentionally not a business-table foreign key. Requests snapshot `trigger_field`/`trigger_state`, and steps snapshot `approver_kind` plus nullable `approver_role`, so pending runs remain interpretable after model changes. Audit is deliberately scoped to approval lifecycle/decision/completion work, not general CRUD. It stores action, actor kind/identity, request and execution model commits, optional comment/command and optional target, never credentials or arbitrary record/input JSON. Request/step/assignment states and rules are constrained in SQL, and partial uniqueness permits historical terminal runs while preventing duplicate pending runs.

Platform reads use neutral allowlisted table/column descriptions compiled through SqlKata; caller data remains bound parameters. Provider-specific generated-ID, insertion and initialization-lock behavior stays behind dialect contracts. This does not alter application migration numbering, snapshots or startup application-migration behavior.

## Audit trail (change: add-conditions-audit-row-filter)

Platform migration 2 (`0002_audit.sql`, one per provider) adds the general audit trail: who changed which record, when,
through which command, and which fields changed. It is separate from `karu_approval_audit`, which stays scoped to the
approval lifecycle. The runtime writes it in the transaction of the write (`Karu.Data.Audit.AuditTrailWriter`); a
failing audit insert rolls the whole write back.

| Table | Columns | Notes |
| --- | --- | --- |
| `karu_audit_entry` | `id` PK, `entity_type_id` FK→`karu_entity_type`, `record_key`, `action`, `command_name` NULL *(snapshot)*, `actor_kind`, `actor_id` FK→`karu_user` NULL, `cause_entry_id` FK→`karu_audit_entry` NULL, `model_commit` *(snapshot)*, `occurred_at` | One row per written record. `action` is `Created`, `Updated`, `Deleted` or `Command` (`CHECK`). `command_name` is the qualified command name (for example `Catalogue.DiscontinueProduct`) and is required when `action` is `Command`. `record_key` has no foreign key (the target table varies). `cause_entry_id` points at the entry of the write that caused this one (aggregate children, cascaded deletes, subscriber writes). Indexes: `(entity_type_id, record_key, id)`, `actor_id`, `cause_entry_id`. |
| `karu_audit_change` | `id` PK, `entry_id` FK→`karu_audit_entry`, `field_name`, `old_value` NULL, `new_value` NULL, `erased_at` NULL | One row per changed stored field (value objects per part, `billing.city`). Values are the API JSON text (`"Active"`, `"1299.00"`, `42`), NULL for empty. `field_name` is case-sensitive (`COLLATE BINARY` on SQLite, `COLLATE "C"` on PostgreSQL). UNIQUE `(entry_id, field_name)`. |

**Actor kinds** (`actor_kind`, `CHECK`):

- `User`: a signed-in persisted user; `actor_id` is required.
- `System`: a platform-run completion (for example an approval completing its command); `actor_id` is the initiating
  user, if any.
- `Unidentified`: no persisted user (for example a model without roles); `actor_id` must be NULL. Writing an entry
  never creates a `karu_user` row.

**Erasure-ready rule.** Record values appear only in `karu_audit_change.old_value` and `new_value`. Entries hold ids,
names of entity types, commands and fields, kinds and times, never a value. A later purge blanks the values of one
record's changes by setting both to NULL and `erased_at` to the erasure time (`CHECK`: an erased change holds no
value); afterwards none of that record's values remain in either table, while entries and field names stay. The
writer offers no update or delete; erasure is a later change.

**Write rules** (`SavePipeline`, `AggregateWriter`). Each write core appends its entries in the transaction of the
write, after the record and its children are written and before the approval hooks and the events fire; a refused,
invalid or failed write therefore leaves none, and any audit exception propagates so the scope owner rolls the whole
write back.

- One entry per written record: `Created` (explicit `kind: create` command name or none; a change for each stored field
  with a value), `Updated` (a change for each stored field whose value differs from the row read in the transaction
  before the write; when every writable field is kept the UPDATE is skipped and the entry has only the changes that were
  written, possibly none), `Deleted` (no changes), `Command` (the qualified command name; the transition field, `sets`,
  handler changes and stored calculations that differ; also a handler-only command that changes nothing).
- Aggregate children get their own entry (child entity type and id) when written: `Created`, `Updated` with at least one
  changed field (an unchanged child gets none), or `Deleted` (omitted from the PUT, or cascaded from a root delete, no
  changes). Their cause is the root's entry.
- Recorded fields: declared stored fields, stored computed fields included, value fields per part (`billing.city`);
  never `id`, `deletedAt` or the owner field. Values are the JSON text of `RecordJson` (a reference as its id).
- Cause: events fire after the entry and pass its id as the cause of the subscribers' writes (`SaveScope.CauseEntryId`,
  carried into nested scopes); a request's own write has no cause.
- Actor: an approval completion run by the platform, and the subscriber writes inside it, are `System` with the
  initiating (deciding) user; otherwise a persisted initiating user is `User` (also for subscriber writes of that user's
  request); otherwise `Unidentified`. The trail is on wherever the runtime platform context
  (`ApprovalRuntimeContext`) is given to the services; standalone services have no platform tables and no trail.

## Notifications (change: add-notifications)

Platform migration 3 (`0003_notifications.sql`, one per provider) adds four tables. SQLite shows `INTEGER` and `TEXT`
times; PostgreSQL uses `BIGINT GENERATED BY DEFAULT AS IDENTITY`, `TIMESTAMPTZ(3)` and `TEXT COLLATE "C"` for names.
Ids are 64-bit and times are UTC with millisecond precision (`yyyy-MM-dd HH:mm:ss.fff` on SQLite).

| Table | Columns | Notes |
| --- | --- | --- |
| `karu_notification_channel` | `id` PK, `name` UNIQUE | Registry of bound channel names: `inApp`, `log`, later `email`, `teams`, `slack`, `discord`. |
| `karu_notification_definition` | `id` PK, `qualified_name` UNIQUE | `Orders.ApproverAsked`. Registry from the `notifications:` blocks. |
| `karu_notification` | `id` PK, `definition_id` FK, `recipient_id` FK→user, `entity_type_id` FK NULL, `record_key` NULL, `message_key` *(snapshot)*, `message_text` *(snapshot)*, `created_at`, `read_at` NULL | The rendered message is a fact and must not change if the template does. `CHECK((entity_type_id IS NULL) = (record_key IS NULL))`: the link to the record is both set or both null; `record_key` has no foreign key. Indexes `ix_karu_notification_recipient (recipient_id, id)` (list newest first) and `ix_karu_notification_unread (recipient_id, read_at)` (unread count). |
| `karu_notification_delivery` | `id` PK, `notification_id` FK, `channel_id` FK, `status`, `attempts` DEFAULT 0, `last_error` NULL, `next_attempt_at` NULL, `sent_at` NULL | UNIQUE `(notification_id, channel_id)`: one delivery per notification and channel. Checks: `status IN ('Pending','Sent','Failed')`; `attempts >= 0`; `(status = 'Sent') = (sent_at IS NOT NULL)`; `status <> 'Pending' OR next_attempt_at IS NOT NULL`. Index `ix_karu_notification_delivery_due (status, next_attempt_at)`. |

- **`next_attempt_at`** is the time a Pending row is next due. It drives retry backoff (30 s, 2 min, 10 min, 1 h) and the
  claim lease: a worker claims a due row by counting the attempt and moving `next_attempt_at` 5 minutes ahead, so a
  crashed worker's row becomes due again and nobody else sends it in the meantime. `Sent` and `Failed` rows have no
  next attempt and are never sent again. `last_error` keeps the last failure, also on a row that finally succeeds.
- **In-app rule:** the in-app channel has no send. Its delivery is inserted `Sent` with `attempts = 1` and
  `sent_at = created_at`; every other default channel is inserted `Pending` with `attempts = 0` and
  `next_attempt_at = created_at`.
- **After-commit rule:** notification and delivery rows are written in the transaction of the change that fired the
  rule. Adapters run only after that commit, outside any transaction, and write only `karu_notification_delivery`.
- A notification is private to `recipient_id`: every list, count, read and mark filters by it. Marking read changes only
  `read_at`, and only while it is null (the first time is kept).
- Registry rows are never deleted; a rule's `renamedFrom` renames its definition row so the notifications keep it.

## Jobs and escalation (change: add-jobs-and-escalation)

Built on SQLite and PostgreSQL (add-jobs-and-escalation, archived 2026-11-14): platform migration 4 (`0004_jobs_and_escalation.sql`, one per provider) adds `karu_job_run` and the escalation columns above.

| Table | Columns | Notes |
| --- | --- | --- |
| `karu_job_run` | `id` PK, `job_name`, `started_at`, `finished_at` NULL, `status`, `error_summary` NULL, `model_commit` | One row per recorded run of a job. `status`: Running, Succeeded, Failed. Checks: `(status = 'Running') = (finished_at IS NULL)`, `status <> 'Succeeded' OR error_summary IS NULL`, `error_summary` at most 1000 characters. Index `ix_karu_job_run_job (job_name, started_at)`. No foreign keys, no soft delete. |

- **Stale rows:** a row left `Running` by a stopped runtime is marked `Failed` at the next startup.
- **Quiet runs:** the platform job `karu.ApprovalEscalation` (every minute) writes no row when it found nothing to do.
- **Escalation:** one transaction per step adds the `Escalation` assignments, the `Escalated` audit entry
  (`actor_kind` `System`) and the `escalated` notification rows; `escalated_at` is set in the same transaction, which is
  why a step escalates once. A step with nobody to add keeps `escalated_at` NULL and is tried again at the next run.
- Not built: a run admin view or API, retention of run rows, a job store shared by several runtimes.

## Command requests (change: add-idempotent-commands)

Platform migration 6 (`0006_command_requests.sql`, one per provider) adds `karu_command_request`.

| Table | Columns | Notes |
| --- | --- | --- |
| `karu_command_request` | `id` PK, `entity_type_id` FK→`karu_entity_type`, `record_key`, `command_name` (*snapshot*), `request_key`, `actor_id` NULL FK→`karu_user`, `input_hash`, `created_at` | One row per successful run of an idempotent command, written in the command's transaction. Unique `(entity_type_id, record_key, command_name, request_key)`. `input_hash` is the SHA-256 (64 hex characters) of the other inputs. `actor_id` is null for a caller who is not a persisted user. Checks: `record_key <> ''`, non-empty `command_name` and `request_key`. Append-only, no soft delete. |

- A repeated request matches on the unique key. It is a replay when `actor_id` and `input_hash` are equal too; otherwise the key was reused (409).
- Not built: retention of old rows (`created_at` allows a purge later).

## Record keys (change: add-record-keys)

Platform migration 7 (`0007_record_keys.sql`, one per provider) replaces the integer record columns with the canonical
record key of ADR-0045, so approvals, audit, notifications and command requests work on records with integer, uuid and
string keys.

| Table | Before | After |
| --- | --- | --- |
| `karu_approval_request` | `record_id BIGINT NOT NULL` | `record_key TEXT NOT NULL` |
| `karu_approval_audit` | `target_record_id BIGINT NULL` | `target_record_key TEXT NULL` |
| `karu_audit_entry` | `record_id BIGINT NOT NULL` | `record_key TEXT NOT NULL` |
| `karu_notification` | `record_id BIGINT NULL` | `record_key TEXT NULL` |
| `karu_command_request` | `record_id BIGINT NOT NULL CHECK (record_id > 0)` | `record_key TEXT NOT NULL CHECK (record_key <> '')` |

- The key column is `text COLLATE "C"` on PostgreSQL and `TEXT` on SQLite. Existing rows get `CAST(record_id AS TEXT)`,
  the canonical text of an integer key.
- Indexes, the pending-request uniqueness, the command request uniqueness and the both-or-neither checks keep their
  names and hold on the key.
- PostgreSQL renames and retypes the columns in place (`ALTER TABLE ... ALTER COLUMN ... TYPE`), which rewrites each
  table under an exclusive lock.
- SQLite rebuilds the five tables (create, copy, drop, rename, re-create indexes). Other platform tables reference three
  of them, so the platform migration run turns foreign keys off before its transaction, runs `PRAGMA
  foreign_key_check` before commit and turns them back on afterwards, also on failure. Only rows of platform tables
  fail the check: a dangling reference in a business or legacy table does not stop startup. The `sqlite_sequence`
  value of each rebuilt table is kept, so ids are not reused.
- PostgreSQL drops the auto-named check `karu_command_request_record_id_check` and adds
  `karu_command_request_record_key_check`, and renames the auto-named unique constraint to
  `karu_command_request_entity_type_id_record_key_command_name_key`; no check, index or constraint mentions `record_id` afterwards.
- The pending-approval query compares the target's key column, cast to text, with `record_key`.

## Transaction rule

The rows for one business change are written in one transaction with the change: for an approval decision that is
the assignment, step and request updates, the `onApproved` or `onRejected` command and its audit entries, and the
notification and delivery rows. A failure rolls back all of it. External deliveries run after commit and update
only `karu_notification_delivery`.
