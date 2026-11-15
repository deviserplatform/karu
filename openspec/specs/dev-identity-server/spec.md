# dev-identity-server Specification

## Purpose
A small OpenID Connect server for development that signs in the `devIdentity` users of a model folder, so the runtime's
provider sign-in can be run and tested locally without a real identity provider.

## Requirements

### Requirement: Development only
The development server SHALL start only in the Development environment (`--environment Development` or
`ASPNETCORE_ENVIRONMENT=Development`). In any other environment it MUST print that it runs in Development only and exit
2 before listening.

#### Scenario: Refused in Production
- **WHEN** the development server starts with `--model samples/backoffice` in Production
- **THEN** it prints `Karu.DevIdentityServer runs in Development only; start it with --environment Development.` and exits 2

### Requirement: Options and the one client
The server SHALL take `--model <folder>` (required), `--client-id` (default `karu-dev`), `--redirect-uri` (default
`http://localhost:5180/signin-oidc`) and ASP.NET Core's `--urls`, and read the client secret from the environment
variable `KARU_OIDC_CLIENT_SECRET`. A missing secret, a model with errors or a model without `devIdentity` users MUST
stop startup with exit 2.

#### Scenario: No secret
- **GIVEN** `KARU_OIDC_CLIENT_SECRET` is unset
- **WHEN** the server starts in Development with `--model samples/backoffice`
- **THEN** it prints `Set KARU_OIDC_CLIENT_SECRET to the client secret the runtime uses.` and exits 2, and no secret value is printed in any case

#### Scenario: Model without dev users
- **GIVEN** a model whose `infra/identity.yaml` declares only a provider
- **WHEN** the server starts in Development
- **THEN** it prints that the model declares no devIdentity users and exits 2

### Requirement: Sign-in page without passwords
An authorization request SHALL show a page listing the model's dev users in file order with their roles, each as a
button, and no password field. Picking a user SHALL complete the authorization request for that user.

#### Scenario: Users listed
- **GIVEN** the server over `samples/backoffice`
- **WHEN** a valid authorization request arrives
- **THEN** the page lists seven buttons starting with `sales.dev`, `manager.dev` shows `Manager, Sales`, and the page has no password input

#### Scenario: Unknown user posted
- **WHEN** the page's form is posted with user `boss.dev`
- **THEN** the page is shown again with `boss.dev is not a development user.` and no code is issued

### Requirement: Authorization code with PKCE only
The server SHALL support only the authorization code flow, MUST require PKCE with method `S256`, and MUST refuse
implicit, hybrid, password and client credentials requests. A code MUST be redeemable only with its code verifier.

#### Scenario: Missing code challenge
- **WHEN** an authorization request has no `code_challenge`
- **THEN** the server answers with OAuth error `invalid_request` and shows no sign-in page

#### Scenario: Wrong code verifier
- **GIVEN** a code issued for a code challenge
- **WHEN** the token request sends another code verifier
- **THEN** the token endpoint answers `invalid_grant`

#### Scenario: Implicit flow refused
- **WHEN** an authorization request has `response_type=id_token`
- **THEN** the server refuses it with `unsupported_response_type`

### Requirement: Client and redirect checked
The server SHALL accept only the configured `client_id`, only the configured redirect URI (exact match) and, at the
token endpoint, only the configured client secret.

#### Scenario: Unknown client
- **WHEN** an authorization request has `client_id=other`
- **THEN** it is refused with `invalid_client` and no redirect to the request's `redirect_uri`

#### Scenario: Other redirect URI
- **WHEN** an authorization request has the configured client and `redirect_uri=http://localhost:5180/elsewhere`
- **THEN** it is refused with `invalid_request` and no redirect

#### Scenario: Wrong client secret
- **WHEN** a token request sends a valid code with a wrong client secret
- **THEN** the token endpoint answers `invalid_client`

### Requirement: Tokens carry the dev user's roles
The ID token SHALL carry `sub` and `name` set to the dev user's name and one `roles` value per role in file order, be
signed with a key published in the discovery document, and name the server's base URL as issuer. Keys SHALL be
generated at start and never written to disk.

#### Scenario: Manager signs in
- **GIVEN** the server over `samples/backoffice`
- **WHEN** manager.dev completes the code flow
- **THEN** the ID token has `sub` and `name` `manager.dev`, `roles` `["Manager", "Sales"]`, and a signature the discovery document's key verifies

#### Scenario: Runtime signs in through the server
- **GIVEN** the runtime over the sample with `--identity oidc` pointed at the server
- **WHEN** manager.dev completes sign-in
- **THEN** `GET /api/session` on the runtime has user `{ "name": "manager.dev", "roles": ["Sales", "Manager"] }` (kept roles follow the declaration order of `app.yaml`; decided during apply) and `"identity":"oidc"`
