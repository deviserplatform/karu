# identity-provider Specification

## Purpose
Lets users sign in through the application's own OpenID Connect provider, with a server-side cookie session, roles
taken from the provider's claims and kept only when the model declares them, and the development identity kept to
Development.

## Requirements

### Requirement: Provider declaration
`infra/identity.yaml` MAY declare `provider` with `kind: oidc`, `authority`, `clientId`, `clientSecret`, optional
`scopes` (default `[openid, profile]`), `rolesClaim` (default `roles`), `nameClaim` (default `name`) and `claimMapping`.
`authority` and `clientId` MUST be `{ setting }` or `{ secret }` lookups and `clientSecret` MUST be a `{ secret }`
lookup; literal values MUST be refused. `scopes` MUST include `openid` and MUST NOT repeat a scope.

#### Scenario: Provider loads with defaults
- **GIVEN** a provider with `authority: { setting: "Identity:Authority" }`, `clientId: { setting: "Identity:ClientId" }` and `clientSecret: { secret: KARU_OIDC_CLIENT_SECRET }` only
- **WHEN** the model is loaded
- **THEN** loading succeeds and the provider has scopes `openid` and `profile`, roles claim `roles`, name claim `name` and no claim mapping

#### Scenario: Literal client secret
- **GIVEN** a provider with `clientSecret: s3cr3t`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `clientSecret` saying it takes `{ secret: NAME }`, and the message does not contain `s3cr3t`

#### Scenario: Client secret from configuration
- **GIVEN** a provider with `clientSecret: { setting: "Identity:ClientSecret" }`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `clientSecret` naming the allowed key `secret`

#### Scenario: Scopes without openid
- **GIVEN** a provider with `scopes: [profile, email]`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU712 at `scopes`: "scopes must include openid; add openid to the list."

#### Scenario: Repeated scope
- **GIVEN** a provider with `scopes: [openid, email, email]`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU712 at the second `email`

### Requirement: Which identity runs in Development
In Development the runtime SHALL run one identity, chosen by `--identity dev|oidc` or `KARU_IDENTITY`, the argument
first. Without a choice it SHALL run `dev` when `devIdentity` is declared, otherwise `oidc` when `provider` is. A choice
the model does not declare, or another value, MUST stop startup with exit 2. Only the running identity's endpoints and
schemes SHALL exist.

#### Scenario: Default is the dev identity
- **GIVEN** the sample, which declares `devIdentity` and `provider`
- **WHEN** the runtime starts in Development without `--identity`
- **THEN** `GET /api/session` has `"identity":"dev"` and lists the dev users, and `/auth/sign-in` is not mapped (404 without a web root)

#### Scenario: Provider selected
- **GIVEN** the sample with its provider settings and secret set
- **WHEN** the runtime starts in Development with `--identity oidc`
- **THEN** `GET /api/session` has `"identity":"oidc"` and `"devUsers":[]`, and `POST /api/session` is 404

#### Scenario: Undeclared choice
- **GIVEN** a model with `devIdentity` and no `provider`
- **WHEN** the runtime starts in Development with `KARU_IDENTITY=oidc`
- **THEN** it prints `--identity oidc needs a provider in infra/identity.yaml.` and exits 2

#### Scenario: Unknown value
- **WHEN** the runtime starts with `--identity saml`
- **THEN** it prints `--identity takes dev or oidc, not 'saml'.` and exits 2

### Requirement: Only the provider outside Development
Outside Development a model that declares roles MUST declare a provider, which SHALL be the only identity; startup MUST
stop with exit 2 otherwise. `--identity dev` MUST stop startup, and a declared `devIdentity` MUST stop startup as
before. A model without roles MAY start without an identity, with access checks off.

#### Scenario: Roles without a provider in Production
- **GIVEN** a model with roles whose `infra/identity.yaml` declares only `devIdentity` (a file with neither is KARU706 at load)
- **WHEN** the runtime starts in Production
- **THEN** it prints that the development identity is refused outside Development and exits 2

#### Scenario: Both declared in Production
- **GIVEN** the sample, which declares `devIdentity` and `provider`, with the provider values set
- **WHEN** the runtime starts in Production with `--identity oidc`
- **THEN** it prints that the development identity is refused outside Development and exits 2

#### Scenario: Provider in Production
- **GIVEN** a fixture model with roles and only a provider, its settings and secret set
- **WHEN** the runtime starts in Production
- **THEN** it starts, `GET /api/session` has `"identity":"oidc"`, and `POST /api/session` is 404

#### Scenario: Dev identity asked for in Production
- **GIVEN** the same fixture model
- **WHEN** the runtime starts in Production with `--identity dev`
- **THEN** it prints `--identity dev runs in Development only.` and exits 2

### Requirement: Provider settings at startup
When the provider runs, startup SHALL resolve `authority`, `clientId` and `clientSecret` like connector settings
(configuration, environment, and in Development the user secrets store for secrets). A missing value MUST stop startup
with exit 2 and KARU709 at the lookup in `infra/identity.yaml`, naming the key and never a value. When the dev
identity runs, the provider's values MUST NOT be read.

#### Scenario: Missing secret
- **GIVEN** the sample started with `--identity oidc`, `Identity__Authority` and `Identity__ClientId` set and `KARU_OIDC_CLIENT_SECRET` unset
- **WHEN** the runtime starts
- **THEN** it exits 2 with KARU709 at `clientSecret` in `infra/identity.yaml` naming `KARU_OIDC_CLIENT_SECRET`

#### Scenario: Dev identity needs no provider values
- **GIVEN** the sample with no provider value set
- **WHEN** the runtime starts in Development with the dev identity
- **THEN** it starts without a KARU709 diagnostic

#### Scenario: Values never printed
- **GIVEN** the provider running with client secret `sk-test-123`
- **WHEN** startup, a sign-in, a failed sign-in and an API error are logged
- **THEN** no log line, response body or header contains `sk-test-123`

### Requirement: Authorization code flow with PKCE
`GET /auth/sign-in` SHALL redirect to the provider's authorization endpoint with `response_type=code`, a
`code_challenge` with method `S256`, the configured scopes, a `state` and `redirect_uri` `<origin>/signin-oidc`. The
callback SHALL redeem the code with the code verifier and the client secret at the token endpoint and validate the ID
token's signature, issuer, audience and nonce.

#### Scenario: Challenge parameters
- **GIVEN** the provider running with a known authorization endpoint
- **WHEN** a client without a session sends `GET /auth/sign-in?returnUrl=%2Fcatalogue%2Fproduct`
- **THEN** the response is 302 to that endpoint with `response_type=code`, `code_challenge_method=S256`, a nonempty `code_challenge`, `scope=openid profile` and `redirect_uri` ending `/signin-oidc`

#### Scenario: Code redeemed
- **GIVEN** the development server as provider
- **WHEN** the callback receives a code
- **THEN** the runtime sends the code, the code verifier and the client secret to the token endpoint and signs the user in only after the ID token validates

### Requirement: Tokens never reach the browser
The runtime SHALL NOT send an access, ID or refresh token to the browser in a cookie, header or body, and SHALL NOT
keep tokens after sign-in. The session cookie `karu_session` SHALL be HttpOnly, SameSite=Lax, Secure outside
Development, and hold only a key to a server-side session; tokens MUST NOT be logged.

#### Scenario: Nothing token-like in the browser
- **GIVEN** a completed sign-in through the development server
- **WHEN** the test reads every cookie the runtime set and the bodies of `GET /api/session` and `GET /api/metadata`
- **THEN** none holds the ID token, the access token or a JWT, and the session cookie is HttpOnly

#### Scenario: Restart ends sessions
- **GIVEN** a signed-in provider session
- **WHEN** the runtime restarts and the same cookie calls `GET /api/data/catalogue/Product`
- **THEN** the response is 401 `unauthenticated`

### Requirement: Local return URL
After sign-in the runtime SHALL redirect to `returnUrl` only when it is a local path: it starts with one `/`, is not
`//` or `/\` followed by anything, and has no scheme or control character. Any other value, or none, MUST become `/`.

#### Scenario: Local path kept
- **WHEN** sign-in starts with `returnUrl=%2Fcatalogue%2Fproduct%2F3` and completes
- **THEN** the browser is sent to `/catalogue/product/3`

#### Scenario: Open redirect refused
- **WHEN** sign-in starts with `returnUrl` `https://evil.example/`, `//evil.example/`, `/\evil.example/` or `javascript:alert(1)` and completes
- **THEN** the browser is sent to `/` in each case

### Requirement: Session required for the API
With the provider running and access checks on, every `/api` request other than `/api/session` without a valid session
SHALL be 401 `unauthenticated`, never a redirect. `/auth/sign-in` and `/signin-oidc` SHALL be the only sign-in paths.

#### Scenario: No session
- **GIVEN** the provider running
- **WHEN** a client without a session sends `GET /api/metadata`
- **THEN** the response is 401 with code `unauthenticated` and no `Location` header

#### Scenario: Expired session
- **GIVEN** a provider session older than its 8-hour idle lifetime
- **WHEN** it calls `GET /api/data/catalogue/Product`
- **THEN** the response is 401 `unauthenticated`

### Requirement: Sign-out ends the session
`DELETE /api/session` with a provider session SHALL remove the server-side session and delete the cookie, answering
204. A copy of the old cookie MUST be refused afterwards. The provider's own session is not ended.

#### Scenario: Replayed cookie after sign-out
- **GIVEN** a provider session whose cookie the test has copied
- **WHEN** the client signs out and the copy then calls `GET /api/session` and `GET /api/data/catalogue/Product`
- **THEN** the session has `"user":null` and the data call is 401

### Requirement: Antiforgery on unsafe calls
With the provider running, `GET /api/session` SHALL set the JavaScript-readable cookie `XSRF-TOKEN`. Every `POST`,
`PUT`, `PATCH` or `DELETE` to `/api` carrying a provider session MUST send that token in `X-XSRF-TOKEN`, or it is 400
`antiforgery` and nothing runs. The dev identity MUST stay exempt.

#### Scenario: Missing token
- **GIVEN** a provider session
- **WHEN** it posts a Brand without `X-XSRF-TOKEN`
- **THEN** the response is 400 `{ "field": null, "code": "antiforgery", "message": "The request has no valid antiforgery token; reload the page." }` and no Brand exists

#### Scenario: Token from another session
- **GIVEN** two provider sessions A and B
- **WHEN** A posts a Brand with B's `X-XSRF-TOKEN`
- **THEN** the response is 400 `antiforgery`

#### Scenario: Valid token
- **GIVEN** a provider session that read `GET /api/session`
- **WHEN** it posts a Brand with the `XSRF-TOKEN` value in `X-XSRF-TOKEN`
- **THEN** the response is 201

#### Scenario: Dev identity exempt
- **GIVEN** the dev identity in Development and manager.dev signed in
- **WHEN** it posts a Brand without `X-XSRF-TOKEN`
- **THEN** the response is 201

### Requirement: Roles from claims
At sign-in the user's roles SHALL be the ID token's `rolesClaim` values, compared exactly, kept only when declared in
`app.yaml`, in declaration order, without duplicates. `System` and undeclared values MUST be dropped and their names
logged as a warning with the user id. A user with no kept role MAY sign in.

#### Scenario: Undeclared role dropped
- **GIVEN** an ID token with `roles` `["Manager", "Auditor", "manager", "System"]` and declared roles without Auditor
- **WHEN** the user signs in
- **THEN** the session's roles are `["Manager"]`, the stored roles are Manager only, and a warning names `Auditor`, `manager` and `System`

#### Scenario: Other roles claim
- **GIVEN** a provider with `rolesClaim: groups` and an ID token with `groups` `["Sales"]` and `roles` `["Manager"]`
- **WHEN** the user signs in
- **THEN** the session's roles are `["Sales"]`

#### Scenario: No role
- **GIVEN** an ID token without the roles claim
- **WHEN** the user signs in
- **THEN** the sign-in succeeds, the session has no role, and `GET /api/data/catalogue/Product` is 403

### Requirement: Identity adapter
With `claimMapping: <Class>` the runtime SHALL give the adapter the issuer, subject and ID token claims and take the
roles, and optionally the display name and email, it returns instead of the roles claim. The roles MUST be filtered
like claim roles. An adapter that throws MUST fail the sign-in with no session and no stored change.

#### Scenario: Adapter maps groups
- **GIVEN** a fixture adapter mapping group `g-42` to `Manager` and the claim `groups` `["g-42"]`
- **WHEN** the user signs in
- **THEN** the session's and stored roles are `["Manager"]`

#### Scenario: Adapter returns an undeclared role
- **GIVEN** an adapter returning `["Manager", "Root"]`
- **WHEN** the user signs in
- **THEN** the roles are `["Manager"]` and a warning names `Root`

#### Scenario: Adapter throws
- **GIVEN** an adapter that throws
- **WHEN** the user signs in
- **THEN** no session is issued, the browser is sent to `/?signInError=1`, the user row and roles are unchanged, and the log names the adapter class without token values

### Requirement: Identity adapter class
`claimMapping` SHALL name exactly one public, non-abstract class deriving from the SDK's `IdentityAdapter` with a public
parameterless constructor, in the model's extension projects, matched by simple name. Otherwise `karu validate` and
startup MUST report KARU934 at `claimMapping` in `infra/identity.yaml`.

#### Scenario: Missing adapter class
- **GIVEN** `claimMapping: MapGroups` and no such class
- **WHEN** `karu validate` runs
- **THEN** it reports KARU934 at `claimMapping`: "No class MapGroups deriving from IdentityAdapter is in the extension projects."

#### Scenario: Two adapter classes
- **GIVEN** classes named `MapGroups` deriving from `IdentityAdapter` in two extension projects
- **WHEN** `karu validate` runs
- **THEN** it reports KARU934 naming both projects

### Requirement: Provider user persisted at sign-in
A provider sign-in SHALL create or update one `karu_user` with subject `oidc:<iss>|<sub>`, the `nameClaim` value as
display name (the `sub` when missing) and the `email` claim or null, and replace the user's stored roles, in one
transaction that commits before the session exists. A failure MUST issue no session.

#### Scenario: Same person twice
- **GIVEN** a user who signed in once with roles Manager and Sales
- **WHEN** they sign in again and the provider now sends role Sales only
- **THEN** there is still one `karu_user` with that subject, its id and `first_seen_at` unchanged, and its stored roles are Sales only

#### Scenario: Persistence fails
- **GIVEN** the user upsert cannot commit
- **WHEN** a provider sign-in completes at the provider
- **THEN** no session cookie is issued and the browser is sent to `/?signInError=1`

### Requirement: Failed sign-in
When the provider answers with an error, the state or nonce does not match, or the ID token does not validate, the
runtime SHALL issue no session, log the failure without token or secret values, and send the browser to
`/?signInError=1`.

#### Scenario: Provider error
- **WHEN** the callback receives `error=access_denied`
- **THEN** the browser is sent to `/?signInError=1` and `GET /api/session` has `"user":null`

### Requirement: Provider-neutral runtime
The runtime SHALL contain nothing specific to one provider: it reads the provider only from `infra/identity.yaml`
and the provider's discovery document. No project but the development server's own tests MAY reference the
development server.

#### Scenario: Boundary
- **WHEN** the backend tests read every project file of the solution
- **THEN** only `tests/Karu.DevIdentityServer.Tests` references `src/Karu.DevIdentityServer`, only `src/Karu.DevIdentityServer` references an OpenIddict package, and only `src/Karu.Runtime` references `Microsoft.AspNetCore.Authentication.OpenIdConnect`
