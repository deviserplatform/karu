# Design: add-oidc-sign-in

## Context

See proposal.md for the why. What exists today:

- **Identity file.** `schemas/identity.schema.json` requires `devIdentity` and forbids every other key, so
  `provider:` is KARU201 (fixture `tests/Karu.Model.Tests/fixtures/identity-provider`). `MetamodelBuilder.Identity.cs`
  builds `Karu.Metamodel.Infra.IdentityDef(DevUsers)`, kept off `AppModel` by the layer boundary test. KARU706
  (`AccessRules.cs`) refuses roles without `infra/identity.yaml`; KARU811 checks dev user roles are declared.
- **Dev identity (runtime).** `DevIdentity.cs` registers scheme `KaruDev`, which reads the unsigned cookie
  `karu_dev_user` (HttpOnly, SameSite=Strict) and builds a principal with `ClaimTypes.Name` and one `ClaimTypes.Role`
  per configured role, on every request. `SessionEndpoints.cs` answers `GET|POST|DELETE /api/session`; `POST` calls
  `PlatformUserStore.Upsert("dev:" + name, name, null)` before setting the cookie. `RuntimeHost.Build` refuses a
  declared `devIdentity` outside Development (exit 2) before migrations, and calls `UseAuthentication` only when the model
  has an identity file. `AccessGate` answers 401 `unauthenticated` for `/api` (except `/api/session`) without a user and
  builds `Caller(Name, Roles)` from the principal.
- **Role users.** `IApproverDirectory` (`Find`, `ForRole`, `HasRole`, no connection) is implemented by
  `DevApproverDirectory` over the configured dev users. `PlatformUserStore.ForRole(role, directory, connection,
  transaction)` intersects the directory's subjects with `karu_user` rows. Callers: `ApprovalEngine.FindRoleUsers` and the
  resolver check, `ApprovalEscalationService` (role users), `NotificationService` (role recipients),
  `ApprovalDecisionService.RequireAuthorization`, `ApprovalPendingService.List`, `ApprovalRecordService`,
  `NotificationInboxService` (current roles via `Directory.Find(actor.Subject)`), and `ApprovalRuntimeContext.Scope`
  (the actor: `subjectForName(caller.Name)` then `Directory.Find`). About 20 test fixtures in the provider test
  projects implement `IApproverDirectory` with in-memory users.
- **Settings and secrets.** `SettingRefDef`/`SettingSource` (Karu.Metamodel.Infra), `SettingResolver` and
  `UserSecretsId` (Karu.Extensions.Ports), KARU709 with positions from `ConnectorPositions.SettingAt`;
  `ConnectorStartup` adds the user secrets store `karu-<model>` in Development. `SchemaCheck.TypeError` echoes a string
  value (`Show`), so a literal secret would be printed today.
- **Platform tables.** `karu_user(id, subject UNIQUE, display_name, email, first_seen_at, last_seen_at)`; platform
  migrations 1–4 per provider (`migrations/<dialect>/000N_*.sql`, `Scripts` in `*PlatformSql.cs`); tests pin the journal
  in `PlatformMigrationAcceptanceTests`, `PlatformMigrationTests` and `PlatformMigration4Tests` (both providers).
- **Renderer.** `web/src/app/core/session.ts` (`SessionInfo { accessChecks, user, devUsers }`), `templates/sign-in.ts`
  (dev user buttons), `app.ts` (user menu with roles, Switch user, Sign out), `app.config.ts`
  (`provideHttpClient(withFetch())`, session before metadata). Mock fixtures: `web/e2e/fixtures.ts` `mockSession`.
- **No `karu run` command** exists; the runtime is `dotnet run --project src/Karu.Runtime -- --model ...` with options
  parsed by `RuntimeOptions.Parse`.
- **Packages.** The installed shared framework is ASP.NET Core 10.0.14; `Microsoft.AspNetCore.Authentication.OpenIdConnect`
  10.0.14 (MIT) depends only on `Microsoft.IdentityModel.Protocols.OpenIdConnect`. `OpenIddict.AspNetCore` 7.8.0
  (Apache-2.0, net10.0) pulls the OpenIddict client, server, validation and core packages, none of them Entity
  Framework. OpenIddict's degraded mode runs the server without `OpenIddict.Core` stores; it then requires custom
  `ValidateAuthorizationRequestContext` and `ValidateTokenRequestContext` handlers (client_id, redirect_uri, secret).
- Free diagnostic codes: 712–799 (infra), 934 onwards (extensions).

## Goals / Non-Goals

**Goals:** a provider session that never exposes tokens and survives the review focus (dev identity outside
Development, CSRF, open redirects, leaked tokens or secrets, undeclared roles, sign-out, duplicate users, stale role
lookups, the dev server leaking into the runtime, provider-specific code); one source of users and roles for every
platform lookup, the same for both identities; a development provider that exercises the real protocol locally; every
existing test and smoke step unchanged in behaviour while the dev identity stays the Development default.

**Non-Goals:** RP-initiated logout; refresh tokens or API calls with the user's token; roles from userinfo or the
access token; directory sync or pre-provisioning; a shared session store; several providers; local accounts; adapter
settings or outside calls; a `karu run` CLI command; consent screens, scopes beyond `openid`/`profile` on the dev
server; any application-model or UI-model keyword.

## Decisions

### D1. Choices made for this change

Asked and answered by Karthick (recommended option each time):

1. **Both identities declared, outside Development:** keep today's rule. A declared `devIdentity` stops startup outside
   Development (exit 2), so a deployable model has no `devIdentity`. Rejected: ignoring `devIdentity` there (a second
   code path near the review's first focus item).
2. **No session with the provider:** the sign-in page shows one Sign in button; only a 401 during use (an expired
   session) redirects to the provider automatically. Rejected: redirecting at once (loops when the provider fails, and an
   explicit sign-out would sign the user straight back in through the provider's SSO session).
3. **Sign-out** ends the Karu session only: the server-side session is removed and the cookie deleted; the provider's
   session stays, so signing in again may be instant. Rejected: RP-initiated logout (needs the ID token kept
   server-side and provider support for `end_session_endpoint`).
4. **`--identity`** is a runtime option (`--identity dev|oidc`, `KARU_IDENTITY`) like `--datasource`; no new CLI
   command. The phase plan's `karu run` means the runtime host.
5. **Antiforgery** covers provider sessions only; the dev identity (Development only, SameSite=Strict, unsigned on
   purpose) stays exempt, so existing tests and curl flows keep working.

Decided here (low stakes, reversible before apply; please review):

6. **One source of roles.** The roles stored at the latest sign-in (`karu_user_role`) are what every platform lookup
   uses: assignment, escalation, notification recipients and approval eligibility. A provider session's own roles (for
   ordinary permissions and metadata) are fixed at sign-in in its server-side session; the dev identity keeps reading
   roles from `infra/identity.yaml` per request for ordinary permissions, as today. So after editing
   `infra/identity.yaml`, a dev user must sign in again before approvals see the change (documented). Rejected:
   reloading roles from the table on every request (a database read per request for the cookie path, and the dev
   cookie tests set the cookie without signing in).
7. **Server-side session store in memory.** The cookie `karu_session` holds a random key; the ticket lives in an
   `ITicketStore` over `IMemoryCache`. Sign-out removes it, so a copied cookie stops working; a restart signs everyone
   out; several runtime instances would need a shared store (later, with containers). Rejected: a stateless cookie
   (sign-out cannot revoke a copy) and a database session table (a new table and cleanup job for little gain now).
8. **Session lifetime** 8 hours idle (sliding), no absolute limit; the provider's token lifetime is not used.
9. **Subject** `oidc:<iss>|<sub>` with the exact `iss` the handler validated. A changed authority (new issuer) makes new
   users; dev users (`dev:<name>`) and the same person through the development server are different users.
10. **Roles claim** values come from the ID token only (`MapInboundClaims = false`, no userinfo call); each claim of
    type `rolesClaim` is one value; values are compared ordinally; declared order is kept, duplicates removed; `System`
    and undeclared values are dropped and logged (role names, no token values). A sign-in with no kept role succeeds.
11. **Adapter roles are filtered too**: the identity adapter replaces the roles claim, not the declared-role check. It
    is one instance per runtime (constructor proven at load), called synchronously; an exception fails the sign-in.
12. **Display name** is the `nameClaim` value, else `sub`; email is the `email` claim or null. Session JSON shows the
    display name as `user.name`.
13. **Return URL** is checked by one function `ReturnUrl.Local(string?)` (D9) on the way in (`/auth/sign-in`) and on the
    way out (the test scheme and the handler's redirect use the stored value). Failures go to `/?signInError=1`.
14. **Correlation and nonce cookies** use SameSite=Lax with `ResponseMode = query`, because SameSite=None cookies
    without Secure are dropped by browsers on `http://localhost` in Development.
15. **Provider lookups are not literals**: `authority` and `clientId` take `{ setting }` or `{ secret }`, `clientSecret`
    only `{ secret }`. `SchemaCheck` stops echoing the value of a string that fails a lookup schema (connector settings
    included), so a pasted secret is never printed.
16. **IApproverDirectory stays the seam** but gains transactional overloads with default bodies, and the runtime's only
    implementation reads the platform tables. Existing in-memory test directories keep compiling and testing engine
    rules; the runtime cannot read the dev configuration for roles any more (`DevApproverDirectory` is deleted).
17. **Dev server in degraded mode** with ephemeral keys, one client, PKCE S256 required, no database, no consent and no
    cookies of its own; its sign-in form has no antiforgery token (anyone may sign in as any dev user anyway; stated).

### D2. Schema (group 1)

`schemas/identity.schema.json`:

- Top level `properties: { devIdentity: (unchanged), provider: { $ref: #/definitions/provider } }`,
  `additionalProperties: false`, and `required` removed (an empty map is KARU706 from a rule, D4, so the message names
  both keys). Description updated: "How users sign in: the development identity, an OpenID Connect provider, or both
  (the dev identity runs in Development only)."
- `definitions.provider`: `type: object`, `required: [kind, authority, clientId, clientSecret]`,
  `additionalProperties: false`, properties:
  - `kind`: `{ enum: [oidc], description: "Provider kind; only oidc (OpenID Connect) is supported." }`
  - `authority`, `clientId`: `{ $ref: #/definitions/settingValue }`
  - `clientSecret`: `{ $ref: #/definitions/secretValue }`
  - `scopes`: `{ type: array, minItems: 1, items: { type: string, pattern: "^[!#-\\[\\]-~]+$" } }` (RFC 6749 scope token)
  - `rolesClaim`, `nameClaim`: `{ type: string, pattern: "^[A-Za-z0-9_.:/-]+$" }`
  - `claimMapping`: `{ type: string, pattern: "^[A-Z][A-Za-z0-9]*$", description: "Class name of an identity adapter
    (deriving from IdentityAdapter) in the extension projects." }`
- `definitions.settingValue`: a verbatim copy of the definition in `schemas/connectors.schema.json` (the embedded
  loader resolves no external `$ref`), with a test that fails when the two copies differ.
- `definitions.secretValue`: `{ type: object, properties: { secret: (the same pattern as settingValue.secret) },
  required: [secret], additionalProperties: false, description: "clientSecret takes { secret: NAME }, an environment
  variable; literal values and { setting } are not allowed" }`.
- `SchemaCheck`: when a value fails `settingValue` or `secretValue` because of its type, the message shows `a text
  value` instead of the value (both files). `SchemaKeywordTests` keeps eight files.
- The fixture `tests/Karu.Model.Tests/fixtures/identity-provider` becomes "unsupported kind": `provider: { kind: saml,
  authority: ..., clientId: ..., clientSecret: ... }` with the matching `expected.txt` (KARU201 at `kind`).

### D3. Metamodel and builder (group 1)

`src/Karu.Metamodel/Infra/IdentityDef.cs`:

- `IdentityDef(IReadOnlyList<DevUserDef> DevUsers, IdentityProviderDef? Provider = null)` (new last optional parameter,
  so every existing call compiles).
- `IdentityProviderDef(SettingRefDef Authority, SettingRefDef ClientId, SettingRefDef ClientSecret,
  IReadOnlyList<string> Scopes, string RolesClaim, string NameClaim, string? ClaimMapping)`: constructor refuses an
  empty claim name, `ClientSecret.Source != Secret`, and scopes without `openid`. Defaults are constants:
  `DefaultScopes = ["openid", "profile"]`, `DefaultRolesClaim = "roles"`, `DefaultNameClaim = "name"`. The
  `SettingRefDef.Key` of the three lookups is `authority`, `clientId`, `clientSecret`.
- `src/Karu.Metamodel/Access.cs`: `Caller` gains `public string? Subject { get; init; }` (the persisted subject of an
  authenticated caller, null otherwise; not part of any permission decision).
- `MetamodelBuilder.Identity.cs` builds the provider when present; an invalid provider (rule errors) builds no provider
  and no exception. The builder never resolves values.

### D4. Diagnostics (group 1 adds the constants; rules in groups 1 and 6)

| Code | Where | Message |
| --- | --- | --- |
| KARU706 (existing code) | `infra/identity.yaml` with neither key, at the file | `infra/identity.yaml declares neither devIdentity nor provider; declare at least one.` |
| KARU712 (new, `IdentityProvider`) | `scopes` without `openid` | `scopes must include openid; add openid to the list.` |
| KARU712 | the repeated scope item | `Scope 'email' is listed twice.` |
| KARU934 (new, `IdentityAdapterClass`) | `claimMapping`, no class | `No class MapGroups deriving from IdentityAdapter is in the extension projects.` plus ` Did you mean 'MapGroup'?` when one is close |
| KARU934 | two classes | `Classes named MapGroups deriving from IdentityAdapter are in A.Extensions and B.Extensions; keep one.` |
| KARU934 | unusable | `MapGroups must be public and not abstract, with a public parameterless constructor.` |
| KARU934 | constructor throws | `The constructor of MapGroups threw InvalidOperationException: <message>.` |
| KARU709 (existing) | provider lookup missing at startup | `provider needs 'clientSecret' from the environment variable KARU_OIDC_CLIENT_SECRET, which is not set; set it in the environment, or in Development run dotnet user-secrets set KARU_OIDC_CLIENT_SECRET <value> --id karu-backoffice.` / `provider needs 'authority' from the configuration key Identity:Authority, which has no value; set it in configuration, e.g. the environment variable Identity__Authority.` |

KARU712 and the neither-check live in a new `src/Karu.Model/Rules/IdentityRules.cs` (registered in `ModelRules.cs`).
Positions come from the YAML nodes of `infra/identity.yaml`.

### D5. SDK (group 2)

`src/Karu.Extensions.Sdk/Identity.cs`:

```csharp
public abstract class IdentityAdapter { public abstract IdentityMapping Map(IdentityClaims claims); }
public sealed record IdentityClaim(string Type, string Value);
public sealed record IdentityClaims(string Issuer, string Subject, IReadOnlyList<IdentityClaim> Claims,
    IReadOnlyList<string> DeclaredRoles)
{ public IEnumerable<string> ValuesOf(string type); }          // ordinal type match, token order
public sealed record IdentityMapping(IReadOnlyList<string> Roles, string? DisplayName = null, string? Email = null);
```

Lists are copied read-only. No reference to Karu.Metamodel, ASP.NET or System.Security.Claims (the SDK boundary test
already enforces references). README section "Identity adapters" with the `MapGroups` example (compiled in the tests).

### D6. Platform migration 5 and the user role store (group 3)

SQLite `src/Karu.Data.Sqlite/migrations/sqlite/0005_user_roles.sql`:

```sql
CREATE TABLE karu_user_role (
 user_id INTEGER NOT NULL REFERENCES karu_user(id),
 role TEXT NOT NULL COLLATE BINARY CHECK(length(role) > 0 AND role <> 'System'),
 PRIMARY KEY (user_id, role)
);
CREATE INDEX ix_karu_user_role_role ON karu_user_role(role, user_id);
```

PostgreSQL `0005_user_roles.sql`: the same with `user_id BIGINT`, `role TEXT COLLATE "C" NOT NULL CHECK(...)`.
`SqlitePlatformSql`/`PostgreSqlPlatformSql` list version 5; `PlatformQueries`/`PlatformContracts` allowlist
`PlatformTable.UserRole` with `UserId` and `Role`.

`PlatformUserStore` (src/Karu.Data/Platform):

- `PlatformUser SignIn(string subject, string displayName, string? email, IReadOnlyList<string> roles)`: one
  transaction: upsert the user (the existing `UpsertUser` SQL, whose row lock serializes concurrent sign-ins of one
  subject on PostgreSQL; SQLite's write lock does on SQLite), delete its roles, insert the distinct roles, commit, then
  return the user. Refuses (ArgumentException) an empty role or `System`.
- `IReadOnlyList<string> RolesOf(long userId, DbConnection, DbTransaction?)`: ordinal order.
- `IReadOnlyList<PlatformUser> UsersWithRole(string role, DbConnection, DbTransaction?)`: joined, ordered by user id.
- `Upsert` stays for existing callers and tests; after group 8 the runtime uses `SignIn` only.
- New per-dialect platform SQL next to `UpsertUser`: `DeleteUserRoles(userId)` and `InsertUserRole(userId, role)`.

### D7. Stored-role directory (group 5)

- `IApproverDirectory` gains `ApproverIdentity? Find(string subject, DbConnection connection, DbTransaction?
  transaction) => Find(subject);` and `IReadOnlyList<ApproverIdentity> ForRole(string role, DbConnection connection,
  DbTransaction? transaction) => ForRole(role);` (default bodies, so test directories compile unchanged).
- New `src/Karu.Data/Platform/PlatformUserDirectory.cs`: `IApproverDirectory` over `PlatformUserStore`: a subject is
  found when its `karu_user` row exists; its roles are `RolesOf`; `ForRole` is `UsersWithRole`. The connection-less
  methods open their own connection.
- Every call site listed in Context uses the transactional overloads with the scope's connection and transaction;
  `PlatformUserStore.ForRole(role, directory, connection, transaction)` calls `directory.ForRole(role, connection,
  transaction)`.
- `ApprovalRuntimeContext.Scope`: the subject is `caller.Subject ?? subjectForName(caller.Name)`; the actor needs
  `Directory.Find(subject, connection, transaction)`.
- Tests on code-built models with real `PlatformUserDirectory` and `SignIn` (no fake directory).

### D8. Runtime identity selection and dev sign-in (group 8)

- `RuntimeOptions` gains `Identity` (`--identity`, `KARU_IDENTITY`), parsed as text; the value is checked in
  `IdentityStartup`.
- New `src/Karu.Runtime/Identity/IdentityStartup.cs`:
  - `Select(IdentityDef?, string? choice, bool development)` → `IdentityMode { None, Dev, Oidc }` or
    `RuntimeStartupException(2, [message])`, with the messages of the identity-provider spec: unknown value; `dev`
    without `devIdentity` (`--identity dev needs devIdentity in infra/identity.yaml.`); `oidc` without provider; `dev`
    outside Development (`--identity dev runs in Development only.`). The existing `devIdentity` refusal stays first in
    `RuntimeHost`. Defaults: Dev when dev users are declared, else Oidc when a provider is, else None.
  - `ResolveProvider(...)`: resolves the three lookups with the connector rules (configuration, environment, user
    secrets in Development for secrets) and throws exit 2 with KARU709 lines (D4) positioned in `infra/identity.yaml`,
    before migrations; values are kept in an `IdentityProviderValues` record whose `ToString()` hides them. Only called
    for Oidc.
  - `Configure(builder, ...)`: Dev → `AddDevIdentity` (today's scheme); Oidc → group 9's `OidcSession.Configure` (in
    this group: no scheme yet, so every `/api` call is 401; group 9 fills it); None → nothing.
  - `UseBeforeGate(app)` (authentication) and `UseAfterGate(app)` (empty here; group 10 adds antiforgery) and
    `MapEndpoints(app)` (empty here; group 9 adds `/auth/sign-in`), called by `RuntimeHost` in that order around
    `UseAccessGate`.
- `RuntimeHost`: registers `PlatformUserDirectory` as `IApproverDirectory`; deletes `DevApproverDirectory.cs` (its
  `SubjectFor` moves to `DevIdentity.SubjectFor`); passes `build.Identity` to the `ExtensionLoader` overload of group 6
  (KARU934 at startup); calls `IdentityStartup`. Nothing else changes in startup order.
- `DevIdentityHandler` adds the claim `karu:subject` = `dev:<name>`; `AccessGate.GetCaller` sets `Caller.Subject` from
  `karu:subject`.
- `SessionEndpoints`: JSON `{ accessChecks, identity, user, devUsers }` with `identity` `"dev"`, `"oidc"` or null and
  `devUsers` only in Dev mode; `POST` exists only in Dev mode (404 `notFound` otherwise, today's text) and calls
  `PlatformUserStore.SignIn(subject, name, null, user.Roles)`.

### D9. Provider session (group 9)

Files under `src/Karu.Runtime/Identity/`; `Karu.Runtime.csproj` adds
`Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.14.

- `OidcSession.Configure(builder, provider, values, mode, time)`:
  - `AddAuthentication(o => { o.DefaultScheme = CookieScheme ("KaruSession"); o.DefaultChallengeScheme = OidcScheme
    ("KaruOidc"); })`.
  - Cookie: name `karu_session`, HttpOnly, SameSite=Lax, `SecurePolicy` Always outside Development and SameAsRequest
    in Development, `ExpireTimeSpan` 8 h, sliding, `SessionStore = KaruSessionStore`, `TimeProvider = time`;
    `OnRedirectToLogin`/`OnRedirectToAccessDenied` answer 401/403 with the error envelope for `/api` paths.
  - OIDC: `Authority`, `ClientId`, `ClientSecret` from values; `ResponseType = "code"`, `UsePkce = true`,
    `ResponseMode = "query"`, `SaveTokens = false`, `GetClaimsFromUserInfoEndpoint = false`, `MapInboundClaims = false`,
    `Scope` = the configured scopes, `CallbackPath = "/signin-oidc"`, `RequireHttpsMetadata` = not Development,
    `CorrelationCookie`/`NonceCookie` SameSite=Lax with the cookie's secure policy, `UseTokenLifetime = false`,
    `TimeProvider = time`. Events: `OnTokenValidated` → `SignInCompletion.Complete` replaces `context.Principal`, or
    fails the context; `OnRemoteFailure` and `OnAuthenticationFailed` log (exception type and message only, never
    token values) and redirect to `/?signInError=1` with `HandleResponse()`.
- `SignInCompletion.Complete(HttpContext, ClaimsPrincipal tokenPrincipal)` (public; the OIDC event and the tests'
  scheme both call it): reads `iss`, `sub`, the name, email and role claims; applies the adapter (group 10) or the
  roles claim; filters roles (D1.10); calls `PlatformUserStore.SignIn`; returns a principal with only
  `ClaimTypes.NameIdentifier` and `karu:subject` (the subject), `ClaimTypes.Name` (display name), one `ClaimTypes.Role`
  per role, authentication type `KaruSession`. Logs one Information line per sign-in with the user id and one warning
  naming dropped roles.
- `KaruSessionStore : ITicketStore` over `IMemoryCache`, keys `Guid.NewGuid().ToString("N")`, entry expiry the
  ticket's `ExpiresUtc`; `RetrieveAsync` also refuses an expired ticket by `time`; `RemoveAsync` on sign-out.
- `ReturnUrl.Local(string? value)`: returns the value when it starts with `/`, its second character (if any) is neither
  `/` nor `\`, and it holds no control character; otherwise `/`. A value starting with `/` cannot carry a scheme, so
  `javascript:alert(1)` and `https://evil.example/` become `/`.
- `GET /auth/sign-in?returnUrl=`: `Results.Challenge(new AuthenticationProperties { RedirectUri =
  ReturnUrl.Local(returnUrl) })` on the default challenge scheme (so tests can swap it).
- `DELETE /api/session` with a provider session: `SignOutAsync(CookieScheme)` (removes the ticket), 204.
- Test scheme `tests/Karu.Runtime.Tests/OidcTestSupport.cs`: `OidcRuntimeFactory` over a fixture with the environment
  values set and `--identity oidc`; `ConfigureTestServices` adds scheme `TestProvider` whose challenge takes the next
  queued claim set (iss, sub, name, email, role claims) from a `TestProvider` singleton, calls
  `SignInCompletion.Complete`, signs in `KaruSession` and redirects to `ReturnUrl.Local(RedirectUri)`; `PostConfigure`
  sets `DefaultChallengeScheme = "TestProvider"`. Challenge-parameter tests keep `KaruOidc` and set a static
  `OpenIdConnectConfiguration` (authorization and token endpoints, issuer, no network).

### D10. Antiforgery, adapter, failures (group 10)

- `AddAntiforgery(o => { o.HeaderName = "X-XSRF-TOKEN"; o.Cookie.Name = "karu_antiforgery"; o.Cookie.SameSite =
  Strict; o.Cookie.SecurePolicy = (as the session cookie); })` in Oidc mode only.
- `GET /api/session` in Oidc mode: `IAntiforgery.GetAndStoreTokens` and the JavaScript-readable cookie `XSRF-TOKEN`
  (`HttpOnly = false`, SameSite=Strict, Path=/, secure policy as above) holding the request token.
- `UseAfterGate`: for `POST`, `PUT`, `PATCH`, `DELETE` on `/api` when the request is authenticated by `KaruSession`,
  `IAntiforgery.ValidateRequestAsync`; failure → 400 `{"errors":[{"field":null,"code":"antiforgery","message":"The
  request has no valid antiforgery token; reload the page."}]}` before any endpoint runs. The token is bound to the
  session's `NameIdentifier`, so another session's token fails.
- Adapter: `SignInCompletion` gets the bound adapter instance from `ExtensionLoadResult` (group 6); with one, the
  roles, name and email come from `Map` (filtered); an exception → sign-in failure (D9 failure path), logged with the
  adapter class and exception type.
- A leak test runs startup, a sign-in, a failed sign-in, a refused call and a 500 with secret `sk-test-123` and a fake
  token string, and asserts neither appears in captured logs, bodies or headers.

### D11. Development server (group 4)

- `src/Karu.DevIdentityServer/Karu.DevIdentityServer.csproj` (`Microsoft.NET.Sdk.Web`, net10.0, `OpenIddict.AspNetCore`
  7.8.0, a ProjectReference to `Karu.Model` only). No top-level statements: `namespace Karu.DevIdentityServer; public
  static class Program { public static int Main(string[] args) }` plus `DevServerHost.Build(DevServerOptions, args)`
  for tests, so a test project can host it beside the runtime's global `Program`.
- `DevServerOptions.Parse`: `--model` (required), `--client-id` (default `karu-dev`), `--redirect-uri` (default
  `http://localhost:5180/signin-oidc`), secret from `KARU_OIDC_CLIENT_SECRET`; refusals with exit 2 as in the spec,
  checked in order: environment, options, secret, model errors (printed), no dev users.
- OpenIddict server: `SetAuthorizationEndpointUris("connect/authorize")`, `SetTokenEndpointUris("connect/token")`,
  `AllowAuthorizationCodeFlow()`, `RequireProofKeyForCodeExchange()`, code challenge methods limited to `S256`,
  `RegisterScopes("openid", "profile")`, `AddEphemeralEncryptionKey()`, `AddEphemeralSigningKey()`,
  `DisableAccessTokenEncryption()`, `EnableDegradedMode()`, `UseAspNetCore().EnableAuthorizationEndpointPassthrough()
  .DisableTransportSecurityRequirement()`; inline handlers for `ValidateAuthorizationRequestContext` (exact client id
  and redirect URI, else `invalid_client` / `invalid_request`) and `ValidateTokenRequestContext` (client id and secret
  compared in constant time, else `invalid_client`). No `AddCore`, no store.
- `GET|POST /connect/authorize` (passthrough): without a posted `karu_user`, an HTML page (`SignInPage.Render`,
  every value HTML-encoded) listing the dev users as submit buttons of one form that re-posts the authorization
  parameters as hidden fields; with a known `karu_user`, `SignIn` with claims `sub` and `name` (the user name) and one
  `roles` claim per role, destinations ID token and access token, scopes as requested within `openid profile`; an
  unknown user re-renders with `boss.dev is not a development user.`
- Tests `tests/Karu.DevIdentityServer.Tests` (xunit, `Microsoft.AspNetCore.Mvc.Testing` 10.0.14 as in the runtime
  tests): discovery document, sign-in page, code flow with a PKCE pair computed in the test, token decoding by hand
  (base64url payload; signature checked with `System.Security.Cryptography` against the JWKS key), refusals.
- `Karu.slnx` lists both projects. `ProjectBoundaryTests` (Karu.Data.Sqlite.Tests) adds: `OpenIddict` only in
  `Karu.DevIdentityServer`; no project references `Karu.DevIdentityServer` except `tests/Karu.DevIdentityServer.Tests`.

### D12. Renderer (group 7)

Contract (pinned; mocks follow it, and it is compatible with today's runtime, which sends no `identity`):

- `SessionInfo` gains `identity: 'dev' | 'oidc' | null` (missing → `'dev'` when `devUsers` is nonempty, else null).
- `provideHttpClient(withFetch(), withXsrfConfiguration({ cookieName: 'XSRF-TOKEN', headerName: 'X-XSRF-TOKEN' }),
  withInterceptors([sessionExpiry]))`.
- `sessionExpiry` (functional interceptor in `core/session.ts`): on a 401 from `/api/*` other than `/api/session`, when
  the session is `oidc` with a user and no redirect happened in this page load, `location.assign('/auth/sign-in?returnUrl='
  + encodeURIComponent(location.pathname + location.search))`; the error still reaches the caller.
- `SignIn` page: Dev → today's list; Oidc → text `Sign in with your organisation account.` and button
  `data-testid="sign-in-oidc"` (label `Sign in`) that navigates as above; `signInError=1` in the URL → alert
  `data-testid="sign-in-errors"` `Sign-in failed. Try again.`
- Header: Switch user only when `identity === 'dev'`; Sign out for both: `DELETE /api/session`, then
  `location.assign(document.baseURI)`.
- `mockSession` in `web/e2e/fixtures.ts` gains `identity` (default `'dev'`), and a mock for `/auth/sign-in` that records
  the URL and answers a blank page.

### D13. Sample (group 11)

`samples/backoffice/infra/identity.yaml` keeps the seven dev users and adds:

```yaml
# OpenID Connect provider (ADR-0012): each deployment points authority at its own provider. In Development run
# src/Karu.DevIdentityServer and start the runtime with --identity oidc (src/Karu.Runtime/README.md).
provider:
  kind: oidc
  authority:    { setting: "Identity:Authority" }
  clientId:     { setting: "Identity:ClientId" }
  clientSecret: { secret: KARU_OIDC_CLIENT_SECRET }
```

No `claimMapping` in the sample (the fixtures cover it). The dev identity stays the Development default, so `serve.sh`
and every sample-based test keep signing in with `POST /api/session`.

### D14. Ports and secrets in the end-to-end run (group 12)

`web/e2e/serve.sh` also builds `src/Karu.DevIdentityServer`, generates a throwaway secret
(`KARU_OIDC_CLIENT_SECRET=$(od -An -N16 -tx1 /dev/urandom | tr -d ' \n')`), starts the development server on
`http://localhost:5190` (`--redirect-uri http://localhost:5181/signin-oidc`) over the sample copy and a second runtime on
`http://localhost:5181` over a second copy with `--identity oidc`, `Identity__Authority=http://localhost:5190`,
`Identity__ClientId=karu-dev`; all are killed by the existing trap. The main runtime on 5180 is unchanged.
`web/e2e/oidc.spec.ts` polls `http://localhost:5181/api/session` (at most 60 s) before its test. No secret is
committed; the README shows the same commands with a placeholder.

### D15. Waves and file ownership

Groups in one wave own disjoint files and test files. `src/Karu.Runtime/RuntimeHost.cs`: group 8 only.
`Codes.cs`, `schemas/identity.schema.json`, `SchemaCheck.cs`: group 1 only. `Karu.slnx`: groups 4 (wave 1) and 6
(wave 2). `tests/Karu.Data.Sqlite.Tests/ProjectBoundaryTests.cs`: groups 4 (wave 1) and 9 (wave 4).
`src/Karu.Runtime/SessionEndpoints.cs`: groups 8, 9, 10 (waves 3–5). `src/Karu.Runtime/README.md`: groups 4, 8, 9,
10, 11 (one per wave). Web files: group 7 (wave 2), group 12 (wave 7). The sample changes in group 11 only.

## Risks / Trade-offs

- [The dev identity reached outside Development] → the existing refusal stays first; `--identity dev` is refused
  outside Development; the dev scheme and `POST /api/session` are registered only in Dev mode; tests for each path.
- [CSRF on cookie sessions] → SameSite=Lax session cookie plus antiforgery on every unsafe `/api` call with a
  provider session; the dev identity is exempt by decision D1.5 (SameSite=Strict, Development only).
- [Open redirect] → one `ReturnUrl.Local` used on entry and exit, with the four hostile forms in tests.
- [Tokens or secrets leaking] → `SaveTokens = false`, server-side tickets, only Karu claims in the principal, no token
  logging, secrets hidden in `IdentityProviderValues.ToString()` and in schema messages, one leak test.
- [Undeclared roles] → filtered for claims and adapters alike, `System` always dropped, the table's CHECK refuses
  `System`.
- [Stale roles] → every platform lookup reads the table; a provider session's ordinary permissions keep the roles of
  its sign-in for at most 8 idle hours (stated). Dev users must sign in again after editing `infra/identity.yaml`.
- [Users who never signed in] → no assignment or notification (stated limit; escalation retries each run, a
  role-only approval step with nobody signed in is 422 `approvalUnavailable` as today).
- [Restart signs everyone out; one instance only] → in-memory session store (D1.7); a shared store comes with
  containers.
- [Provider differences] → only standard discovery, code flow and ID-token claims; anything else goes through the
  identity adapter. Roles in the access token or userinfo are not read (stated).
- [Correlation cookies on http://localhost] → SameSite=Lax with query response mode (D1.14), covered by the
  Playwright run.
- [OpenIddict degraded mode] → no code reuse detection or revocation (codes are self-contained and short-lived);
  development only.

## Migration Plan

- Platform migration 5 runs once at startup on both dialects and only adds `karu_user_role`. **BREAKING for existing
  development databases:** users who signed in before have no stored roles, so they get no new assignments,
  notifications or approval rights until they sign in again (one `POST /api/session` per dev user). Existing
  assignments stay, but deciding them needs the stored role too, so sign in first.
- A model that runs outside Development needs a `provider` and no `devIdentity`; the sample stays Development-only
  (it also uses `LogChannel`).
- Rollback: an older runtime refuses a database with a future platform migration (journal check), so roll back with the
  database backup taken before the upgrade.

## Open Questions

- RP-initiated logout (`end_session_endpoint`) once a pilot provider is chosen.
- Roles from userinfo or the access token for providers that do not put them in the ID token (today: identity adapter
  over ID-token claims only).
- A shared session store and Data Protection key ring for more than one runtime instance.
- A directory sync so users who never signed in can be assigned (phase-4 risk table).
