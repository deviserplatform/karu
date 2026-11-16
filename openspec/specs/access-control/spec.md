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
A feature's `permissions` SHALL map an entity of the feature to `{ read, create, update, delete }` role lists, and a
command or a sql query of the feature to a role list. Every ordinary role MUST be declared in `app.yaml`; the sole
reserved exception is `[System]` on a custom command. An entry for an unknown element, a YAML query, a `kind` command,
or of the wrong shape MUST be an error.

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

#### Scenario: Entry for a sql query
- **GIVEN** a sql query `BrandSummary` and `permissions: { BrandSummary: [Manager] }`
- **WHEN** the model is loaded
- **THEN** loading succeeds, and `permissions: { BrandSummary: { read: [Manager] } }` instead fails at `BrandSummary` saying a sql query takes a role list

#### Scenario: Entry for a YAML query
- **GIVEN** `permissions: { AllProducts: [Manager] }`
- **WHEN** the model is loaded
- **THEN** loading fails at `AllProducts` saying a YAML query is read with the read list of its source entity

#### Scenario: System on a sql query
- **GIVEN** `permissions: { BrandSummary: [System] }`
- **WHEN** the model is loaded
- **THEN** loading fails at `System` saying System runs no sql queries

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
`infra/identity.yaml` MAY declare `devIdentity.users`, each with a unique `name` and declared `roles`, and MAY declare
a `provider`. A model that declares roles MUST have this file with at least one of the two. The runtime MUST refuse to
start, with exit code 2, when it declares `devIdentity` and the environment is not Development.

#### Scenario: Roles without identity
- **GIVEN** `app.yaml` declares roles and there is no `infra/identity.yaml`
- **WHEN** the model is loaded
- **THEN** loading fails with an error naming `infra/identity.yaml`

#### Scenario: Refused in production
- **GIVEN** the pilot model with `devIdentity`
- **WHEN** the runtime starts in the Production environment
- **THEN** it prints that the development identity is refused outside Development and exits 2

#### Scenario: OIDC provider not supported yet
- **GIVEN** `infra/identity.yaml` that declares `provider: { kind: saml, ... }` with otherwise valid keys
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `kind` listing the allowed value `oidc`

#### Scenario: Identity file with neither
- **GIVEN** `infra/identity.yaml` holding the empty map `{}`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU706 at the file: "infra/identity.yaml declares neither devIdentity nor provider; declare at least one."

### Requirement: Session endpoints
`GET /api/session` SHALL return `{ accessChecks, identity, user, devUsers }`: `identity` is `dev`, `oidc` or null,
`user` is `{ name, roles }` or null, and `devUsers` is empty unless the dev identity runs. `POST /api/session` with
`{ "user": <name> }` SHALL sign that dev user in with an HttpOnly cookie and return the same shape. `DELETE /api/session`
SHALL sign out. An unknown name MUST be 422 on `user`.

#### Scenario: Sign in
- **GIVEN** the pilot model in Development
- **WHEN** a client posts `{ "user": "manager.dev" }` to `/api/session`
- **THEN** the response is 200 with `"identity":"dev"` and `user` `{ "name": "manager.dev", "roles": ["Manager", "Sales"] }`, and a following `GET /api/session` with the returned cookie gives the same user

#### Scenario: Unknown dev user
- **WHEN** a client posts `{ "user": "boss.dev" }` to `/api/session`
- **THEN** the response is 422 with code `unknownUser` on `user`

#### Scenario: Access checks off
- **GIVEN** a model without roles
- **WHEN** a client sends `GET /api/session`
- **THEN** the response is `{ "accessChecks": false, "identity": null, "user": null, "devUsers": [] }`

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
Approval list and decision endpoints MUST require a signed-in persisted identity even if ordinary access checks are disabled. Approval eligibility MUST use the roles stored at the user's latest sign-in rather than trust roles asserted by a client or read the identity configuration.

#### Scenario: No-role mode does not bypass assignment ownership
- **GIVEN** ordinary access checks are off and no user is authenticated
- **WHEN** GET /api/approvals/pending or a decision is requested
- **THEN** it returns 401 unauthenticated rather than treating an unrestricted caller as a platform approver

#### Scenario: Configuration is read at sign-in only
- **GIVEN** manager.dev signed in while `infra/identity.yaml` gave it Sales only, then the file gives it Manager and Sales and the runtime restarts
- **WHEN** a product is created before and after manager.dev signs in again
- **THEN** the first product's ManagerReview step has no assignment for manager.dev and the second one has

### Requirement: Dev sign-in stores roles
A successful `POST /api/session` MUST persist the platform user and replace its stored roles with the dev user's
configured roles, in one transaction, before issuing its cookie, without changing the session JSON shape. With the
provider running `POST /api/session` MUST be 404.

#### Scenario: Roles stored at dev sign-in
- **GIVEN** the sample in Development with the dev identity
- **WHEN** admin.dev signs in
- **THEN** `karu_user_role` holds Admin and Manager for subject `dev:admin.dev`

#### Scenario: Dev sign-in with the provider running
- **GIVEN** the sample started with `--identity oidc`
- **WHEN** a client posts `{ "user": "manager.dev" }` to `/api/session`
- **THEN** the response is 404 `notFound` and no cookie is set

### Requirement: SQL query permission on the API
`GET /api/query/{feature}/{Query}` and `GET /api/list/{feature}/{Page}` for a sql query SHALL answer 403 `forbidden`
unless the caller holds a role of the query's entry, checked after the 404 and before any parameter is parsed or SQL
runs. The entities in `reads` grant nothing: their read lists are not consulted.

#### Scenario: Read on the entities is not enough
- **GIVEN** sales.dev, who may read Product and Brand, and `BrandSummary: [Manager]`
- **WHEN** sales.dev sends `GET /api/list/catalogue/BrandSummaryReport?p.minPrice=bad`
- **THEN** the response is 403 with code `forbidden` naming `Brand summary`, not 422

#### Scenario: Role without entity read
- **GIVEN** a code-built model where role Analyst may read nothing and `Report: [Analyst]`
- **WHEN** an Analyst caller requests the report
- **THEN** the response is 200
