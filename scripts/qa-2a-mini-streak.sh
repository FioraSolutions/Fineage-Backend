#!/usr/bin/env bash
# Run smoke-2a-mini N times against an already-running local net (same logs). For Phase 2a evidence.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
N="${1:-10}"
# shellcheck source=lib/run-secrets.sh
source "$ROOT/scripts/lib/run-secrets.sh"
fineage_load_or_ensure_run_secrets "$ROOT"
# shellcheck source=ensure-dev-net-tls.sh
source "$ROOT/scripts/ensure-dev-net-tls.sh"
fineage_ensure_loadtest_net_tls
export FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX="${FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX:-qabot}"
export FINEAGE_STARTING_LEVEL="${FINEAGE_STARTING_LEVEL:-10}"
export FINEAGE_TRAINER_SP_LEARN="${FINEAGE_TRAINER_SP_LEARN:-0}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="${DOTNET_ROOT}:$PATH"
RUNNER_DLL="${ROOT}/tools/Fineage.QaBots.Runner/bin/Release/net10.0/Fineage.QaBots.Runner.dll"
SCENARIO="${ROOT}/tools/Fineage.QaBots/Scenarios/smoke-2a-mini.yaml"
LOGIN_LOG="${ROOT}/local-logs/login-net.log"
ZONE_LOG="${ROOT}/local-logs/zone-net.log"
REPORT_ROOT="${REPORT_ROOT:-$ROOT/local-logs/qa-2a-streak}"
mkdir -p "$REPORT_ROOT"
dotnet build "$ROOT/tools/Fineage.QaBots.Runner" -c Release -v q -nologo
pass=0
for i in $(seq 1 "$N"); do
  OUT="${REPORT_ROOT}/run-${i}"
  mkdir -p "$OUT"
  RUN_ID="streak-${i}-$(date +%s)"
  if dotnet "$RUNNER_DLL" run \
    --scenario "$SCENARIO" \
    --report-dir "$OUT" \
    --run-id "$RUN_ID" \
    --login-log "$LOGIN_LOG" \
    --zone-log "$ZONE_LOG"; then
    pass=$((pass + 1))
    echo "streak ${i}/${N}: pass"
  else
    echo "streak ${i}/${N}: FAIL" >&2
    dotnet "$RUNNER_DLL" scan-server-logs "$LOGIN_LOG" "$ZONE_LOG" >&2 || true
    exit 1
  fi
done
echo "streak complete: ${pass}/${N} passed"