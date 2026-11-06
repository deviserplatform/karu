# access-control Specification

## Purpose
Who may do what: roles declared in the manifest, permissions per entity and command (deny-by-default), the
development-only identity that signs a user in, and how the API answers callers without a user or a permission.

## Requirements

### Requirement: Roles in the manifest
`app.yaml` MAY declare `roles`, a list of unique PascalCase names. Declaring roles SHALL turn access checks on. A model
that declares no roles SHALL run with access checks off, every caller allowed ordinary actions except platform-only System commands, and the runtime MUST log a
warning saying so at startup.

#### Scenario: Pilot roles
- **GIVEN** `roles: [Sales, Warehouse, Support, Manager, Finance, Admin]`
- **WHEN** the model is loaded
- **THEN** loading succeeds and the metamodel lists the six roles in that order

#### Scenario: No roles
- **GIVEN** a model without `roles`
- **WHEN** the runtime starts
- **THEN** it logs a warning that access checks are off, and a client without a session can list and create records

### Requirement: Permission entries
A feature's `permissions` SHALL map an entity of the feature to `{ read, create, update, delete }` role lists and a
command of the feature to a role list. Every ordinary role MUST be declared in `app.yaml`; the sole reserved exception is `[System]` on a custom command. An entry for an unknown element, a
`kind` command, or of the wrong shape MUST be an error.

#### Scenario: Undeclared role
- **GIVEN** `permissions: { Product: { read: [Sales, Buyer] } }` and no role `Buyer`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Buyer` listing the declared roles

#### Scenario: Entry for a standard command
- **GIVEN** a command `DeleteOrder` with `kind: delete` and `permissions: { DeleteOrder: [Admin] }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `DeleteOrder` saying it uses the `delete` entry of `Order`

#### Scenario: List for an entity
- **GIVEN** `permissions: { Product: [Manager] }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Product` saying an entity takes `{ read, create, update, delete }`

#### Scenario: Command nobody may run
- **GIVEN** roles are declared and command `PublishProduct` has no permissions entry
- **WHEN** the model is loaded
- **THEN** loading succeeds with a warning at `PublishProduct` saying no role may run it

### Requirement: Deny by default
System-only commands MUST be denied to every user caller regardless of roles or unrestricted access. With access checks on, a caller SHALL be allowed an entity's read, create, update or delete only when one of the
caller's roles is in that entity's list, and a command only when one of them is in the command's list. A missing entry
or list MUST allow no one. Explicit standard commands use their entity's lists.

#### Scenario: Missing delete list
- **GIVEN** `permissions: { Brand: { read: [Sales, Manager], create: [Manager], update: [Manager] } }`
- **WHEN** a caller with every declared role deletes a brand
- **THEN** the response is 403 with code `forbidden`

### Requirement: Permissions enforced on the API
Every data, record, list-page, named-query and lookup endpoint SHALL check the caller's permission before it reads or
writes: list, read, query and lookup need `read` on the entity (a query's or list page's source entity, a lookup's
target), create needs `create`, update `update`, delete `delete`, and a command its own list.

#### Scenario: Warehouse may not edit
- **GIVEN** a caller with role Warehouse and product 7
- **WHEN** the caller sends a valid `PUT /api/data/catalogue/Product/7`
- **THEN** the response is 403 with code `forbidden` naming `update` and `Product`, and product 7 is unchanged

#### Scenario: Command role
- **GIVEN** a caller with role Sales and a Draft product 7
- **WHEN** the caller posts `PublishProduct` for product 7
- **THEN** the response is 403 with code `forbidden`

#### Scenario: Lookup needs read on the target
- **GIVEN** a caller with role Warehouse, who may read products but not brands
- **WHEN** the caller sends `GET /api/lookup/catalogue/Brand`
- **THEN** the response is 403

### Requirement: Development identity
`infra/identity.yaml` MAY declare `devIdentity.users`, each with a unique `name` and declared `roles`. A model that
declares roles MUST have this file. The runtime MUST refuse to start, with exit code 2, when it declares `devIdentity`
and the environment is not Development.

#### Scenario: Roles without identity
- **GIVEN** `app.yaml` declares roles and there is no `infra/identity.yaml`
- **WHEN** the model is loaded
- **THEN** loading fails with an error naming `infra/identity.yaml`

#### Scenario: Refused in production
- **GIVEN** the pilot model with `devIdentity`
- **WHEN** the runtime starts in the Production environment
- **THEN** it prints that the development identity is refused outside Development and exits 2

#### Scenario: OIDC provider not supported yet
- **GIVEN** `infra/identity.yaml` that declares `provider: { kind: oidc }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `provider` listing the allowed key `devIdentity`

### Requirement: Session endpoints
`GET /api/session` SHALL return `{ accessChecks, user, devUsers }`, where `user` is `{ name, roles }` or null.
`POST /api/session` with `{ "user": <name> }` SHALL sign that dev user in with an HttpOnly cookie and return the same
shape. `DELETE /api/session` SHALL sign out. An unknown name MUST be 422 on `user`. Successful sign-in MUST persist the platform user before issuing its cookie, without changing the session JSON shape.

#### Scenario: Sign in
- **GIVEN** the pilot model in Development
- **WHEN** a client posts `{ "user": "manager.dev" }` to `/api/session`
- **THEN** the response is 200 with `user` `{ "name": "manager.dev", "roles": ["Manager", "Sales"] }`, and a following `GET /api/session` with the returned cookie gives the same user

#### Scenario: Unknown dev user
- **WHEN** a client posts `{ "user": "boss.dev" }` to `/api/session`
- **THEN** the response is 422 with code `unknownUser` on `user`

#### Scenario: Access checks off
- **GIVEN** a model without roles
- **WHEN** a client sends `GET /api/session`
- **THEN** the response is `{ "accessChecks": false, "user": null, "devUsers": [] }`

### Requirement: Callers without a user
With access checks on, every `/api` request other than the session endpoints SHALL be answered 401 with code
`unauthenticated` when no user is signed in, including `/api/metadata`.

#### Scenario: No session
- **GIVEN** the pilot model in Development
- **WHEN** a client without a session cookie sends `GET /api/data/catalogue/Product`
- **THEN** the response is 401 with `{ "field": null, "code": "unauthenticated" }`

### Requirement: System is a platform permission
System SHALL be reserved and accepted only as the sole token [System] on a custom command. It MUST NOT be declared as an application role, granted to a dev user, mixed with user roles or used in entity CRUD permissions. Only a trusted platform execution context may run the command; caller names, roles, cookies, bodies and headers MUST NOT create that context.

#### Scenario: Direct execution always forbidden
- **GIVEN** a System-only command and either an Admin session, an unrestricted caller or a model with ordinary access checks off
- **WHEN** a user invokes the command endpoint
- **THEN** it is 403 forbidden, the command does not execute, and the action is absent from user metadata and _actions

#### Scenario: Invalid System declaration
- **GIVEN** System in manifest roles, a dev user's roles, entity permissions, or a command permission list mixed with Manager
- **WHEN** the model loads
- **THEN** it reports a positioned permission diagnostic

#### Scenario: Trusted completion still validates
- **GIVEN** an approval completion invoking a System command
- **WHEN** its rule or handler refuses
- **THEN** platform authorization does not bypass the refusal, and the whole decision rolls back

### Requirement: Approval identity is never anonymous
Approval list and decision endpoints MUST require a signed-in persisted identity even if ordinary access checks are disabled. Approval eligibility MUST use current identity configuration rather than trust stale roles asserted by a client.

#### Scenario: No-role mode does not bypass assignment ownership
- **GIVEN** ordinary access checks are off and no user is authenticated
- **WHEN** GET /api/approvals/pending or a decision is requested
- **THEN** it returns 401 unauthenticated rather than treating an unrestricted caller as a platform approver
