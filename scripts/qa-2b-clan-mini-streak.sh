#!/usr/bin/env bash
# Run smoke-2b-clan-mini N times (zone needs FINEAGE_ZONE_LOADTEST_TELEPORT=1).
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
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="${DOTNET_ROOT}:$PATH"
export FINEAGE_STARTING_LEVEL="${FINEAGE_STARTING_LEVEL:-10}"
export FINEAGE_TRAINER_SP_LEARN=0
export FINEAGE_GEODATA_REQUIRED=0
export FINEAGE_ZONE_LOADTEST_TELEPORT=1
export FINEAGE_ENV=development
export FINEAGE_ZONE_ID="${FINEAGE_ZONE_ID:-zone-ci}"
SCENARIO="${ROOT}/tools/Fineage.QaBots/Scenarios/smoke-2b-clan-mini.yaml"
RUNNER_DLL="${ROOT}/tools/Fineage.QaBots.Runner/bin/Release/net10.0/Fineage.QaBots.Runner.dll"
LOGIN_LOG="${ROOT}/local-logs/login-net.log"
ZONE_LOG="${ROOT}/local-logs/zone-net.log"
dotnet build "$ROOT/tools/Fineage.QaBots.Runner" -c Release -v q -nologo
./scripts/run-local-net.sh stop >/dev/null 2>&1 || true
FINEAGE_GEODATA_REQUIRED=0 ./scripts/run-local-net.sh start >/dev/null
pass=0
for i in $(seq 1 "$N"); do
  RID="streak-2bc-${i}-$(date +%s)"
  if dotnet "$RUNNER_DLL" run \
    --scenario "$SCENARIO" \
    --report-dir "$ROOT/local-logs/qa/streak-2bc" \
    --run-id "$RID" \
    --login-log "$LOGIN_LOG" \
    --zone-log "$ZONE_LOG"; then
    echo "streak ${i}/${N}: pass"
    pass=$((pass + 1))
  else
    echo "streak ${i}/${N}: FAIL (run-id ${RID})"
    exit 1
  fi
done
./scripts/run-local-net.sh stop >/dev/null 2>&1 || true
echo "streak complete: ${pass}/${N} passed"