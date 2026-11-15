---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# External OpenID Connect provider plus a development-only fake identity

## Context and Problem Statement

The MVP needs authentication and role mapping. The infrastructure model binds the identity port to an adapter.

## Decision Drivers

* Avoid security work that would be thrown away later
* Simple local runs
* Standard ASP.NET Core support

## Considered Options

* The organisation's OpenID Connect provider plus a development-only fake identity
* Local accounts

## Decision Outcome

Chosen option: "The organisation's OpenID Connect provider plus a development-only fake identity". ASP.NET Core's standard OpenID Connect handler covers most providers. The fake (fixed users and roles from YAML) keeps local runs simple and is refused outside development.

### Consequences

* Good, because no password storage, resets or MFA to build
* Good, because simple local development
* Bad, because the fake identity must be reliably refused outside development

## Pros and Cons of the Options

### The organisation's OpenID Connect provider plus a development-only fake identity

* Good, because standard handler
* Good, because no credential storage

### Local accounts

* Bad, because password storage, resets and MFA are security work thrown away later

## More Information

* Source: design plan decision D12, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 4.
* Open detail: the concrete provider is still to be named. Each app chooses its own, see the amendment below.

### Amendment: built (change add-oidc-sign-in, 2026-11-15)

* **The provider is each app's choice** through `provider` in `infra/identity.yaml` (`kind: oidc`; `authority`, `clientId` and
  `clientSecret` are lookups of a setting or a secret, never literals). Any standard OpenID Connect provider with discovery works; no provider is
  named for the platform. A model outside Development needs a `provider` and no `devIdentity`; in Development `--identity dev|oidc`
  (or `KARU_IDENTITY`) picks one, `dev` by default when declared.
* **Development server:** `src/Karu.DevIdentityServer` (OpenIddict, authorization code with PKCE, ephemeral keys, no database) signs in the
  `devIdentity` users, so the provider flow is tried locally without a real provider.
* **Roles** come from one ID-token claim (`rolesClaim`, default `roles`) or from an identity adapter (`claimMapping`, a class deriving
  from the SDK's `IdentityAdapter`), always filtered to the roles `app.yaml` declares.
* **Stored roles:** the roles of the latest sign-in are stored in `karu_user_role` (platform migration 5) and are what assignment,
  escalation, notifications and approval eligibility use; they are replaced at each sign-in. Users who signed in before the upgrade have
  none until they sign in again.
* **Session:** the server-side session lives in memory behind the cookie `karu_session` (browser-session cookie, 8 hours idle); a restart
  signs everyone out. Provider sessions need an antiforgery token on unsafe calls; the dev identity is exempt.
* **Still open:** RP-initiated logout (`end_session_endpoint`; sign-out ends the Karu session only), roles from userinfo or the access token,
  a shared session store and key ring for more than one runtime instance, and a directory sync so users who never signed in can be assigned.
