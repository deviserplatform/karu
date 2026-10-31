#!/usr/bin/env bash
# Rename experiment (question 3). Never edits model/: renames happen in a throw-away copy under .rename-tmp/,
# and Orders.Typed is built against that copy via -p:KaruModelRoot. Afterwards the normal build is restored.
set -u
cd "$(dirname "$0")/.."
export PATH="$HOME/.dotnet:$PATH" DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
TMP=.rename-tmp
trap 'rm -rf "$TMP"' EXIT
before=$(sha256sum model/features/orders/orders.app.yaml)

run_case() { # $1 = label, $2 = sed expression applied to the YAML copy
  rm -rf "$TMP"; mkdir -p "$TMP"; cp -r model "$TMP/model"
  sed -i "$2" "$TMP/model/features/orders/orders.app.yaml"
  echo "=== $1"
  echo "--- diff"; diff model/features/orders/orders.app.yaml "$TMP/model/features/orders/orders.app.yaml"
  echo "--- dotnet build extensions/Orders.Typed (against renamed model)"
  dotnet build extensions/Orders.Typed/Orders.Typed.csproj -v q -clp:NoSummary -p:KaruModelRoot="$PWD/$TMP/model" 2>&1 \
    | grep -E "error|Build succeeded" | sed "s#$PWD/##g" | sort -u
  echo "--- exit code: ${PIPESTATUS[0]}"
}

run_case "Field rename: OrderLine.quantity -> qty" 's/^      quantity:/      qty:/'
run_case "Field rename: OrderLine.unitPrice -> price" 's/^      unitPrice:/      price:/'
run_case "Contract rename: OrderTotal -> OrderSum" 's/^  OrderTotal:/  OrderSum:/; s/computed: OrderTotal/computed: OrderSum/'

echo "=== Restore: normal build against the real model"
dotnet build extensions/Orders.Typed/Orders.Typed.csproj -v q -clp:NoSummary 2>&1 | grep -E "error|Build succeeded" | sort -u
after=$(sha256sum model/features/orders/orders.app.yaml)
[ "$before" = "$after" ] && echo "model YAML unchanged: $after" || { echo "MODEL YAML CHANGED"; exit 1; }
echo "=== Generated files on disk (expect none):"
find . -name '*.g.cs' -not -path './.rename-tmp/*' | grep -i model || echo "(none)"
