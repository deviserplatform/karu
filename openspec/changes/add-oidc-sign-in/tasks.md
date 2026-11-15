# Tasks: add-oidc-sign-in

## Dependency overview

```text
wave 1:  1 Schema, metamodel, loading, codes    2 SDK identity adapter    3 Platform migration 5 and role store
         4 Development identity server
wave 2:  5 Stored-role directory (after 1, 3)    6 Identity adapter matching and loading (after 1, 2)
         7 Renderer (no backend dependency; contract in design D12)
wave 3:  8 Runtime identity selection, settings and dev sign-in (after 1, 3, 5, 6)
wave 4:  9 Provider session: OIDC handler, cookie session, sign-in completion (after 8)
wave 5:  10 Antiforgery, identity adapter at sign-in, failed sign-in (after 9)
wave 6:  11 Sample, sample-based tests and docs (after 7, 10)
wave 7:  12 Provider sign-in end to end: backend full flow and Playwright (after 4, 11)
wave 8:  13 Integration only (after 12)
```

The groups of one wave own disjoint files and test files (design D15). `src/Karu.Runtime/RuntimeHost.cs` is edited by
group 8 only. `src/Karu.Model/Diagnostics/Codes.cs`, `schemas/identity.schema.json` and
`src/Karu.Model/Schema/SchemaCheck.cs` are edited by group 1 only. `Karu.slnx` is edited by group 4 (wave 1) and
group 6 (wave 2). `tests/Karu.Data.Sqlite.Tests/ProjectBoundaryTests.cs` by group 4 (wave 1) and group 9 (wave 4).
Group 7 is the only web group of wave 2, group 12 of wave 7; group 11 runs the frontend gate as the only group of
wave 6.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change, plus AGENTS.md. Do not edit
  anything under `openspec/`.
- Packages: only `Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.14 in `src/Karu.Runtime` (group 9) and
  `OpenIddict.AspNetCore` 7.8.0 in `src/Karu.DevIdentityServer` (group 4). No Entity Framework or other store package,
  no `System.IdentityModel.Tokens.Jwt` reference of our own, no other NuGet package, no npm package. If OpenIddict's
  degraded mode turns out to need a store package, stop and report it; do not add one.
- Add to the schemas only the keywords of design D2 (group 1).
- Commit as `add-oidc-sign-in: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full
  suite green, not only its own project. PostgreSQL cases must run, not skip.
- Frontend gate, for groups 7, 11 and 12: `cd web && npm ci && npm run build && npx playwright test`.
- `samples/backoffice` stays unchanged until group 11. Earlier groups test on code-built models or their own fixture
  folders (for example `tests/<Project>/fixtures/identity-*`, `oidc-*`).
- A model without `provider` and run with the dev identity must load, validate, start and answer as before, apart
  from the new `identity` key of `/api/session` (group 8).
- No real secret anywhere in the repository: tests use made-up values such as `sk-test-123`.
- With warnings as errors, new constructor parameters stay optional and last; new interface members get default bodies.
- Give `dotnet test`, the Playwright run and git merges a timeout of 600 s.

## 1. Schema, metamodel, loading, builder and diagnostic codes

Files:
- `schemas/identity.schema.json` (design D2); `src/Karu.Model/Schema/SchemaCheck.cs` (no value echo for lookup type
  errors, both files).
- `src/Karu.Metamodel/Infra/IdentityDef.cs` (`IdentityProviderDef`, `Provider`), `src/Karu.Metamodel/Access.cs`
  (`Caller.Subject`) (design D3).
- `src/Karu.Model/MetamodelBuilder.Identity.cs`; `src/Karu.Model/Diagnostics/Codes.cs` (KARU712, KARU934 with doc
  comments; KARU706 doc comment extended); `src/Karu.Model/Rules/IdentityRules.cs` (new), registered in
  `src/Karu.Model/Rules/ModelRules.cs` (design D4).
- Tests: `tests/Karu.Model.Tests/IdentityLoadingTests.cs` and fixture `fixtures/identity-provider/` (now "unsupported
  kind", its `expected.txt` updated); new `tests/Karu.Model.Tests/IdentityProviderSchemaTests.cs`,
  `IdentityProviderRuleTests.cs` with fixtures `fixtures/identity-provider-valid/` (roles, provider only,
  `claimMapping: MapGroups`), `fixtures/identity-provider-scopes/`, `fixtures/identity-empty/`, each failing fixture
  with its `expected.txt`; `tests/Karu.Model.Tests/SchemaKeywordTests.cs` only if it pins identity keywords;
  `tests/Karu.Model.Tests/ConnectorSchemaTests.cs` (it holds the connector "Literal value" case) for the no-echo case; new `tests/Karu.Metamodel.Tests/IdentityProviderMetamodelTests.cs`, and
  `tests/Karu.Metamodel.Tests/LayerBoundaryTests.cs` so `IdentityProviderDef` stays off `AppModel`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Metamodel.Tests && dotnet test tests/Karu.Model.Tests`,
then the backend gate.

- [x] 1.1 Extend the schema per design D2. Verify in `IdentityProviderSchemaTests`: "Literal client secret" (message
      without the value), "Client secret from configuration", "OIDC provider not supported yet" (`kind: saml`), a
      misspelt provider key with did-you-mean, `scopes: []`, a `claimMapping` in camelCase, the copied `settingValue`
      equal to the one in `connectors.schema.json`, and a literal connector setting whose message no longer contains
      its value.
- [x] 1.2 Add the metamodel types and `Caller.Subject`. Verify in `IdentityProviderMetamodelTests` the constructor
      refusals (secret from a setting, empty claim, scopes without openid), the defaults, `Caller.Subject` default null
      and not used by `Access`, and the layer boundary test.
- [x] 1.3 Build the provider. Verify "Provider loads with defaults", "Provider only" (metamodel delta), a model with
      only `devIdentity` building no provider, and that the sample (unchanged) builds exactly as before.
- [x] 1.4 Rules and codes. Verify "Scopes without openid", "Repeated scope", "Identity file with neither" (KARU706
      text), "Roles without identity" unchanged, and the generic `expected.txt` fixture test.

## 2. SDK identity adapter

Files:
- `src/Karu.Extensions.Sdk/Identity.cs` (new, design D5), `src/Karu.Extensions.Sdk/README.md` ("Identity adapters").
- Tests: `tests/Karu.Extensions.Tests/IdentitySdkTests.cs` (new). Do not edit `src/Karu.Extensions/*` (group 6).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests --filter "FullyQualifiedName~IdentitySdk|FullyQualifiedName~SdkBoundary"`,
then the backend gate.

- [x] 2.1 Add the types. Verify "Adapter compiles against the SDK alone", "Claims in token order", `ValuesOf` with an
      absent type, and that the returned and given lists cannot be changed by the caller.
- [x] 2.2 Document the adapter. Verify the README example compiles in `IdentitySdkTests` and states: pure, synchronous,
      no settings or outside calls, roles filtered to declared roles after mapping, an exception fails the sign-in.

## 3. Platform migration 5 and the user role store

Files:
- `src/Karu.Data.Sqlite/migrations/sqlite/0005_user_roles.sql`,
  `src/Karu.Data.PostgreSql/migrations/postgresql/0005_user_roles.sql` (new, design D6);
  `src/Karu.Data.Sqlite/SqlitePlatformSql.cs`, `src/Karu.Data.PostgreSql/PostgreSqlPlatformSql.cs` (version 5, role
  statements), the platform SQL interface they implement.
- `src/Karu.Data/Platform/PlatformQueries.cs`, `PlatformContracts.cs` (allowlist), `PlatformUserStore.cs` (`SignIn`,
  `RolesOf`, `UsersWithRole`).
- Tests (both provider projects): `PlatformMigrationAcceptanceTests.cs`, `PlatformMigrationTests.cs`,
  `PlatformMigration4Tests.cs` (journal assertions list version 5 or say "includes"); new `PlatformMigration5Tests.cs`
  and `UserRoleStoreTests.cs`; `tests/Karu.Runtime.Tests/PlatformStartupTests.cs` (journal count 5).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~PlatformMigration|FullyQualifiedName~PlatformSql|FullyQualifiedName~UserRoleStore" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~PlatformMigration|FullyQualifiedName~UserRoleStore" && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~PlatformStartup"`,
then the backend gate.

- [x] 3.1 Migration 5 on both dialects. Verify "Upgrade with history" (users, approvals, notifications at version 4,
      then 5: rows unchanged, table empty, `foreign_key_check` empty on SQLite) and "System refused by the table"
      plus an empty role, on SQLite and PostgreSQL.
- [x] 3.2 `SignIn`. Verify "Roles replaced", the user's id and `first_seen_at` kept, `System` and empty roles refused
      by the store before SQL, a failure in the role insert rolling the user upsert back, and "Concurrent sign-ins of
      one user" with two connections on both dialects.
- [x] 3.3 Reads. Verify `RolesOf` ordinal order, "Case kept", `UsersWithRole` ordered by id inside a caller's
      transaction (sees that transaction's uncommitted sign-in), and that `Upsert` alone leaves roles unchanged.

## 4. Development identity server

Files:
- `src/Karu.DevIdentityServer/` (new: `Karu.DevIdentityServer.csproj`, `Program.cs`, `DevServerOptions.cs`,
  `DevServerHost.cs`, `SignInPage.cs`, `Properties/launchSettings.json` with Development and port 5190) (design D11).
- `tests/Karu.DevIdentityServer.Tests/` (new project; `DevServerStartupTests.cs`, `DevServerFlowTests.cs`,
  `DevServerRefusalTests.cs`, a `TestPkce` and JWT-reading helper); fixture `fixtures/no-dev-users/` (a model with no
  roles and no identity file).
- `Karu.slnx` (both projects); `tests/Karu.Data.Sqlite.Tests/ProjectBoundaryTests.cs` (OpenIddict only in
  Karu.DevIdentityServer; only its test project references it).
- `src/Karu.Runtime/README.md`: section "Development identity server" (how to start it with
  `dotnet run --project src/Karu.DevIdentityServer -- --model samples/backoffice --environment Development --urls
  http://localhost:5190`, the options, `KARU_OIDC_CLIENT_SECRET` with a placeholder value, no passwords, Development
  only).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.DevIdentityServer.Tests && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~ProjectBoundary"`,
then the backend gate.

- [x] 4.1 Host and options. Verify "Refused in Production", "No secret" (and that a set secret is never printed),
      "Model without dev users", a model with errors printing its diagnostics, and the option defaults.
- [x] 4.2 Discovery and sign-in page. Verify the discovery document (issuer, endpoints, `code` only, `S256` only, a
      signing key), "Users listed" over `samples/backoffice` (read-only use), HTML encoding of names, and "Unknown
      user posted".
- [x] 4.3 Code flow. Verify "Manager signs in" (ID token `sub`, `name`, `roles`, signature checked against the JWKS
      key), "Wrong code verifier", "Missing code challenge", "Implicit flow refused", "Unknown client", "Other
      redirect URI" and "Wrong client secret".
- [x] 4.4 Boundary and docs. Verify `ProjectBoundaryTests` and that the README commands run as written (start, sign
      in by hand with curl to the discovery document).

## 5. Stored-role directory for approvals, escalation and notifications

Files:
- `src/Karu.Data/Platform/IApproverDirectory.cs` (transactional overloads with default bodies),
  `src/Karu.Data/Platform/PlatformUserDirectory.cs` (new), `src/Karu.Data/Platform/PlatformUserStore.cs` (`ForRole`
  uses the transactional overload only) (design D7).
- Call sites: `src/Karu.Data/Approvals/ApprovalEngine.cs`, `ApprovalEscalationService.cs`,
  `ApprovalDecisionService.cs`, `ApprovalPendingService.cs`, `ApprovalRecordService.cs`, `ApprovalRuntimeContext.cs`
  (`caller.Subject` first), `src/Karu.Data/Notifications/NotificationService.cs`, `NotificationInboxService.cs`.
- Do not edit the existing test fixtures that implement `IApproverDirectory`; they must compile and pass unchanged.
- Tests (both provider projects, new files, code-built models, `PlatformUserDirectory` with `SignIn`):
  `StoredRoleApprovalTests.cs`, `StoredRoleEscalationTests.cs`, `StoredRoleNotificationTests.cs`,
  `PlatformUserDirectoryTests.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~Approval|FullyQualifiedName~Notification|FullyQualifiedName~StoredRole|FullyQualifiedName~PlatformUserDirectory" && dotnet test tests/Karu.Data.PostgreSql.Tests --filter "FullyQualifiedName~Approval|FullyQualifiedName~Notification|FullyQualifiedName~StoredRole|FullyQualifiedName~PlatformUserDirectory"`,
then the backend gate.

- [x] 5.1 Directory. Verify `Find` (unknown subject null, roles from the table), `ForRole` inside the caller's
      transaction, and the default overloads delegating for an in-memory directory.
- [x] 5.2 Approvals. Verify "Unsigned-in and newly signed-in users", "Role revoked" (sign in again without Manager:
      pending list omits it, decision 403), `canDecide` false after revocation, and a resolver subject accepted only
      when its user row exists, on SQLite and PostgreSQL.
- [x] 5.3 Escalation and notifications. Verify "No Admin has signed in", "Escalation role revoked", "Role member who
      never signed in", "Nobody to tell" and "Role stored at sign-in, not configured" (a directory whose stored roles
      differ from a configured list), on both dialects.
- [x] 5.4 Actor. Verify a caller with `Subject` set resolves its actor by subject even when its name differs, and a
      caller without `Subject` still resolves through `subjectForName`.

## 6. Identity adapter matching and extension loading

Files:
- `src/Karu.Extensions/IdentityAdapterMatcher.cs` (new, like `JobMatcher`), `src/Karu.Model/Extensions/ExtensionLoader.cs`
  (overload with `IdentityDef?`, KARU934 positions at `claimMapping`, `ExtensionLoadResult.IdentityAdapter` holding one
  instance), `src/Karu.Cli/Program.cs` (`karu validate` passes `build.Identity`).
- Fixture: `tests/Karu.Extensions.Tests/fixtures/identity/` (projects `Identity.Extensions` and `Identity2.Extensions`
  with `MapGroups`, an abstract one, one without a parameterless constructor, a throwing one; one model folder per
  case), wired in `tests/Karu.Extensions.Tests/Karu.Extensions.Tests.csproj` and `Karu.slnx` like `fixtures/jobs`.
- Tests: `tests/Karu.Extensions.Tests/IdentityAdapterMatcherTests.cs` (new); `tests/Karu.Cli.Tests/IdentityValidateTests.cs`
  (new). Do not edit `src/Karu.Runtime/*` (group 8 switches the runtime to the new overload).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Extensions.Tests --filter "FullyQualifiedName~IdentityAdapter|FullyQualifiedName~ExtensionLoader|FullyQualifiedName~JobMatcher" && dotnet test tests/Karu.Cli.Tests --filter "FullyQualifiedName~IdentityValidate|FullyQualifiedName~Validate"`,
then the backend gate.

- [x] 6.1 Matching (KARU934). Verify "Missing adapter class" (with did-you-mean), "Two adapter classes", abstract,
      not public, no parameterless constructor and a throwing constructor, through `karu validate` with positions in
      `infra/identity.yaml`.
- [x] 6.2 Loader. Verify `ExtensionLoadResult.IdentityAdapter` for the good case, a provider without `claimMapping`
      and a model without a provider needing no assembly, no KARU908/KARU916 for adapter classes, and the older
      overloads unchanged.

## 7. Renderer

Files:
- `web/src/app/core/session.ts` (`identity`, `sessionExpiry` interceptor), `web/src/app/app.config.ts` (XSRF
  configuration, interceptor), `web/src/app/templates/sign-in.ts` (provider button, `signInError`),
  `web/src/app/app.ts` (Switch user only with the dev identity; Sign out) (design D12).
- `web/e2e/fixtures.ts` (`mockSession` gains `identity`, default `'dev'`; `/auth/sign-in` mock); new
  `web/e2e/provider-sign-in.spec.ts`; `web/e2e/session.spec.ts` only where the dev cases must state `identity`.
- Do not edit `web/e2e/smoke.spec.ts` or `web/e2e/serve.sh` (groups 11 and 12).

Test: `cd web && npm ci && npm run build && npx playwright test e2e/provider-sign-in.spec.ts e2e/session.spec.ts e2e/my-approvals.spec.ts e2e/notifications.spec.ts`,
then the frontend gate and the backend gate.

- [x] 7.1 Session contract. Verify a session body without `identity` behaves as today (dev when dev users are listed,
      access checks off on 404), and "Sign in as a dev user", "Switch user" and "Runtime without sessions" unchanged.
- [x] 7.2 Provider sign-in page and header. Verify "Sign in button" (exact encoded URL, no POST), "Failed sign-in
      shown", and "Sign out" (no Switch user, one DELETE, sign-in page shown).
- [x] 7.3 401 and XSRF. Verify "Expired provider session" (exactly one navigation), "Without the provider unchanged",
      and "Header sent" (POST carries `X-XSRF-TOKEN: abc`, GET does not), in both viewport projects.

## 8. Runtime identity selection, settings and dev sign-in

Files:
- `src/Karu.Runtime/RuntimeOptions.cs` (`--identity`, `KARU_IDENTITY`), `src/Karu.Runtime/Identity/IdentityStartup.cs`
  (new), `src/Karu.Runtime/RuntimeHost.cs` (directory, `ExtensionLoader` overload with the identity, the
  `IdentityStartup` calls; nothing else), `src/Karu.Runtime/DevIdentity.cs` (`SubjectFor`, `karu:subject` claim),
  `src/Karu.Runtime/AccessGate.cs` (`Caller.Subject`), `src/Karu.Runtime/SessionEndpoints.cs` (`identity`, `SignIn`
  with roles, POST only in Dev mode); delete `src/Karu.Runtime/DevApproverDirectory.cs` (design D8).
- `src/Karu.Runtime/README.md`: options `--identity`/`KARU_IDENTITY`, the selection rules, the exit-2 messages, and
  "after editing `infra/identity.yaml`, sign in again".
- Fixtures: `tests/Karu.Runtime.Tests/fixtures/oidc/` (the catalogue-access model with an identity file holding only a
  provider) and `fixtures/oidc-and-dev/` (both).
- Tests: `tests/Karu.Runtime.Tests/SessionApiTests.cs` (session JSON with `identity`), `ApprovalIdentityTests.cs`
  (rewritten for `PlatformUserDirectory` and `SignIn`), `DevIdentityStartupTests.cs`; new `IdentitySelectionTests.cs`,
  `IdentitySettingsStartupTests.cs`, `StoredRoleApiTests.cs` (dev identity through the API).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Session|FullyQualifiedName~Identity|FullyQualifiedName~StoredRole|FullyQualifiedName~Approval|FullyQualifiedName~Startup"`,
then the backend gate.

- [x] 8.1 Selection. Verify "Default is the dev identity" (on `oidc-and-dev`), "Provider selected" (`POST
      /api/session` 404, `devUsers` empty), "Undeclared choice", "Unknown value", "Dev identity asked for in
      Production", "Roles without a provider in Production", "Both declared in Production", and the argument winning
      over `KARU_IDENTITY`.
- [x] 8.2 Settings. Verify "Missing secret" (KARU709 at `clientSecret`, value never printed), a missing setting at
      `authority`, "Dev identity needs no provider values", and a secret read from the user secrets store in
      Development only.
- [x] 8.3 Dev sign-in and directory. Verify "Sign in" with `"identity":"dev"`, "Access checks off" with
      `"identity":null`, "Roles stored at dev sign-in", "Dev sign-in with the provider running", that `RuntimeHost`
      registers `PlatformUserDirectory` and no type named `DevApproverDirectory` exists, and "Configuration is read at
      sign-in only" through the API (restart with an edited identity file).
- [x] 8.4 KARU934 at startup. Verify a fixture with a missing adapter class exits 2 with KARU934, and the README
      section matches the implemented messages.

## 9. Provider session: OIDC handler, cookie session and sign-in completion

Files:
- `src/Karu.Runtime/Karu.Runtime.csproj` (`Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.14);
  `src/Karu.Runtime/Identity/OidcSession.cs`, `SignInCompletion.cs`, `KaruSessionStore.cs`, `ReturnUrl.cs` (new);
  `src/Karu.Runtime/Identity/IdentityStartup.cs` (wire `OidcSession`, map `/auth/sign-in`);
  `src/Karu.Runtime/SessionEndpoints.cs` (provider user in the session JSON, DELETE signs out the cookie scheme)
  (design D9). Do not edit `RuntimeHost.cs`.
- `tests/Karu.Data.Sqlite.Tests/ProjectBoundaryTests.cs` (the OIDC package only in Karu.Runtime).
- `src/Karu.Runtime/README.md`: "Sign-in with an OpenID Connect provider" (the provider keys, settings, callback
  `/signin-oidc`, cookie session, 8-hour idle lifetime, restart signs out, sign-out keeps the provider session, roles
  from the ID token).
- Tests: `tests/Karu.Runtime.Tests/OidcTestSupport.cs` (test scheme, design D9), new `OidcChallengeTests.cs`,
  `OidcSessionTests.cs`, `OidcRolesTests.cs`, `ReturnUrlTests.cs`, `PostgresOidcSessionTests.cs` (sign-in persistence on
  PostgreSQL).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Oidc|FullyQualifiedName~ReturnUrl|FullyQualifiedName~Session" && dotnet test tests/Karu.Data.Sqlite.Tests --filter "FullyQualifiedName~ProjectBoundary"`,
then the backend gate.

- [x] 9.1 Challenge. Verify "Challenge parameters" with a static configuration (no network), the cookie options
      (`karu_session` HttpOnly, SameSite=Lax, Secure in Production), and Lax correlation and nonce cookies.
- [x] 9.2 Completion. Verify "Undeclared role dropped", "Other roles claim", "No role", "Same person twice", "Persistence
      fails" (no cookie, `/?signInError=1`), and the principal holding only Karu claims, through the test scheme on
      SQLite and PostgreSQL.
- [x] 9.3 Session. Verify "No session" (401, no `Location`), "Expired session" with the test clock, "Restart ends
      sessions", "Replayed cookie after sign-out", and `GET /api/session` showing the display name and roles.
- [x] 9.4 Return URL. Verify "Local path kept", "Open redirect refused" (four forms) and a missing `returnUrl`, at
      `ReturnUrl.Local` and through sign-in.
- [x] 9.5 Boundary and docs. Verify `ProjectBoundaryTests` and that the README section matches the options and paths.

## 10. Antiforgery, identity adapter at sign-in and failed sign-in

Files:
- `src/Karu.Runtime/Identity/Antiforgery.cs` (new), `src/Karu.Runtime/Identity/IdentityStartup.cs` (`UseAfterGate`,
  antiforgery registration), `src/Karu.Runtime/Identity/SignInCompletion.cs` (adapter), `src/Karu.Runtime/Identity/OidcSession.cs`
  (failure events), `src/Karu.Runtime/SessionEndpoints.cs` (`XSRF-TOKEN` on GET) (design D10).
- Fixture: `tests/Karu.Runtime.Tests/fixtures/oidc-adapter/` (provider with `claimMapping: MapGroups`, extension project
  `OidcAdapter.Extensions` with `MapGroups`, `MapRoot` and `ThrowingMap` selected by fixture copies), wired as a
  `ReferenceOutputAssembly="false"` ProjectReference in `tests/Karu.Runtime.Tests/Karu.Runtime.Tests.csproj`.
- `src/Karu.Runtime/README.md`: antiforgery (cookie, header, 400 body, dev identity exempt) and identity adapters.
- Tests: new `tests/Karu.Runtime.Tests/OidcAntiforgeryTests.cs`, `OidcAdapterTests.cs`, `OidcFailureTests.cs`,
  `OidcLeakTests.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Oidc|FullyQualifiedName~Session"`,
then the backend gate.

- [x] 10.1 Antiforgery. Verify "Missing token" (exact body, nothing written), "Token from another session", "Valid
      token", "Dev identity exempt", `PUT`, `DELETE` and `DELETE /api/session` with a provider session, and that `GET`
      needs no token.
- [x] 10.2 Adapter. Verify "Adapter maps groups", "Adapter returns an undeclared role" and "Adapter throws" (no
      session, user and roles unchanged, log names the class).
- [x] 10.3 Failures and leaks. Verify "Provider error", a state mismatch, and "Values never printed" (`sk-test-123`
      and a fake token absent from logs, bodies and headers).

## 11. Sample, sample-based tests and docs

Files:
- `samples/backoffice/infra/identity.yaml` (the provider of design D13).
- Sample-based assertions the change breaks (grep `identity.yaml`, `DevUsers`, `"identity"`, `devUsers` in `tests/`
  and `web/e2e` first; expected: `tests/Karu.Model.Tests/PilotModelTests.cs` ("Pilot dev users" with the provider),
  `tests/Karu.Model.Tests/IdentityLoadingTests.cs`).
- New tests: `tests/Karu.Runtime.Tests/SampleOidcApiTests.cs` ("Provider Manager approves" with the test scheme on
  SQLite and PostgreSQL; "Default is the dev identity" and "Missing secret" on the sample),
  `tests/Karu.Runtime.Tests/SampleStoredRoleApiTests.cs` ("Signed in before the upgrade": a sample database at platform
  migration 4 with a signed-in manager.dev).
- Docs: ADR-0012 More Information amendment (built: the provider is each app's choice through `infra/identity.yaml`,
  any standard OIDC provider; OpenIddict development server `src/Karu.DevIdentityServer`; roles from one claim or an
  identity adapter, filtered to declared roles; stored roles in `karu_user_role`; open: RP-initiated logout, userinfo
  roles, shared session store, directory sync); `docs/adr/README.md` status line if it lists ADR-0012;
  `docs/design/pilot-model/README.md` (identity `provider` built; What-is-new row); `docs/design/pilot-model/infra/identity.yaml`
  (the built shape: lookups, `claimMapping` as a class name, no `contracts:` block); `docs/design/platform-tables.md`
  (`karu_user_role`, migration 5, roles replaced at each sign-in); `src/Karu.Runtime/README.md` hand verification with
  the development server (two terminals, placeholder secret).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Runtime.Tests --filter "FullyQualifiedName~Sample"`,
then the backend gate and the frontend gate.

- [x] 11.1 Sample. Verify `karu validate samples/backoffice` exits 0 with no warnings, "Pilot model loads", "Pilot dev
      users" (metamodel delta), and `karu migrations add samples/backoffice check-no-change` reports no change and
      writes nothing.
- [x] 11.2 Sample API. Verify "Provider Manager approves" and "Signed in before the upgrade" on SQLite and PostgreSQL,
      and that the dev identity still is the Development default for the sample.
- [x] 11.3 Docs. Verify each amendment matches the built behaviour and names what stays open, and that the backend and
      frontend gates are green with the smoke suite unchanged.

## 12. Provider sign-in end to end

Files:
- `tests/Karu.DevIdentityServer.Tests/Karu.DevIdentityServer.Tests.csproj` (ProjectReference to `src/Karu.Runtime`
  plus the sample's extension projects with `ReferenceOutputAssembly="false"`), new
  `tests/Karu.DevIdentityServer.Tests/RuntimeFullFlowTests.cs` (the runtime over a sample copy with `--identity oidc`,
  its OIDC backchannel pointed at the development server's test host, the browser legs followed by hand).
- `web/e2e/serve.sh` (design D14), new `web/e2e/oidc.spec.ts`; `web/playwright.config.ts` only if the extra servers
  need it.
- `src/Karu.Runtime/README.md` not edited here (group 11 owns the walkthrough); fix it in this group only if the
  commands turn out wrong, and say so.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet build Karu.slnx && dotnet test tests/Karu.DevIdentityServer.Tests`,
then `cd web && npm ci && npm run build && npx playwright test e2e/oidc.spec.ts`, then the backend gate and the
frontend gate.

- [x] 12.1 Backend full flow. Verify "Runtime signs in through the server", "Code redeemed" (code verifier and secret
      sent), and "Nothing token-like in the browser" (`karu_session` is HttpOnly and no cookie or body holds a JWT).
- [x] 12.2 Playwright. Verify "Manager signs in through the development server" in both viewport projects, with the
      main smoke runtime on 5180 untouched and every process stopped after the run.

## 13. Integration

- [x] 13.1 Run `openspec validate add-oidc-sign-in --strict`, the backend gate with `KARU_TEST_POSTGRES` set (no
      PostgreSQL test skipped) and the frontend gate on the merged branch. Verify all pass.
- [x] 13.2 By hand, following `src/Karu.Runtime/README.md`: start the development server and the sample runtime with
      `--identity oidc`; sign in as manager.dev, approve a product created by admin.dev (only Manager may create products; decided during apply), sign out and check that the
      old cookie is refused; start with the dev identity in Production and check exit 2; call `/api/data` without a
      session and check 401. Record the commands and results in the group report.
- [x] 13.3 Walk the review focus of the phase-4 plan: the dev identity outside Development; CSRF on POST, PUT and
      DELETE; open redirects; tokens or secrets in the browser or logs; undeclared roles; sign-out; duplicate
      `karu_user` rows; role lookups reading the dev configuration; the development server outside Development or
      referenced by the runtime; provider-specific code in the runtime. Verify each by a named test or a recorded
      manual check.
