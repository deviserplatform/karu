# access-control Specification

## Purpose
Who may do what: roles declared in the manifest, permissions per entity and command (deny-by-default), the
development-only identity that signs a user in, and how the API answers callers without a user or a permission.

## Requirements

### Requirement: Roles in the manifest
`app.yaml` MAY declare `roles`, a list of unique PascalCase names. Declaring roles SHALL turn access checks on. A model
that declares no roles SHALL run with access checks off, every caller allowed everything, and the runtime MUST log a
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
command of the feature to a role list. Every role MUST be declared in `app.yaml`. An entry for an unknown element, a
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
With access checks on, a caller SHALL be allowed an entity's read, create, update or delete only when one of the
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
shape. `DELETE /api/session` SHALL sign out. An unknown name MUST be 422 on `user`.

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
