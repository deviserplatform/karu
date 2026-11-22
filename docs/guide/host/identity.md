# Identity and sign-in

A Karu model that declares `roles` in `app.yaml` needs signed-in users. Karu has two identities: a development identity that lets you pick a user from a list, and sign-in with your organisation's OpenID Connect provider. This page shows how to configure both, which one runs, and what the provider must be told. The design is recorded in [ADR 0012](../../adr/0012-identity-oidc.md).

Both are declared in `infra/identity.yaml`. Values that differ per deployment are lookups, never literals.

## The development identity

```yaml
devIdentity:
  users:
    - { name: sales.dev,   roles: [Sales] }
    - { name: manager.dev, roles: [Manager, Sales] }
```

It shows a list of the declared users and signs you in as any of them, with no password. It exists for local work and for scenario tests, so it runs only in the Development environment. If `infra/identity.yaml` declares `devIdentity` at all, the runtime refuses to start outside Development, even with `--identity oidc`:

```text
infra/identity.yaml declares devIdentity, which is for development only; start the runtime with --environment Development (or ASPNETCORE_ENVIRONMENT=Development)
```

Remove `devIdentity` from the copy you deploy (see [Preparing the model folder for Production](overview.md#preparing-the-model-folder-for-production)).

## Sign-in with an OpenID Connect provider

```yaml
provider:
  kind: oidc
  authority:    { setting: "Identity:Authority" }      # the issuer URL
  clientId:     { setting: "Identity:ClientId" }
  clientSecret: { secret: KARU_OIDC_CLIENT_SECRET }    # an environment variable; never a literal
  # scopes: [openid, profile]
  # rolesClaim: roles
  # nameClaim: name
```

| Key | Default | Meaning |
|---|---|---|
| `authority` | required | The provider's issuer URL. The runtime reads `<authority>/.well-known/openid-configuration`. A `{ setting }` or `{ secret }` lookup. |
| `clientId` | required | The client registered at the provider. A `{ setting }` or `{ secret }` lookup. |
| `clientSecret` | required | The client secret. A `{ secret: NAME }` lookup only. |
| `scopes` | `[openid, profile]` | Scopes to request. Must include `openid`. |
| `rolesClaim` | `roles` | The ID-token claim whose values are the user's roles |
| `nameClaim` | `name` | The ID-token claim shown as the user's name (the `sub` claim when missing) |
| `claimMapping` | | A C# class deriving from `IdentityAdapter` in an extension project, for providers whose claims need translating into roles (see [Extensions](../build/extensions.md)) |

The setting and secret names are yours to choose; the ones above are the sample's. With them, a production server sets:

```bash
Identity__Authority=https://login.example.com/realms/karu
Identity__ClientId=karu-backoffice
KARU_OIDC_CLIENT_SECRET=<the client secret>
```

`authority` and `clientId` can also come from `appsettings.json` (see [Configuration](configuration.md#settings-and-secrets)). The secret comes from the environment only (in Development, also from `dotnet user-secrets set KARU_OIDC_CLIENT_SECRET <value> --id karu-<model name>`). A missing value stops the start with a `KARU709` line that names the key.

### Registering Karu at the provider

Create a confidential client (one with a client secret) that uses the authorization code flow, and register this redirect URI:

```text
https://<your host>/signin-oidc
```

The runtime builds the URI from the request it receives, so behind a reverse proxy it must see the public host and the `https` scheme (see [Reverse proxy](reverse-proxy.md)). Karu signs in with the authorization code flow with PKCE (`S256`). It needs no logout URI: signing out ends the Karu session only, and the provider's own session stays, so the next sign-in may be instant.

Configure the provider to put the user's roles in the ID token, in the claim named by `rolesClaim`. Karu reads only the ID token; it does not call the userinfo endpoint and does not use access or refresh tokens.

### Roles

- Roles are the values of `rolesClaim`, compared exactly (case-sensitive) with the `roles` in `app.yaml`. Values the model does not declare, and `System`, are dropped, and the drop is logged as a warning with the user's id.
- A user with no kept role can sign in but sees nothing until a role is assigned at the provider.
- The roles are stored at every sign-in and replace the stored ones. Approval assignment, escalation and notifications use the stored roles, so a user must have signed in at least once before work can be assigned to them, and a role change at the provider takes effect at their next sign-in.
- Users are stored by issuer and subject. Pointing `authority` at another issuer creates new users.

### Requirements outside Development

- The authority must be an `https` URL. With an `http` authority the runtime starts, but every request then fails with status 500 and the log shows `The MetadataAddress or Authority must use HTTPS unless disabled for development by setting RequireHttpsMetadata=false.`
- The session cookie `karu_session` and the antiforgery cookies are `Secure`, so the runtime must see each request as https (TLS on the runtime, or a proxy with forwarded headers). Unsafe requests (`POST`, `PUT`, `PATCH`, `DELETE`) of a signed-in user must carry the antiforgery token; the web app does this for you. A request the runtime sees as plain http gets no token and its writes are refused with status 400 and code `antiforgery`.
- The provider must be reachable from the server. If it is not, the start succeeds but sign-in fails with status 500 and an `IDX20803: Unable to obtain configuration from: ...` line in the log.

### Sessions

A signed-in session is the cookie `karu_session`, which points at a session kept in the runtime's memory. It expires after 8 hours without use and ends when the browser closes. Restarting the runtime signs everyone out, and two runtime instances do not share sessions, so run one instance per application.

## Which identity runs

| `infra/identity.yaml` declares | Development | Production |
|---|---|---|
| `devIdentity` only | the development identity | refused |
| `provider` only | the provider | the provider |
| both | the development identity, or the provider with `--identity oidc` | refused |
| neither, model with `roles` | no sign-in possible | refused: `The model declares roles, so outside Development infra/identity.yaml must declare a provider.` |
| neither, model without `roles` | no identity, access checks off | no identity, access checks off |

`--identity dev|oidc` (or `KARU_IDENTITY`) chooses explicitly. Its refusals, all with exit code 2:

| Case | Message |
|---|---|
| another value | `--identity takes dev or oidc, not 'saml'.` |
| `oidc` without a `provider` | `--identity oidc needs a provider in infra/identity.yaml.` |
| `dev` without `devIdentity` | `--identity dev needs devIdentity in infra/identity.yaml.` |
| `dev` outside Development | `--identity dev runs in Development only.` |

`GET /api/session` shows what runs: `"identity":"dev"`, `"oidc"` or `null`.

## Trying the provider sign-in locally

The Karu source repository has a small OpenID Connect server for development, `src/Karu.DevIdentityServer`, which signs in the model's `devIdentity` users through the real provider flow. It is a development tool only: it is not in the release bundle, refuses to start outside Development, and must never be used as a production provider. See `src/Karu.Runtime/README.md` in the source repository for how to run it.
