# Design: add-commands-and-state-machines

## Context

See proposal.md for the motivation. What exists today (archived changes up to add-ui-overrides):

- The loader validates four files against `schemas/{manifest,app,ui,datasources}.schema.json`
  (`SchemaKeywordTests` expects exactly these 4). It then runs `ModelRules.Apply`, and `MetamodelBuilder` builds an
  immutable `AppModel` plus `UiOverrides`, which is kept apart by `LayerBoundaryTests`.
- `RecordService` (Karu.Data) lists, reads, creates and updates records through `QueryResolver` → `IQueryCompiler`
  → Dapper, on SQLite and PostgreSQL. `FieldRules.Validate(EntityDef, JsonElement)` checks bodies. Platform fields are
  `ReadOnly` and are rejected with `readOnly`.
- `RuntimeHost` serialises the effective UI once (`EffectiveUi.Compute`) and serves it from `/api/metadata`.
  `ApiEndpoints` has no authentication, no delete and no commands.
- The renderer loads `/api/metadata` in an app initializer. It has list, form and detail templates and a filter bar.
  The Playwright smoke suite runs against the real runtime on a copy of `samples/backoffice` (`web/e2e/serve.sh`).
- Spikes used as reference only:
  - The angular-renderer spike: `_actions` per row, computed by the server from `transition.from` and permissions,
    with a 403 on refusal. See FINDINGS Q4 and `spikes/angular-renderer/stub/server.mjs`.
  - The yaml-validator spike: command, stateMachines and permissions schema fragments, transition and role checks in
    `spikes/yaml-validator/src/Karu.Validator/ModelRules.cs`, and the KARU306/307 messages, whose numbers differ here.

Constraints: no new packages (AGENTS.md). The application model never references the UI or infrastructure models.
Loops and branching stay in C#. Every schema change keeps to the keywords that NJsonSchema and the VS Code YAML
extension both enforce (no `const`, `if`/`then`/`else`, ...).

## Goals / Non-Goals

**Goals:**
- One availability rule per action, used both by the server's refusal and by the `_actions` flags, so the two cannot
  drift apart.
- The wave plan in tasks.md works because the metadata, `_actions`, session and error contracts are pinned below.
  That lets backend and renderer groups run in parallel.
- Every wave stays green. The sample switches to roles and identity only in the last group.

**Non-Goals:**
- `rules`, `handler`, `emits`, events (step 5); the `System` role (step 6); views (step 4); OIDC (step 8).
- Children and cascading deletes of child collections. `children` is not built yet, so "deleting a root soft-deletes
  its children" has nothing to act on.
- Restore, purge, optimistic concurrency, bulk actions, and per-field `readonlyWhen`.
- Read permission on referenced entities inside a query (`brand.name` is shown to a user who cannot read Brand). Only
  the root entity of a list, query or lookup is checked.

## Decisions

### D1. Metamodel types

In `Karu.Metamodel` (the application model):
- `AppModel.Roles: IReadOnlyList<string>` (init, default `[]`), and `AppModel.AccessChecks => Roles.Count > 0`.
- `FieldDef` gains an optional constructor parameter `defaultValue` (`string?`), exposed as `Default`, for enum
  fields only. The builder sets `readOnly: true` on state fields.
- `EntityDef` gains init properties, so the existing constructor callers compile unchanged:
  - `StateMachines: IReadOnlyList<StateMachineDef>`
  - `ReadonlyWhen: ConditionDef?`
  - `Permissions: EntityPermissions` (`Read`, `Create`, `Update` and `Delete`, each a role list, empty when absent)
  - `IsStateField(FieldDef)`
- `StateMachineDef(string Field, IReadOnlyList<StateMoves> Moves)` with `StateMoves(string From, IReadOnlyList<string>
  To)`, both in declaration order. `Allows(from, to)`.
- `CommandDef` (Name, Feature, Entity (qualified), Kind, Transition?, AvailableWhen?, Input (`IReadOnlyList<FieldDef>`),
  Sets, Roles), with `QualifiedName`.
  - `CommandKind { Custom, Create, Update, Delete }`, where `Custom` means a transition or sets command.
  - `TransitionDef(string Field, IReadOnlyList<string> From, string To)`.
  - `SetDef(string Field, SetToken Token)`, where `SetToken` is a record with `Kind` (`Input`, `Now` or `User`) and
    `InputName`.
- `FeatureDef.Commands` (init, default `[]`), and `AppModel.Commands`, `FindCommand(feature, name)`.
- `Access` (new, `Karu.Metamodel/Access.cs`): this is the shared lookup that both enforcement (Karu.Data,
  Karu.Runtime) and metadata (Karu.Ui) read, so the two cannot drift apart.
  - `Caller(string? Name, IReadOnlySet<string> Roles)`, with `Caller.Unrestricted`, which is used when access checks
    are off and by `karu ui` without `--user`.
  - `Access.Allows(AppModel, EntityDef, StandardAction, Caller)`, where `StandardAction` is `Read`, `Create`,
    `Update` or `Delete`.
  - `Access.Allows(AppModel, CommandDef, Caller)`. A `kind` command maps to its entity's list.
  - With `!model.AccessChecks`, every call returns true.
  - `Access.ExplicitCommand(AppModel, EntityDef, CommandKind)` returns the entity's `kind` command, or null.
- `ActionConditions` (new, `Karu.Metamodel/ActionConditions.cs`) builds the availability condition of each record
  action as a `ConditionDef` (D8). It returns null when the action has no condition.

In `Karu.Metamodel.Infra` (new namespace, the infrastructure model, kept out of AppModel like `.Ui`):
`IdentityDef(IReadOnlyList<DevUserDef> DevUsers)` and `DevUserDef(string Name, IReadOnlyList<string> Roles)`.
`BuildResult.Identity: IdentityDef?` (init, null without `infra/identity.yaml`). `LayerBoundaryTests` is extended so
that a non-`.Ui`, non-`.Infra` metamodel type that uses an `.Infra` type fails. The existing `DataSourceDef` in
AppModel predates this rule and is left alone.

`UiOverrides`: `FeatureUi.Actions: IReadOnlyList<ActionHintDef>` (init, default `[]`), with
`ActionHintDef(string Command, string? Intent, bool Confirm, bool Hidden)`.

### D2. Schema keywords (exactly these)

- `manifest.schema.json`: `roles`, an array of `^[A-Z][A-Za-z0-9]*$`, `uniqueItems`.
- `app.schema.json`:
  - Move the entity field schema into `definitions.field`, so that `input` reuses it.
  - Field: `default` (`type: string`). The description says "enum fields only".
  - Entity: `readonlyWhen` → `#/definitions/condition`.
  - `stateMachines`: `patternProperties` `^[A-Z][A-Za-z0-9]*\.[a-z][A-Za-z0-9]*$` → an object whose
    `patternProperties` `^[A-Z][A-Za-z0-9]*$` map to an array (`minItems: 1`) of state names. No other keys.
  - `commands`: `patternProperties` PascalCase → `{ on (required, name pattern), kind (enum create, update, delete),
    transition { from, to } (both required), field (camelCase), availableWhen (condition), input (object of
    #/definitions/field keyed camelCase), sets (object keyed camelCase → string pattern
    ^\$(now|user|input\.[a-z][A-Za-z0-9]*)$) }`, with `additionalProperties: false`.
    - `transition.from` is `"type": ["string", "array"]`, with `pattern` (which applies to strings) and `items`
      (which applies to arrays), so it needs no oneOf.
    - The `sets` pattern is a schema error at the value. The rule in D3 gives the friendlier "listing the tokens"
      message for a value that matches the shape but names an unknown input.
  - `permissions`: `patternProperties` PascalCase → `"type": ["array", "object"]`, with `items` (a role pattern) for
    the command form and `properties` read/create/update/delete (role arrays) plus `additionalProperties: false` for
    the entity form. No oneOf.
- `ui.schema.json`: top-level `actions`, `patternProperties` PascalCase → `{ intent (enum primary, neutral, danger),
  confirm (boolean), hidden (boolean) }`, `additionalProperties: false`.
- `identity.schema.json` (new): `{ devIdentity: { users: [ { name: ^[a-z][a-z0-9._-]*$, roles: [role pattern,
  minItems 1] } ], minItems 1 } }`. `devIdentity` is required. No other keys.
  - `SchemaCheck.Identity` is added, the file is embedded, and `SchemaKeywordTests` expects 5 files.
- Each schema file keeps the existing shape: no `$ref` across files.

Unknown-key tests pin what stays out of the schemas: `rules`, `handler` and `emits` on a command; `events`, `contracts`
and `approvals` at the top level; `placement` in a hint; and `provider` in `identity.yaml`.

### D3. Diagnostic codes

The free numbers were checked against `Codes.cs`. Group 1 adds every constant below, with its doc comment, and the new
8xx range to the class summary. That way the rule groups own disjoint files.

| Code | Name | Meaning |
| --- | --- | --- |
| KARU312 | DefaultValue | `default` on a field that is not an enum, or a value that is not one of `values` |
| KARU406 | UiActionUnresolved | an `actions` hint names no command of the feature |
| KARU506 | DuplicateDevUser | two dev users share a name |
| KARU706 | IdentityMissing | `app.yaml` declares roles and `infra/identity.yaml` is missing |
| KARU801 | StateMachineTarget | a state machine key names no entity or field of the feature, or a field that is not an enum |
| KARU802 | StateValue | a state or next state is not a value of the field |
| KARU803 | StateDefault | a state field has no `default` |
| KARU804 | TransitionTarget | a transition on an entity without a state machine, `field` without a machine, or several machines and no `field` |
| KARU805 | MoveNotAllowed | a transition's from → to is not an allowed move |
| KARU806 | MoveWithoutCommand | an allowed move that no command makes |
| KARU807 | CommandShape | a command with none of `transition`/`sets`/`kind`; `kind` with `transition`/`input`/`sets`; `availableWhen` on `kind: create`; two commands of one kind on one entity |
| KARU808 | SetsTarget | a `sets` target that is not a declared field of the entity, or is a state field |
| KARU809 | SetsValue | an unknown token, an undeclared `$input`, a type mismatch, or `$user` without roles |
| KARU810 | PermissionTarget | a permissions key that is no entity or command of the feature, a `kind` command, or the wrong shape |
| KARU811 | UndeclaredRole | a role in permissions or in a dev user that `app.yaml` does not declare |
| KARU812 | CommandWithoutRoles | (warning) roles are declared and a custom command has no permissions entry |

Reused codes: `on` that does not resolve uses KARU310/311; command name casing uses KARU305; a command name that
clashes with an entity, query or page uses KARU505 (widened text); condition paths and values in `availableWhen` and
`readonlyWhen` use KARU320–322; `{ param }` there uses KARU323, with a message saying conditions take no parameters;
input fields use the field rules KARU301–311.

Type compatibility for `$input.x` → a target field:
- same `FieldType`;
- enum: the input's values ⊆ the target's values;
- ref: the same target entity;
- decimal: input scale ≤ target scale and precision ≤ target precision;
- string: input `max` ≤ target `max` when the target has one.

`$now` sets date or datetime fields; `$user` sets string fields.

### D4. Access checks

The user chose this behaviour: deny by default when roles are declared, and access checks off when no roles are
declared.
- `Access` (D1) is the only place that decides. Endpoints call it before touching data.
- The runtime logs `the model declares no roles: access checks are off` as a warning at startup when
  `!AccessChecks`. With checks off, `$user` is refused at load (KARU809), so no command ever needs a missing name.
- An endpoint checks permission before it looks the record up. A caller without permission therefore gets 403 and
  cannot probe which ids exist.
- Rejected: "allow by default" (a forgotten entry opens data) and "always deny" (it breaks every existing fixture and
  model without identity).

### D5. Development identity and session

The user chose a picker with a cookie.
- `Karu.Runtime/DevIdentity.cs` holds an ASP.NET Core `AuthenticationHandler` for scheme `KaruDev`, which is part of
  the shared framework, so no package is needed.
  - It reads the cookie `karu_dev_user` (HttpOnly, SameSite=Strict, Path=/), whose value is the dev user name.
  - When the name is a declared dev user, it builds a `ClaimsPrincipal` with the name and role claims.
  - A `Caller` is derived from `HttpContext.User`. Using standard authentication keeps the OIDC step (step 8) a
    second scheme instead of a rewrite.
- `Karu.Runtime/SessionEndpoints.cs`:
  - `GET /api/session` returns `{ accessChecks, user: { name, roles } | null, devUsers: [{ name, roles }] }`.
  - `POST /api/session` with `{ "user": name }` sets the cookie and returns the same shape. An unknown name is 422
    `unknownUser` on `user`. A model without `devIdentity` gives 404.
  - `DELETE /api/session` clears the cookie and returns 204.
- A gate middleware: with `AccessChecks`, any `/api/*` request except `/api/session` without an authenticated user
  gets 401 `{ errors: [{ field: null, code: "unauthenticated", message: "Sign in to use this application." }] }`.
- Startup in `RuntimeHost.Build`, after `WebApplication.CreateBuilder(args)`:
  - When the identity has dev users and `!builder.Environment.IsDevelopment()`, throw
    `RuntimeStartupException(2, ["infra/identity.yaml declares devIdentity, which is for development only; start the
    runtime with --environment Development (or ASPNETCORE_ENVIRONMENT=Development)"])`.
  - `KARU706` already makes "roles without identity" a load error.
- Risk accepted for development only: the cookie is unsigned, so anyone can pick any dev user. That is the point of a
  dev identity, and it never runs outside Development.

### D6. State fields, defaults and readonlyWhen in RecordService

- `FieldRules` keeps rejecting read-only fields. For a state field the message is `"<Label> changes only through
  commands."`, with code `readOnly`.
- Create: after validation, each state field (and any enum field with a `default` that the body left out) gets its
  `default` before the insert.
- Update leaves state fields out of the written values, so the stored state is kept.
- Update with `readonlyWhen`: inside the update transaction, after the live check, `QueryResolver.Matching(entity,
  [id], ReadonlyWhen)` (D9) counts. When it matches, the result is `UpdateResult` with a new `NotAvailable` error, and
  nothing is written. An explicit `kind: update` command's `availableWhen` is checked the same way, refused when it
  does not match.
- Delete (`RecordService.Delete(entity, id)` → `DeleteResult` with Missing / NotAvailable / Referenced / Deleted), in
  one transaction:
  1. The live check.
  2. The explicit `kind: delete` `availableWhen` check.
  3. A reverse-reference count for every reference field of every entity whose target is this entity
     (`QueryResolver.ReferencedBy`). Live rows only, and a self reference by the same id does not count.
  4. `IWriteBuilder.SoftDelete` with `deleted_at = now` (UTC, truncated to milliseconds).
  The `referenced` message is `"<Entity label> <display> is used by <n> <plural label of the referencing entity>."`,
  with one error per referencing entity, in model order.

### D7. Command engine

`Karu.Data/Commands/CommandService.cs`: `Run(CommandDef, long id, JsonElement input, Caller)` → `CommandResult`
(Record, Errors, Status: Ok, NotFound, NotAvailable, Invalid). The endpoint checks the role first (D4), then:
1. Open a transaction. The record must be live (NotFound otherwise).
2. Validate the input with `FieldRules.ValidateFields(command.Input, body, ownerLabel)`, the field-list overload that
   group 3 adds. An empty body counts as `{}`. Unknown keys get `unknownField`. Reference inputs are live-checked in
   the same transaction. Any error gives Invalid.
3. Availability: `QueryResolver.Matching(entity, [id], ActionConditions.Command(command))`, where the condition is
   `All(field in from, availableWhen)`. No match gives NotAvailable, with the message `"<Command label> is not
   available for <Entity label> <id> in state <current>."`. The current state is read in the same transaction.
4. Build the values:
   - `$input.x` takes the validated input value.
   - `$now` takes `DateTime.UtcNow` truncated to milliseconds (both stores keep the same value; SQLite keeps ms), or
     its UTC date for a date field.
   - `$user` takes the caller's name.
   - The transition `to` value.
   Then validate the values that were set against the target fields' rules (`max` for `$user`) and report errors on
   the target field.
5. Guarded write: `IWriteBuilder.Update(entity, id, values, guard)`, where the guard is `(stateField, fromValues)` and
   renders `AND "<state col>" IN (@g0, ...)`. If 0 rows are affected (a concurrent change), roll back and report
   NotAvailable. The guard protects the transition on PostgreSQL READ COMMITTED; `availableWhen` on other fields is
   checked once in step 3.
6. Commit, read the record back, and return Ok.

Rejected: evaluating conditions in C# memory. That would need a second implementation of the ADR-0002 null and case
rules, which is exactly what ADR-0002 warns about. SQL through the existing compiler gives one semantics on both
dialects.

### D8. Per-record actions (`_actions`)

`Karu.Data/Commands/RecordActions.cs`: `For(EntityDef, IReadOnlyList<long> ids, Caller)` →
`IReadOnlyDictionary<long, IReadOnlyList<string>>`.
- Candidates, in this order: `update`, `delete`, then the custom commands of the entity in feature declaration order.
  A candidate is dropped when `Access` refuses it for the caller's roles.
- The condition per candidate:
  - update: `All(Not(readonlyWhen), explicit update availableWhen)`.
  - delete: the explicit delete `availableWhen`.
  - command: `All(state in from, availableWhen)`.
- No condition means every id. Otherwise run one `QueryResolver.Matching(entity, ids, condition)` and collect the ids
  it returns. A page holds at most 100 ids and an entity has a few actions, so this is a few small indexed queries.
- `delete` is listed without the reference check, which runs only on the delete itself. A count per row and
  referencing field would be too costly for a list. The 409 `referenced` covers it, and the renderer shows the
  message.
- The single-record refusals in D6 and D7 use the same condition builders, so a shown button and a refusal cannot
  disagree. The builders are `ActionConditions.Update(model, entity)`, `ActionConditions.Delete(model, entity)` and
  `ActionConditions.Command(command)` in `Karu.Metamodel/ActionConditions.cs`. They are pure metamodel code that
  group 1 adds, so groups 7 and 8 both consume them without depending on each other.
- The runtime adds `"_actions"` as the last key to each item of `/api/data` lists, `/api/list` rows (by the row's root
  `id`), the GET by id, and the POST, PUT and command responses. It is not added to `/api/query` or lookups. The
  underscore cannot clash with a camelCase field or path.
- `NOT(readonlyWhen)` follows ADR-0002: when readonlyWhen compares a null field, `not` is false, so the record counts
  as read-only. State fields always have a value (default), so the pilot never hits this.

### D9. Query and write building additions (group 3)

- `QueryResolver.Matching(AppModel, EntityDef, IReadOnlyList<long> ids, ConditionDef?, IValueConverter)` returns a
  `ResolvedQuery` that selects root `id`, with `Live(All(id In ids, condition))`. Joins are added for condition paths.
- `QueryResolver.ReferencedBy(EntityDef referencing, FieldDef reference, long id)` returns a count query of live rows
  with fk = id, excluding the row whose own id is `id` when the reference is a self reference.
- `IWriteBuilder.Update(..., guard)` is an optional parameter, so existing callers and the golden file
  `update_product.*.sql` stay unchanged. New golden files: `transition_product.{sqlite,postgresql}.sql`.
- `IWriteBuilder.SoftDelete(EntityDef, long id, object deletedAtStored)` renders `UPDATE ... SET "deleted_at" = @p
  WHERE "id" = @id AND "deleted_at" IS NULL`. New golden files: `soft_delete_product.{sqlite,postgresql}.sql`.
- `FieldRules.ValidateFields(IReadOnlyList<FieldDef>, JsonElement, string ownerLabel)` is the field-list core, and
  `Validate(EntityDef, ...)` calls it.

### D10. Metadata contract (pinned for the parallel renderer groups)

All keys are optional, so today's renderer and today's runtime stay compatible.

```jsonc
// UiField
{ "field": "status", ..., "readOnly": true }            // detail pages: state fields
// UiPage (list and detail)
"recordActions": [
  { "name": "update", "label": { "key": "karu.actions.update", "text": "Edit" } },
  { "name": "delete", "label": { "key": "karu.actions.delete", "text": "Delete" }, "intent": "danger", "confirm": true },
  { "name": "PublishProduct", "label": { "key": "catalogue.commands.PublishProduct", "text": "Publish product" }, "intent": "primary" },
  { "name": "CancelOrder", "label": {...}, "intent": "danger", "confirm": true, "input": [ /* UiField */ ] }
]
// UiPage (detail only)
"stateField": { "field": "status", "values": [ { "value": "Draft", "label": {...} }, ... ] }
// every record and row
"_actions": ["update", "PublishProduct"]
```

- The hints of an explicit `kind` command (for example `DeleteOrder`) apply to the standard action of that kind.
- `confirm` is emitted as given. The renderer always confirms a delete anyway.
- `recordActions` on a list page belong to the query's source entity.
- Session JSON as in D5. Errors: 401 `unauthenticated`, 403 `forbidden` (`"Your roles do not allow <action> on
  <Entity label>."`, where action is read, create, update, delete or the command label), 409 `notAvailable` or
  `referenced`.
- Command URL: `POST /api/command/{feature}/{Command}/{id}`, where `feature` is the folder name taken from
  `EntityDef.Feature` and not lowercased from the qualifier.

`EffectiveUi.Compute(AppModel, UiOverrides, Caller)`. The existing two-argument overload means
`Caller.Unrestricted`, so current callers and goldens keep working.
- It filters pages and navigation by `Read`, and the create page and action by `Create`.
- It adds `recordActions`, `readOnly` and `stateField`.
- It drops state fields from create pages, and drops create sections that are left empty.
- The runtime caches the serialised metadata per sorted role set in a `ConcurrentDictionary<string, string>`, so every
  caller with the same roles gets identical bytes.

### D11. Renderer

- `core/session.ts`: a `SessionService` that `GET`s `/api/session` (404 → access off) before `/api/metadata` in the
  app initializer.
  - With access on and no user, it routes everything to a `SignIn` component that lists `devUsers`.
  - Signing in or switching calls `POST /api/session` and then `location.reload()`, so metadata, routes and the
    caches are rebuilt for the new roles.
  - The header shows the user name, a switch menu and "Sign out".
- `templates/record-actions.ts`: a buttons component.
  - It takes `recordActions`, the record's `_actions` and a placement (row or header).
  - Intent maps to theme classes: primary is filled `bg-primary-600`, neutral is outlined, danger uses
    `bg-danger`/`text-danger` tokens.
  - It runs confirm with a small modal (not `window.confirm`, so that tests can see it) and an input dialog built
    with `form-fields.ts` controls.
  - It posts the command or sends `DELETE`, and emits the result.
- List: buttons per row and card, except `update` (the row itself opens the detail page). After any result, reload
  the page. 403 and 409 messages go in the existing `list-errors` area.
- Detail:
  - Header buttons. After a command, show the returned record.
  - After a delete, go to the list page.
  - When `_actions` exists without `update`, all controls are disabled and Save is hidden.
  - `readOnly` fields are disabled and left out of `updatePayload`.
  - The `stateField` progress is an ordered list with `aria-current="step"`.
- Compatibility: rows and records without `_actions` show no action buttons and keep editing enabled. Pages without
  `recordActions` show none.

### D12. CLI

`karu ui <folder> [feature] [--user <name>]`.
- With `--user`, it builds the `Caller` from `BuildResult.Identity`. An unknown name, or a model without identity,
  exits 2 with an error naming the user and listing the dev users.
- Without `--user`, it uses `Caller.Unrestricted`.

### D13. Sample (last group)

- `app.yaml`: `roles: [Sales, Warehouse, Support, Manager, Finance, Admin]`.
- `catalogue.app.yaml`:
  - `status` gains `default: Draft` and keeps `required: true`.
  - Product gains `readonlyWhen: { status: Discontinued }`.
  - `stateMachines: Product.status { Draft: [Active], Active: [Discontinued] }`.
  - Commands `PublishProduct` and `DiscontinueProduct` (Draft → Active and Active → Discontinued).
  - Permissions as in the pilot draft, plus `delete: [Admin]` on Brand and Category, so that the "referenced" refusal
    can be shown end to end. The pilot draft is updated to match.
- `catalogue.ui.yaml` gains `actions: { PublishProduct: { intent: primary }, DiscontinueProduct: { intent: danger,
  confirm: true } }`.
- `infra/identity.yaml` holds the pilot's six dev users.
- No storage change. The snapshot does not record `default` or read-only, so the sample's migrations stay as they
  are. Group 14 checks this with `karu migrations add`, which must report no changes.

### Cross-dialect parity hazards (each has a test)

| Hazard | Where | Test |
| --- | --- | --- |
| Null in conditions (`ne`, `not`) | `availableWhen`, `NOT readonlyWhen` | group 8 parity test on SQLite and PostgreSQL: a null optional field |
| ASCII case folding, non-ASCII | `startsWith`/`contains` in `availableWhen` | commands spec scenario "Condition on a nullable text field", groups 8 and 12 |
| Datetime precision | `$now`, `deletedAt` | groups 7 and 8: the value reads back equal on both, ms truncation |
| Transition race | guarded update | group 3 golden SQL with `IN` guard; group 8 test where the guard misses → NotAvailable |
| Identifier case | `id IN (...)` in Matching | the golden SQL of `Matching` on both dialects |

## Risks / Trade-offs

- [Many existing tests assert the exact keys of items, and `_actions` adds one] → Group 12 owns `Karu.Runtime.Tests`
  and updates those assertions in the same group. The list in tasks names the files.
- [Sample-based tests post `status`] → Only group 14 switches the sample, and it fixes every sample-based create and
  update body. `grep -rn '"status"' tests web/e2e` is part of its task.
- [The runtime must run in Development for the sample] → `serve.sh` passes `--environment Development`.
  `src/Karu.Runtime/README.md` documents it, and the startup error says how.
- [A metadata cache per role set grows with distinct role sets] → Dev identity has at most a handful. Revisit with
  OIDC.
- [`delete` is shown in `_actions` but may still be refused as referenced] → This is accepted, and the 409 message is
  shown. A count per row would cost a query per referencing field per row.
- [Delete and a concurrent insert that references the record can race] → This is accepted in the MVP. A later change
  can add foreign keys or a locking read.
- [`availableWhen` on non-state fields can race on PostgreSQL] → The transition itself is guarded. Other conditions
  are checked once per transaction, and stronger isolation is left for later.
- [Unsigned dev cookie] → Development only, and it is refused elsewhere (D5).

## Migration Plan

- No database change: no new migration, no snapshot change and no dev-database recreation.
- Developer steps after group 14:
  - Start the runtime with `--environment Development` (or `ASPNETCORE_ENVIRONMENT=Development`).
  - Sign in through the picker, or `POST /api/session`.
  - API scripts must drop `status` from Product create and update bodies, and change state with `POST
    /api/command/...`.
- Rollback: revert the change. The data stays valid because no storage changed.

## Open Questions

- Which role an unauthenticated health check or the static files need. Today only `/api/*` is gated, and static files
  stay public. This can be settled with OIDC.
