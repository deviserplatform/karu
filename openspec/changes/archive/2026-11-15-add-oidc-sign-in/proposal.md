# Proposal: add-oidc-sign-in

## Why

ADR-0012 decides that users sign in through an OpenID Connect provider and that the YAML dev identity is for
development only. Today only the dev identity exists: `provider:` in `infra/identity.yaml` is a schema error, the runtime
cannot run outside Development with roles, and approvals, escalation and notifications by role read the dev users of
`infra/identity.yaml`, so they cannot work with a real provider. Phase 4 stage 4.3 builds real sign-in.

## What Changes

- **`provider:` in `infra/identity.yaml` (infrastructure model).** `kind: oidc`, `authority`, `clientId`, `clientSecret`,
  `scopes` (default `[openid, profile]`), `rolesClaim` (default `roles`), `nameClaim` (default `name`) and an optional
  `claimMapping` naming an identity adapter class. `authority` and `clientId` are `{ setting }` or `{ secret }` lookups,
  `clientSecret` only `{ secret }` (add-connector-ports syntax; no literal values). `devIdentity` becomes optional, but a
  model with roles still needs one of the two. Load checks get a new code KARU712 (scopes without `openid`, a repeated
  scope), and the adapter class a new code KARU934.
- **Which identity runs.** A new runtime option `--identity dev|oidc` (environment `KARU_IDENTITY`) picks one in
  Development; the default is `dev` when `devIdentity` is declared, otherwise `oidc` when `provider` is. Outside
  Development only the provider runs: a model with roles and no provider stops startup (exit 2), `--identity dev` stops
  startup, and any declared `devIdentity` still stops startup (today's rule, kept). A missing provider setting or secret
  stops startup with KARU709, naming the lookup but never its value. No new CLI command: `karu run` in the phase plan is
  the runtime host.
- **Provider sign-in (runtime).** Server-side authorization code flow with PKCE through ASP.NET Core's OpenID Connect
  handler and a cookie session. Tokens never reach the browser and are not kept: the session cookie holds only a key to
  a server-side session (in memory; a restart signs everyone out). `GET /auth/sign-in?returnUrl=` starts sign-in; a
  return URL that is not local is replaced by `/`. API calls without a session stay 401 `unauthenticated`. Sign-out
  (`DELETE /api/session`) ends the Karu session at once; the provider's own session stays (stated limit). Unsafe API calls
  with a provider session need a valid antiforgery token, sent by Angular's built-in XSRF support (cookie `XSRF-TOKEN`,
  header `X-XSRF-TOKEN`); the dev identity stays exempt. Nothing in the runtime is specific to one provider.
- **Roles and users at sign-in.** Roles come from the `rolesClaim` values of the ID token, or from the identity adapter
  when `claimMapping` is set; either way only roles declared in `app.yaml` are kept (never `System`), and dropped names
  are logged. `karu_user` is created or updated with the stable subject `oidc:<issuer>|<sub>`, the `nameClaim` value as
  display name and the `email` claim. A new platform table **`karu_user_role`** (platform migration 5, SQLite and
  PostgreSQL) holds each user's roles, replaced in the same transaction at every sign-in, for the provider and the dev
  identity alike.
- **Role resolution.** Approval assignment, escalation, notifications by role, approval eligibility (pending list,
  `canDecide`, decisions) and the inbox read users and roles from `karu_user` and `karu_user_role`, no longer from the
  dev identity configuration. A user who never signed in gets no assignment and no notification (stated limit; a
  directory sync is a later change). Roles change at the next sign-in, not when `infra/identity.yaml` is edited.
- **Identity adapter (SDK, extension loading).** `claimMapping: <Class>` names a public class deriving from the SDK's
  `IdentityAdapter` in an extension project, matched by simple name like job classes. It maps the ID token's claims to
  roles (and optionally name and email), pure and synchronous, with no settings or outside calls.
- **Renderer.** `GET /api/session` gains `identity` (`dev`, `oidc` or null). With the provider the sign-in page shows one
  Sign in button that goes to `/auth/sign-in` with the current route as return URL; a 401 during use (expired session)
  redirects there automatically; the header shows the user's name and Sign out; the dev user picker and Switch user
  appear only with the dev identity. Unsafe calls carry the XSRF header. No npm package.
- **Development provider `src/Karu.DevIdentityServer` (new project in `Karu.slnx`, never referenced by the runtime).**
  An OpenIddict server in degraded mode (no database, no Entity Framework, ephemeral keys) that reads the `devIdentity`
  users of a model folder, lists them on a sign-in page without passwords, issues their roles in the `roles` claim,
  supports only the authorization code flow with PKCE for one configured client, and refuses to start outside
  Development. The client secret comes from an environment variable; no secret is committed. How to run it is documented
  in `src/Karu.Runtime/README.md`.
- **Sample.** `samples/backoffice/infra/identity.yaml` gains a `provider` read from settings (`Identity:Authority`,
  `Identity:ClientId`) and the secret `KARU_OIDC_CLIENT_SECRET`; the dev identity stays the default in Development, so
  every existing test and smoke step is unchanged. One Playwright test signs in as manager.dev through the development
  server, sees the Manager navigation and signs out.
- **BREAKING (development databases):** after platform migration 5, users who signed in before have no stored roles,
  so they get no assignments, notifications or approval rights until they sign in again. Migration 5 adds a table
  only; no data is lost.
- **Packages (this change only):** `Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.14 (MIT, matches the
  installed ASP.NET Core 10.0.14 shared framework) in `src/Karu.Runtime`; `OpenIddict.AspNetCore` 7.8.0 (Apache-2.0) in
  `src/Karu.DevIdentityServer`. Their transitive packages (Microsoft.IdentityModel.*, OpenIddict.*) come with them. No
  Entity Framework or other store package, no other NuGet package, no npm package.
- Not included: RP-initiated provider logout, refresh tokens or calling APIs with the user's token, roles from the
  userinfo endpoint or the access token, a directory sync for users who never signed in, a shared session store for
  several runtime instances, multiple providers, local accounts, adapter settings or outside calls, and a `karu run`
  CLI command.

## Capabilities

### New Capabilities

- `identity-provider`: the provider declaration and its load checks, which identity runs where, provider settings at
  startup, the cookie session and sign-in flow, return URLs, sign-out, antiforgery, roles and users from claims, and
  the identity adapter's matching.
- `dev-identity-server`: the development OpenID Connect server: its options, sign-in page, clients, tokens and refusal
  outside Development.

### Modified Capabilities

- `access-control`: `provider` becomes legal; the session JSON gains `identity`; the dev sign-in stores roles; approval
  eligibility uses stored roles.
- `platform-records`: sign-in persists provider subjects and the user's roles; platform migration 5 adds
  `karu_user_role`.
- `approvals`: role assignment, escalation and eligibility resolve users from stored roles.
- `notifications`: `role` recipients resolve from stored roles.
- `metamodel`: the identity beside the application model holds the provider too.
- `extension-sdk`: the identity adapter base class and its types.
- `web-renderer`: provider sign-in page, re-sign-in on 401, XSRF header, dev picker only with the dev identity, and the
  provider sign-in end-to-end test.

## Impact

Relies on ADR-0012 (OIDC provider plus a development-only fake identity; amended: the provider is the app's choice,
OpenIddict is the development provider), ADR-0018 (audit actor is a persisted user), ADR-0025 (approval assignment from
persisted users, snapshots at activation), ADR-0027 (notifications by role to persisted users) and the settings and
secrets of add-connector-ports (pilot-model question 11).

Models touched: the infrastructure model (`provider` in `infra/identity.yaml`), platform tables (`karu_user_role`) and
the renderer. No application-model or UI-model keyword.

Affected code: `schemas/identity.schema.json`; `src/Karu.Metamodel` (identity provider types, `Caller.Subject`);
`src/Karu.Model` (builder, rules, codes, extension loader); `src/Karu.Extensions.Sdk` (identity adapter);
`src/Karu.Extensions` (adapter matcher); `src/Karu.Data` (user store, role directory, approval, escalation and
notification role lookups); `src/Karu.Data.Sqlite`, `src/Karu.Data.PostgreSql` (platform migration 5); `src/Karu.Runtime`
(options, identity startup, OIDC and cookie session, antiforgery, session endpoints); `src/Karu.Cli` (`karu validate`
binds the adapter); new `src/Karu.DevIdentityServer` and `tests/Karu.DevIdentityServer.Tests`; `web/` (session, sign-in
page, header, XSRF, 401 handling, e2e); `samples/backoffice/infra/identity.yaml`; docs (ADR-0012, runtime README,
pilot-model README, platform-tables.md).
