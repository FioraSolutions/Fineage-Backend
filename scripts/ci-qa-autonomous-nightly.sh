#!/usr/bin/env bash
# Nightly #1565 Phase 3b-1: local-autonomous-ti-mini (deterministic brain, not PR smoke).
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
# shellcheck source=lib/run-secrets.sh
source "$ROOT/scripts/lib/run-secrets.sh"
fineage_load_or_ensure_run_secrets "$ROOT"
# shellcheck source=ensure-dev-net-tls.sh
source "$ROOT/scripts/ensure-dev-net-tls.sh"
fineage_ensure_loadtest_net_tls

export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="${DOTNET_ROOT}:$PATH"
export FINEAGE_ENV=development
export FINEAGE_ZONE_ID="${FINEAGE_ZONE_ID:-zone-ci}"
export FINEAGE_STARTING_LEVEL="${FINEAGE_STARTING_LEVEL:-10}"
export FINEAGE_TRAINER_SP_LEARN=0
export FINEAGE_ZONE_LOADTEST_TELEPORT=1

SCENARIO="${ROOT}/tools/Fineage.QaBots/Scenarios/local-autonomous-ti-mini.yaml"
RUNNER_DLL="${ROOT}/tools/Fineage.QaBots.Runner/bin/Release/net10.0/Fineage.QaBots.Runner.dll"
LOGIN_LOG="${ROOT}/local-logs/login-net.log"
ZONE_LOG="${ROOT}/local-logs/zone-net.log"
ZONE_PID_FILE="${ROOT}/local-logs/zone-net.pid"
REPORT_ROOT="${REPORT_ROOT:-$ROOT/local-logs/ci-qa-autonomous-nightly}"
RUN_ID="autonomous-3b1-$(date +%s)"
OUT="${REPORT_ROOT}/${RUN_ID}"
mkdir -p "$OUT"

dotnet build "$ROOT/tools/Fineage.QaBots.Runner" -c Release -v q -nologo

./scripts/run-local-net.sh stop >/dev/null 2>&1 || true
FINEAGE_GEODATA_REQUIRED=0 ./scripts/run-local-net.sh start

ZONE_PID=""
if [[ -f "$ZONE_PID_FILE" ]]; then
  ZONE_PID="$(cat "$ZONE_PID_FILE")"
fi

AUTONOMOUS_TIMEOUT_SEC="${FINEAGE_QA_AUTONOMOUS_TIMEOUT_SEC:-1200}"
set +e
timeout "${AUTONOMOUS_TIMEOUT_SEC}s" dotnet "$RUNNER_DLL" run \
  --scenario "$SCENARIO" \
  --report-dir "$OUT" \
  --run-id "$RUN_ID" \
  --login-log "$LOGIN_LOG" \
  --zone-log "$ZONE_LOG" \
  ${ZONE_PID:+--zone-pid "$ZONE_PID"}
STATUS=$?
set -e

if [[ "$STATUS" -ne 0 ]]; then
  echo "=== QA autonomous nightly failed (exit $STATUS) ===" >&2
  dotnet "$RUNNER_DLL" scan-server-logs "$LOGIN_LOG" "$ZONE_LOG" >&2 || true
  ./scripts/run-local-net.sh stop >/dev/null 2>&1 || true
  exit "$STATUS"
fi

echo "=== QA server log gate (autonomous nightly) ==="
dotnet "$RUNNER_DLL" scan-server-logs "$LOGIN_LOG" "$ZONE_LOG"

./scripts/run-local-net.sh stop >/dev/null 2>&1 || true
echo "qa autonomous nightly artifacts: $OUT"