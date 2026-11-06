# Platform tables (design)

Tables the platform owns, apart from the tables of model entities. All names start with `karu_` (a reserved
prefix, see the metamodel naming rule). They back approvals ([ADR-0025](../adr/0025-multi-step-approvals.md)),
notifications ([ADR-0027](../adr/0027-notifications.md)) and the audit trail
([ADR-0018](../adr/0018-cross-cutting-scope.md)). This is a design draft; migrations for them are written with the
change that builds each feature.

## Rules

- **Third normal form.** Every non-key column depends on the key, the whole key and nothing but the key. Each
  repeated string (an entity name, a channel name) lives once in a registry table and is referenced by id.
- **Generic by subject.** A platform row points at a model record as *(definition → entity type, record id)*. The
  record id has no database foreign key, because the target table varies by entity type; the engine checks it.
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
| `karu_entity_type` | `id` PK, `qualified_name` UNIQUE | `Orders.Order`. Registry of model entities that platform rows point at. |

## Approvals

| Table | Columns | Notes |
| --- | --- | --- |
| `karu_approval_definition` | `id` PK, `qualified_name` UNIQUE, `entity_type_id` FK | `Orders.OrderApproval`. Registry from the `approvals:` blocks. |
| `karu_approval_request` | `id` PK, `definition_id` FK, `record_id`, `status`, `model_commit`, `requested_by` FK→user, `requested_at`, `completed_at`, `trigger_field` *(snapshot)*, `trigger_state` *(snapshot)* | One run of an approval on one record. `status`: Pending, Approved, Rejected, Cancelled. UNIQUE `(definition_id, record_id)` WHERE `status = 'Pending'`, so a record has at most one open run per definition. The trigger snapshots support cancellation after the current definition is removed or changed. `model_commit` is the Git commit of the model that started it. |
| `karu_approval_step` | `id` PK, `request_id` FK, `step_no`, `step_name` *(snapshot)*, `rule` *(snapshot)*, `status`, `activated_at`, `completed_at`, `approver_kind` *(snapshot)*, `approver_role` *(nullable snapshot)* | UNIQUE `(request_id, step_no)`. `status`: Waiting, Active, Approved, Skipped, Cancelled. `rule`: any, all or atLeast n. Role sources have a nonempty role; Resolver sources have a null role. |
| `karu_approval_assignment` | `id` PK, `step_id` FK, `approver_id` FK→user, `status`, `comment`, `decided_at` | The approval decision assignment: one per approver and step. UNIQUE `(step_id, approver_id)`. `status`: Pending, Approved, Rejected, Cancelled. |
| `karu_approval_audit` | `id` PK, `request_id` FK, `assignment_id` FK NULL, `action`, `actor_id` FK NULL, `actor_kind`, `command_name` NULL, `target_entity_type_id` FK NULL, `target_record_id` NULL, `comment` NULL, `request_model_commit`, `execution_model_commit`, `occurred_at` | Append-only scoped approval audit. Action and actor kind are checked closed sets; target ID fields are both null or both present. No credentials or arbitrary record/input payloads. |

Reading it: "what is waiting for me" is `assignment` where `approver_id` is me and `status = Pending` and its step is
Active; "approvals on this record" joins `request` by `(definition_id, record_id)`.

The tables hold no workflow logic. A later workflow engine reuses `karu_user`, `karu_entity_type` and the
registry pattern, and adds its own definition and instance tables, rather than overloading these.

## Platform approvals and audit (change: add-approvals-engine)

The runtime-owned platform migration sequence is separate from `karu_migrations`; it runs only after application migrations have been applied by the operator. `karu_platform_migrations` records each embedded version, resource name, SHA-256 checksum and applied UTC time. Initialization holds one database-scoped lock and transaction across journal creation, checksum/future-version validation, all pending scripts, and the optional registry synchronization callback. SQLite acquires its write reservation before inspecting schema; PostgreSQL holds a transaction advisory lock. A script or callback failure rolls back the complete initialization attempt.

The first platform migration adds the six shared/approval tables plus `karu_approval_audit`. Platform rows have no soft-delete column; generic `record_id` is intentionally not a business-table foreign key. Requests snapshot `trigger_field`/`trigger_state`, and steps snapshot `approver_kind` plus nullable `approver_role`, so pending runs remain interpretable after model changes. Audit is deliberately scoped to approval lifecycle/decision/completion work, not general CRUD. It stores action, actor kind/identity, request and execution model commits, optional comment/command and optional target, never credentials or arbitrary record/input JSON. Request/step/assignment states and rules are constrained in SQL, and partial uniqueness permits historical terminal runs while preventing duplicate pending runs.

Platform reads use neutral allowlisted table/column descriptions compiled through SqlKata; caller data remains bound parameters. Provider-specific generated-ID, insertion and initialization-lock behavior stays behind dialect contracts. This does not alter application migration numbering, snapshots or startup application-migration behavior.

## Notifications

| Table | Columns | Notes |
| --- | --- | --- |
| `karu_notification_channel` | `id` PK, `name` UNIQUE | `inApp`, `log`, later `email`, `teams`, `slack`, `discord`. |
| `karu_notification_definition` | `id` PK, `qualified_name` UNIQUE | `Orders.ApproverAsked`. Registry from the `notifications:` blocks. |
| `karu_notification` | `id` PK, `definition_id` FK, `recipient_id` FK→user, `entity_type_id` FK NULL, `record_id` NULL, `message_key` *(snapshot)*, `message_text` *(snapshot)*, `created_at`, `read_at` NULL | The rendered message is a fact and must not change if the template does. `entity_type_id` and `record_id` are both set or both null (`CHECK`); they are the link to the record. |
| `karu_notification_delivery` | `id` PK, `notification_id` FK, `channel_id` FK, `status`, `attempts`, `last_error`, `sent_at` NULL | UNIQUE `(notification_id, channel_id)`. `status`: Pending, Sent, Failed. The in-app channel is delivered at insert (`Sent`). |

## Transaction rule

The rows for one business change are written in one transaction with the change: for an approval decision that is
the assignment, step and request updates, the `onApproved` or `onRejected` command and its audit entries, and the
notification and delivery rows. A failure rolls back all of it. External deliveries run after commit and update
only `karu_notification_delivery`.
