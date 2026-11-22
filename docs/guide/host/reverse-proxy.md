# Running behind a reverse proxy

Outside Development, a Karu application with sign-in must be served over https: its session and antiforgery cookies are `Secure`. The usual setup is a reverse proxy such as nginx or Caddy that terminates TLS and forwards plain http to the runtime on the same machine. This page shows that setup and the one runtime setting it needs. Karu itself adds no https redirect and no HSTS header; configure those on the proxy if you want them.

## What the runtime needs

1. **Listen on loopback only**, so that clients can reach it only through the proxy:

   ```bash
   --urls http://127.0.0.1:5180
   ```

2. **Turn on forwarded headers**, so the runtime sees the original scheme and client address:

   ```bash
   ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
   ```

   With this set, the runtime uses `X-Forwarded-Proto` and `X-Forwarded-For` from the request. It then treats a request that arrived at the proxy over https as https: it issues `Secure` cookies and builds the sign-in redirect URI as `https://<host>/signin-oidc`. The runtime accepts these headers from any client, which is why step 1 matters.

3. **Pass the original `Host` header.** The runtime builds the redirect URI from it, and it must match the URI registered at your identity provider. Forwarded-headers mode does not read `X-Forwarded-Host`.

Without step 2, the runtime sees every request as http: the redirect URI starts with `http://`, which the provider rejects, and writes of signed-in users are refused with status 400 and code `antiforgery`.

## nginx

```nginx
server {
    listen 443 ssl;
    server_name backoffice.example.com;

    ssl_certificate     /etc/ssl/certs/backoffice.example.com.pem;
    ssl_certificate_key /etc/ssl/private/backoffice.example.com.key;

    location / {
        proxy_pass         http://127.0.0.1:5180;
        proxy_set_header   Host              $host;
        proxy_set_header   X-Forwarded-Proto $scheme;
        proxy_set_header   X-Forwarded-For   $proxy_add_x_forwarded_for;
    }
}

server {
    listen 80;
    server_name backoffice.example.com;
    return 301 https://$host$request_uri;
}
```

## Caddy

Caddy obtains a certificate, redirects http to https, and passes the `Host` and `X-Forwarded-*` headers by default:

```caddyfile
backoffice.example.com {
    reverse_proxy 127.0.0.1:5180
}
```

## Checking the setup

From the server, imitate the proxy and check that the runtime treats the request as https:

```bash
curl -si -H "Host: backoffice.example.com" -H "X-Forwarded-Proto: https" http://127.0.0.1:5180/api/session
```

With the provider identity, the response sets the cookies `karu_antiforgery` and `XSRF-TOKEN`, each with `secure`. Without forwarded headers turned on, these cookies are missing.

Then check the redirect URI the runtime sends to the provider:

```bash
curl -si -H "Host: backoffice.example.com" -H "X-Forwarded-Proto: https" \
  "http://127.0.0.1:5180/auth/sign-in?returnUrl=/" | grep -i '^location'
```

The `Location` header must contain `redirect_uri=https%3A%2F%2Fbackoffice.example.com%2Fsignin-oidc`.

## Paths

Serve the application at the root of its own host name (`https://backoffice.example.com/`). The web app, the API under `/api/`, the sign-in path `/auth/sign-in` and the callback `/signin-oidc` are all absolute paths, and Karu has no setting for a path prefix such as `https://example.com/backoffice/`.

## Without a proxy

The runtime can also terminate TLS itself with the standard ASP.NET Core certificate settings:

```bash
Kestrel__Certificates__Default__Path=/etc/karu/tls/cert.pem \
Kestrel__Certificates__Default__KeyPath=/etc/karu/tls/key.pem \
  /opt/karu/current/bin/karu-runtime --model /srv/backoffice --urls https://0.0.0.0:443
```

Listening on port 443 on Linux needs root or the `CAP_NET_BIND_SERVICE` capability, and you manage the certificate and its renewal yourself; a proxy such as Caddy does that for you.
