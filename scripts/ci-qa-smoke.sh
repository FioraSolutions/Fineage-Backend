#!/usr/bin/env bash
# CI: PR 1b QA smoke — 1 bot, smoke-1b (Q101 quest start at level 10; T0 gate blocks Roien at 9). Requires Postgres on 5432.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
# shellcheck source=lib/run-secrets.sh
source "$ROOT/scripts/lib/run-secrets.sh"
fineage_ensure_run_secrets
fineage_ensure_database_url
# shellcheck source=ensure-dev-net-tls.sh
source "$ROOT/scripts/ensure-dev-net-tls.sh"
fineage_ensure_loadtest_net_tls

export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="${DOTNET_ROOT}:$PATH"

export FINEAGE_ENV=development
export FINEAGE_ZONE_ID="${FINEAGE_ZONE_ID:-zone-ci}"
export FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX="${FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX:-qabot}"
export FINEAGE_LOGIN_METRICS_PORT="${FINEAGE_LOGIN_METRICS_PORT:-9464}"
export FINEAGE_ZONE_METRICS_PORT="${FINEAGE_ZONE_METRICS_PORT:-9465}"
export FINEAGE_STARTING_LEVEL=10
unset FINEAGE_ZONE_LOADTEST_COMBAT FINEAGE_ZONE_LOADTEST_TELEPORT FINEAGE_QA_CI_SMOKE

SCENARIO="${ROOT}/tools/Fineage.QaBots/Scenarios/smoke-1b.yaml"
SCENARIO_2A_MINI="${ROOT}/tools/Fineage.QaBots/Scenarios/smoke-2a-mini.yaml"
RUNNER_DLL="${ROOT}/tools/Fineage.QaBots.Runner/bin/Release/net10.0/Fineage.QaBots.Runner.dll"
LOGIN_LOG="${ROOT}/local-logs/login-net.log"
ZONE_LOG="${ROOT}/local-logs/zone-net.log"
REPORT_ROOT="${REPORT_ROOT:-$ROOT/local-logs/ci-qa-smoke}"
RUN_ID="ci-$(date +%s)"
OUT="${REPORT_ROOT}/${RUN_ID}"
mkdir -p "$OUT"

print_local_net_log_tails() {
  echo "=== Login/Zone log tails (diagnostics) ===" >&2
  for f in login-net.log zone-net.log login.log zone.log; do
  if [[ -f "${ROOT}/local-logs/$f" ]]; then
    echo "--- tail 120 ${ROOT}/local-logs/$f ---" >&2
    tail -n 120 "${ROOT}/local-logs/$f" >&2 || true
  fi
  done
}

dotnet build "$ROOT/tools/Fineage.QaBots.Runner" -c Release -v q -nologo

./scripts/run-local-net.sh stop >/dev/null 2>&1 || true
FINEAGE_GEODATA_REQUIRED=0 ./scripts/run-local-net.sh start

SMOKE_OK=1
if ! dotnet "$RUNNER_DLL" run \
  --scenario "$SCENARIO" \
  --report-dir "$OUT" \
  --run-id "$RUN_ID" \
  --login-log "$LOGIN_LOG" \
  --zone-log "$ZONE_LOG"; then
  SMOKE_OK=0
  print_local_net_log_tails
fi

if [[ "${FINEAGE_QA_RUN_2A_MINI:-0}" == "1" && "$SMOKE_OK" -eq 1 ]]; then
  RUN_ID_2A="ci-2a-$(date +%s)"
  OUT_2A="${REPORT_ROOT}/${RUN_ID_2A}"
  mkdir -p "$OUT_2A"
  if ! dotnet "$RUNNER_DLL" run \
    --scenario "$SCENARIO_2A_MINI" \
    --report-dir "$OUT_2A" \
    --run-id "$RUN_ID_2A" \
    --login-log "$LOGIN_LOG" \
    --zone-log "$ZONE_LOG"; then
    SMOKE_OK=0
    print_local_net_log_tails
  fi
fi

./scripts/run-local-net.sh stop >/dev/null 2>&1 || true

echo "qa-report: ${OUT}/qa-report.md"
test -f "${OUT}/qa-report.json"
if [[ "$SMOKE_OK" -eq 0 ]]; then
  exit 1
fi