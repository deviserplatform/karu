## MODIFIED Requirements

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

## ADDED Requirements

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
