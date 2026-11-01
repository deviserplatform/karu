# Proposal: add-commands-and-state-machines

## Why

Build step 3 of the pilot model (docs/design/pilot-model/README.md, "Suggested build order") is commands and state
machines. Today a record can be created and edited, but it has no lifecycle. Its status is a plain enum that any
update can overwrite. There are no roles, so every caller may do everything. No button runs a command, and nothing
can be deleted. The pilot needs Product to move Draft → Active → Discontinued through named commands, and only for
the roles that may do so. The buttons must follow the record's state and the user's role (ADR-0023, ADR-0024).
Views (step 4), extensions (step 5) and approvals (step 6) build on this.

## What Changes

- The application model gains these keywords, the only ones this change adds to the JSON Schemas:
  - `app.yaml`: `roles` (a list of PascalCase role names).
  - Field: `default`, on enum fields only in this change. It is the value a new record starts with.
  - Entity: `readonlyWhen`, an ADR-0002 condition. While it is true, a plain update is refused. Commands still run.
  - `stateMachines`: keyed `Entity.field`, mapping each state to its allowed next states. The field must be an enum
    with a `default`.
  - `commands`: `on`, `transition` (`from` is one state or a list, plus `to`), `field` (needed when the entity has
    more than one state machine), `availableWhen`, `input` (the field grammar), and `sets`. `sets` takes exactly the
    tokens `$input.<name>`, `$now` and `$user`, which answers pilot-model question 5. `kind: create | update | delete`
    is the explicit form of a standard command, so that it can carry `availableWhen`.
  - `permissions`: per entity `{ read, create, update, delete }` role lists; per command a role list.
  `rules`, `handler`, `emits`, `events`, `contracts`, `ports`, `approvals` and `notifications` stay out of the schema
  until their own changes. Using one now is an unknown-key error.
- The UI file gains `actions:`, hints by command: `intent` (`primary`, `neutral`, `danger`), `confirm` and `hidden`.
  `placement` stays out, because no placement values are defined yet.
- The infrastructure model gains an optional `infra/identity.yaml` with `devIdentity.users` (name and roles), with a
  new editor schema `schemas/identity.schema.json`. `provider` (OIDC, ADR-0012) stays out until build step 8.
- The validator checks state machines and commands against each other in both directions:
  - Every command transition must be an allowed move.
  - Every allowed move must have at least one command.
  - State values, `sets` targets and tokens, `kind` shapes and conditions must be valid.
  - Every role a permission or dev user names must be declared, and every action hint must name a command of its
    feature.
- **Access checks are deny-by-default once `app.yaml` declares `roles`.** An entity or command without a matching
  permission entry is closed to everyone. A model without `roles` runs with access checks off (today's behaviour),
  and the runtime logs a warning saying so. A model with `roles` must have `infra/identity.yaml`.
- Development identity (ADR-0012):
  - The renderer shows a user picker.
  - `POST /api/session` sets a development cookie, `GET /api/session` returns the user and roles, and
    `DELETE /api/session` signs out.
  - With access checks on, every other `/api` call without a user is a 401.
  - The runtime refuses to start with `devIdentity` outside the Development environment.
- State fields change only through commands. On create and update a state field is read-only (422 `readOnly`). A
  new record starts at the field's `default`.
- New endpoints and behaviour of the data API:
  - `POST /api/command/{feature}/{Command}/{id}` runs a command. The checks are: role, live record, input rules,
    state and `availableWhen`. Then the command applies `sets` and the transition in one transaction. It is refused
    with 403 (role), 409 `notAvailable` (state or condition) or 422 (input).
  - `DELETE /api/data/{feature}/{Entity}/{id}` soft-deletes (sets `deletedAt`). It is refused with 409 `referenced`
    while live records still reference the record.
  - Every data endpoint checks the caller's permissions (403 `forbidden`).
  - Every record and list row returned by the data, record, list-page, create, update and command endpoints carries
    `_actions`: the names of the actions that this record's state, the caller's roles and the conditions allow now
    (`update`, `delete` and command names).
- Metadata becomes per user:
  - Pages and navigation items whose entity the user may not read are left out.
  - The create action appears only with create permission.
  - Pages list `recordActions` (label, hints, input fields) for the actions the user's roles allow.
  - State fields are marked `readOnly`, and detail pages carry `stateField` for a progress bar.
  - Create pages leave state fields out.
  - `karu ui` gains `--user <name>`.
- Renderer: a sign-in page and user switch; row and header buttons from `_actions`; confirm for `confirm` hints and
  every delete; an input dialog for commands with `input`; read-only detail pages when `update` is not allowed;
  read-only state fields; a state progress bar.
- Sample: the catalogue gets `roles`, permissions, the Product lifecycle (`PublishProduct`, `DiscontinueProduct`),
  `readonlyWhen` on Discontinued products, action hints and `infra/identity.yaml` with the pilot's six dev users.
  It needs no storage change: no migration, no snapshot change and no dev-database recreation.
- **BREAKING** (API clients and sample-based tests): a client that posts or puts `status` for the sample's Product
  now gets 422 `readOnly`, and once the sample declares roles every API call needs a dev session. A client or test
  must drop the state field from its bodies and sign in first (`POST /api/session`). The runtime must run in the
  Development environment (`--environment Development`) to serve the sample.
- No new NuGet or npm package. Development sign-in uses ASP.NET Core authentication from the shared framework.

Out of scope, for later changes: `rules`, `handler`, `emits`, events and subscribers (step 5); the `System` role and
approval-run commands (step 6); views (step 4); OIDC sign-in (step 8); `placement` hints; children and cascading
deletes of child collections; restore; bulk actions; optimistic concurrency on update.

## Capabilities

### New Capabilities

- `commands`: state machines and commands in the application model, their load-time checks, the command endpoint,
  state fields, `sets` tokens, `availableWhen`, `readonlyWhen`, explicit standard commands and per-record actions.
- `access-control`: roles, permissions (deny-by-default), the development identity and session endpoints, and how
  the API answers callers without a user or without permission.

### Modified Capabilities

- `model-loading`: the model layout accepts the optional `infra/identity.yaml`, and field declarations accept
  `default`.
- `metamodel`: commands, state machines, permissions and roles in the application metamodel; the identity kept
  apart from it, like the UI overrides.
- `data-api`: the error shape covers 401, 403 and 409; delete; per-record `_actions`; state fields read-only on
  create and update; `readonlyWhen` on update.
- `soft-delete`: deleting sets `deletedAt` and keeps the row.
- `ui-overrides`: the UI file accepts `actions` hints, each naming a command of its feature.
- `ui-metadata`: metadata for the signed-in user, `recordActions`, `readOnly`, `stateField`, create pages without
  state fields, and `karu ui --user`.
- `web-renderer`: sign-in and user switch, action buttons, confirm and input dialogs, read-only records and fields,
  the state progress bar, and a PUT without read-only fields.

## Impact

- Models touched: application (roles, field `default`, `readonlyWhen`, `stateMachines`, `commands`, `permissions`),
  UI (`actions` hints) and infrastructure (`infra/identity.yaml`).
- Design decisions relied on: ADR-0002 (conditions), ADR-0007 (computed UI, `karu ui`), ADR-0009 (domain in the
  application model), ADR-0012 (development identity), ADR-0015 (references by name), ADR-0018 (label keys),
  ADR-0021 (same results on every dialect), ADR-0022 (soft delete), ADR-0023 (standard commands, transitions on
  commands, server-enforced conditions) and ADR-0024 (buttons by state and role, hints only).
- Code: `schemas/` (manifest, app and ui extended; identity new), `Karu.Metamodel` (command, state machine,
  permission and access types; `Infra` identity types), `Karu.Model` (loader, builder, rules, codes), `Karu.Data`
  (command engine, availability, guarded update, soft delete, reverse-reference check), `Karu.Ui` (per-user
  metadata), `Karu.Runtime` (dev authentication, session, enforcement, command and delete endpoints), `Karu.Cli`
  (`ui --user`), `web/` (session, buttons, dialogs), `samples/backoffice`.
- APIs: new `/api/session`, `/api/command/...` and `DELETE /api/data/...`; new 401, 403 and 409 errors; `_actions`
  on records and rows; per-user `/api/metadata`.
- Docs: pilot-model README ("Built in" column, question 5), design plan build-status row, runtime README.
