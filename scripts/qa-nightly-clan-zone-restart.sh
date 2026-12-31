#!/usr/bin/env bash
# Nightly #1568 regression: clan survives offline member across zone restart; dissolve while offline.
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
export FINEAGE_STARTING_LEVEL=10 FINEAGE_TRAINER_SP_LEARN=0 FINEAGE_GEODATA_REQUIRED=0
export FINEAGE_ZONE_LOADTEST_TELEPORT=1
RUN_ID="${QA_CLAN_RESTART_RUN_ID:-clan-restart-$(date +%s)}"
export QA_CLAN_RESTART_RUN_ID="$RUN_ID"
PHASE1="${ROOT}/tools/Fineage.QaBots/Scenarios/nightly-clan-zone-restart-phase1.yaml"
PHASE2="${ROOT}/tools/Fineage.QaBots/Scenarios/nightly-clan-zone-restart-phase2.yaml"
RUNNER_DLL="${ROOT}/tools/Fineage.QaBots.Runner/bin/Release/net10.0/Fineage.QaBots.Runner.dll"
dotnet build "$ROOT/tools/Fineage.QaBots.Runner" -c Release -v q -nologo
./scripts/run-local-net.sh stop >/dev/null 2>&1 || true
./scripts/run-local-net.sh start
dotnet "$RUNNER_DLL" run --scenario "$PHASE1" --report-dir "$ROOT/local-logs/qa/clan-restart" --run-id "$RUN_ID"
if [[ -f local-logs/zone-net.pid ]]; then
  pid="$(cat local-logs/zone-net.pid)"
  kill "$pid" 2>/dev/null || true
  rm -f local-logs/zone-net.pid
  sleep 2
fi
export FINEAGE_BUILD_CONFIGURATION="${FINEAGE_BUILD_CONFIGURATION:-Debug}"
# shellcheck disable=SC1091
source "$ROOT/scripts/run-local-net.sh" 2>/dev/null || true
ZONE_BIN="$ROOT/src/Fineage.Zone/bin/${FINEAGE_BUILD_CONFIGURATION}/net10.0/Fineage.Zone"
ZONE_DLL="$ROOT/src/Fineage.Zone/bin/${FINEAGE_BUILD_CONFIGURATION}/net10.0/Fineage.Zone.dll"
export FINEAGE_NET_ZONE_PORT="${FINEAGE_NET_ZONE_PORT:-9777}"
if [[ -x "$ZONE_BIN" ]]; then ZONE_CMD=("$ZONE_BIN")
else ZONE_CMD=(dotnet "$ZONE_DLL"); fi
nohup "${ZONE_CMD[@]}" --bind 0.0.0.0 --port "$FINEAGE_NET_ZONE_PORT" --state-dir local-data \
  >>local-logs/zone-net.log 2>&1 &
echo $! >local-logs/zone-net.pid
for _ in $(seq 1 90); do
  sleep 1
  python3 -c "import socket;s=socket.socket();s.settimeout(1);exit(0 if s.connect_ex(('127.0.0.1',int('${FINEAGE_NET_ZONE_PORT}')))==0 else 1)" && break
done
dotnet "$RUNNER_DLL" run --scenario "$PHASE2" --report-dir "$ROOT/local-logs/qa/clan-restart" --run-id "$RUN_ID-phase2"
./scripts/run-local-net.sh stop >/dev/null 2>&1 || true
echo "clan zone restart scenario complete runId=$RUN_ID"