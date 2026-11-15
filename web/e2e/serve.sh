#!/usr/bin/env bash
# Serves the built web app from the real runtime over a freshly migrated copy of samples/backoffice.
# Needs `npm run build` first (web/dist/karu-web/browser); builds the .NET projects and the sample's extension project
# itself (Karu never builds extensions; the runtime loads extensions/<project>/bin/Debug/net10.0).
set -euo pipefail
export PATH="$HOME/.dotnet:$PATH"
WEB="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
ROOT="$(cd "$WEB/.." && pwd)"
PORT="${KARU_E2E_PORT:-5180}"

[ -f "$WEB/dist/karu-web/browser/index.html" ] || { echo "serve.sh: run 'npm run build' in web/ first" >&2; exit 1; }

dotnet build "$ROOT/src/Karu.Cli" -nologo -v q
dotnet build "$ROOT/src/Karu.Runtime" -nologo -v q
dotnet build "$ROOT/src/Karu.DevIdentityServer" -nologo -v q
dotnet build "$ROOT/samples/backoffice/extensions/Catalogue.Extensions" -nologo -v q
dotnet build "$ROOT/samples/backoffice/extensions/Customers.Extensions" -nologo -v q

TMP="$(mktemp -d)"
trap 'kill "${PID:-}" "${DEV_PID:-}" "${OIDC_PID:-}" 2>/dev/null || true; rm -rf "$TMP"' EXIT
# -p keeps file times, so the copied extension sources stay older than the copied build output (no KARU913 warning).
cp -rp "$ROOT/samples/backoffice" "$TMP/backoffice"
rm -rf "$TMP/backoffice/data"
dotnet "$ROOT/src/Karu.Cli/bin/Debug/net10.0/karu.dll" migrate "$TMP/backoffice"
# add-oidc-sign-in D14: a second copy for the provider runtime (its own database).
cp -rp "$ROOT/samples/backoffice" "$TMP/backoffice-oidc"
rm -rf "$TMP/backoffice-oidc/data"
dotnet "$ROOT/src/Karu.Cli/bin/Debug/net10.0/karu.dll" migrate "$TMP/backoffice-oidc"

# The sample declares devIdentity (infra/identity.yaml), which the runtime refuses outside Development.
# The copy lives outside Git, so give the runtime the repository's commit for the footer stamp.
export KARU_MODEL_COMMIT="${KARU_MODEL_COMMIT:-$(git -C "$ROOT" rev-parse HEAD 2>/dev/null || echo unknown)}"
dotnet "$ROOT/src/Karu.Runtime/bin/Debug/net10.0/Karu.Runtime.dll" \
  --model "$TMP/backoffice" --web-root "$WEB/dist/karu-web/browser" --urls "http://localhost:$PORT" --environment Development &
PID=$!

# add-oidc-sign-in D14: the development identity server (5190) and a second runtime (5181) signing in through it.
# The client secret is generated per run and only ever lives in these two processes' environments.
OIDC_SECRET="$(od -An -N16 -tx1 /dev/urandom | tr -d ' \n')"
KARU_OIDC_CLIENT_SECRET="$OIDC_SECRET" dotnet "$ROOT/src/Karu.DevIdentityServer/bin/Debug/net10.0/Karu.DevIdentityServer.dll" \
  --model "$TMP/backoffice" --redirect-uri "http://localhost:5181/signin-oidc" --urls "http://localhost:5190" --environment Development &
DEV_PID=$!
KARU_OIDC_CLIENT_SECRET="$OIDC_SECRET" Identity__Authority="http://localhost:5190" Identity__ClientId="karu-dev" \
  dotnet "$ROOT/src/Karu.Runtime/bin/Debug/net10.0/Karu.Runtime.dll" \
  --model "$TMP/backoffice-oidc" --web-root "$WEB/dist/karu-web/browser" --urls "http://localhost:5181" --environment Development --identity oidc &
OIDC_PID=$!
wait "$PID"
