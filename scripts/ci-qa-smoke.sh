#!/usr/bin/env bash
# CI: smoke-1b, smoke-2a-mini, smoke-2c-mini, smoke-2b-party/clan. Requires Postgres on 5432.
# FINEAGE_QA_SKIP_2A_MINI=1 / FINEAGE_QA_SKIP_2C_MINI=1 / FINEAGE_QA_SKIP_2B_MINI=1 skip legs.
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
export FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX="${FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX:-qabot}"
export FINEAGE_LOGIN_METRICS_PORT="${FINEAGE_LOGIN_METRICS_PORT:-9464}"
export FINEAGE_ZONE_METRICS_PORT="${FINEAGE_ZONE_METRICS_PORT:-9465}"
export FINEAGE_STARTING_LEVEL=10
# Retail Mobius create uses 0 adena; smoke-2c buys 200 soulshots (~1.6k+ taxed). QA-only create seed.
export FINEAGE_STARTING_ADENA=10000
# QA skill steps need combat skills on SkillList at L10; production Mobius trainer mode grants only autoGet until SP learn.
export FINEAGE_TRAINER_SP_LEARN=0
unset FINEAGE_ZONE_LOADTEST_COMBAT FINEAGE_QA_CI_SMOKE
# Runner validates spawn-relocate scenarios; zone must accept load-test teleports for the same session.
export FINEAGE_ZONE_LOADTEST_TELEPORT=1

SCENARIO="${ROOT}/tools/Fineage.QaBots/Scenarios/smoke-1b.yaml"
SCENARIO_2A_MINI="${ROOT}/tools/Fineage.QaBots/Scenarios/smoke-2a-mini.yaml"
SCENARIO_2C_MINI="${ROOT}/tools/Fineage.QaBots/Scenarios/smoke-2c-mini.yaml"
SCENARIO_2B_PARTY="${ROOT}/tools/Fineage.QaBots/Scenarios/smoke-2b-party-mini.yaml"
SCENARIO_2B_CLAN="${ROOT}/tools/Fineage.QaBots/Scenarios/smoke-2b-clan-mini.yaml"
RUNNER_DLL="${ROOT}/tools/Fineage.QaBots.Runner/bin/Release/net10.0/Fineage.QaBots.Runner.dll"
LOGIN_LOG="${ROOT}/local-logs/login-net.log"
ZONE_LOG="${ROOT}/local-logs/zone-net.log"
REPORT_ROOT="${REPORT_ROOT:-$ROOT/local-logs/ci-qa-smoke}"
RUN_ID="ci-$(date +%s)"
OUT="${REPORT_ROOT}/${RUN_ID}"
mkdir -p "$OUT"

print_qa_log_gate_diagnostics() {
  echo "=== QA server log gate (distinct Error messages) ===" >&2
  dotnet "$RUNNER_DLL" scan-server-logs "$LOGIN_LOG" "$ZONE_LOG" >&2 || true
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
  print_qa_log_gate_diagnostics
fi

if [[ "${FINEAGE_QA_SKIP_2A_MINI:-0}" != "1" && "$SMOKE_OK" -eq 1 ]]; then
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
    print_qa_log_gate_diagnostics
  fi
fi

if [[ "${FINEAGE_QA_SKIP_2C_MINI:-0}" != "1" && "$SMOKE_OK" -eq 1 ]]; then
  # smoke-2c-mini: L10 vs L1 gremlin → aCis penalized 13/0 (KillRewardFormula parity #1609).
  RUN_ID_2C="ci-2c-$(date +%s)"
  OUT_2C="${REPORT_ROOT}/${RUN_ID_2C}"
  mkdir -p "$OUT_2C"
  if ! dotnet "$RUNNER_DLL" run \
    --scenario "$SCENARIO_2C_MINI" \
    --report-dir "$OUT_2C" \
    --run-id "$RUN_ID_2C" \
    --login-log "$LOGIN_LOG" \
    --zone-log "$ZONE_LOG"; then
    SMOKE_OK=0
    print_qa_log_gate_diagnostics
  fi
fi

BASE_SMOKE_OK=$SMOKE_OK
if [[ "${FINEAGE_QA_SKIP_2B_MINI:-0}" != "1" && "$BASE_SMOKE_OK" -eq 1 ]]; then
  RUN_ID_2B_P="ci-2bp-$(date +%s)"
  OUT_2B_P="${REPORT_ROOT}/${RUN_ID_2B_P}"
  mkdir -p "$OUT_2B_P"
  if ! dotnet "$RUNNER_DLL" run \
    --scenario "$SCENARIO_2B_PARTY" \
    --report-dir "$OUT_2B_P" \
    --run-id "$RUN_ID_2B_P" \
    --login-log "$LOGIN_LOG" \
    --zone-log "$ZONE_LOG"; then
    SMOKE_OK=0
    print_qa_log_gate_diagnostics
  fi
fi

if [[ "${FINEAGE_QA_SKIP_2B_MINI:-0}" != "1" && "$BASE_SMOKE_OK" -eq 1 ]]; then
  RUN_ID_2B_C="ci-2bc-$(date +%s)"
  OUT_2B_C="${REPORT_ROOT}/${RUN_ID_2B_C}"
  mkdir -p "$OUT_2B_C"
  if ! dotnet "$RUNNER_DLL" run \
    --scenario "$SCENARIO_2B_CLAN" \
    --report-dir "$OUT_2B_C" \
    --run-id "$RUN_ID_2B_C" \
    --login-log "$LOGIN_LOG" \
    --zone-log "$ZONE_LOG"; then
    SMOKE_OK=0
    print_qa_log_gate_diagnostics
  fi
fi

if [[ "$SMOKE_OK" -eq 1 ]]; then
  echo "=== QA server log gate (post-smoke distinct errors) ==="
  dotnet "$RUNNER_DLL" scan-server-logs "$LOGIN_LOG" "$ZONE_LOG"
fi

./scripts/run-local-net.sh stop >/dev/null 2>&1 || true

echo "qa-report: ${OUT}/qa-report.md"
test -f "${OUT}/qa-report.json"
if [[ "$SMOKE_OK" -eq 0 ]]; then
  exit 1
fi