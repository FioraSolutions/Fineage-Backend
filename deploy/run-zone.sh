#!/usr/bin/env bash
# Restart Fineage Zone from the deploy layout (see deploy/deploy-to-host.sh).
# Public port: Net TCP 9777 (FINEAGE_NET_ZONE_PORT). Net (PacketEnvelope) is the only client
# transport; the legacy MessagePack V2 listener is gone.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT"
mkdir -p logs data

if [[ -f "$ROOT/fineage.env" ]]; then
  set -a
  # shellcheck disable=SC1091
  source "$ROOT/fineage.env"
  set +a
fi

# Deployed zones are production: wildcard GM allowlists are rejected unless explicitly overridden.
export FINEAGE_ENV="${FINEAGE_ENV:-production}"

# Handoff HMAC: only handoff.secret at app root (see deploy/handoff-secret.sh). Ignore any FINEAGE_HANDOFF_SECRET in fineage.env.
unset FINEAGE_HANDOFF_SECRET
# shellcheck disable=SC1091
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/handoff-secret.sh"
fineage_export_handoff_secret_from_file "$ROOT"

STATE_DIR="${FINEAGE_STATE_DIR:-$ROOT/data}"
BIND="${FINEAGE_BIND:-0.0.0.0}"
NET_ZONE_PORT="${FINEAGE_NET_ZONE_PORT:-9777}"

# Production boot loads region files. Set FINEAGE_GEODATA_REQUIRED=0 only to keep stub geo.
case "${FINEAGE_GEODATA_REQUIRED:-1}" in
  0|false|FALSE|no|NO|off|OFF) export FINEAGE_GEODATA_REQUIRED=0 ;;
  *)
    export FINEAGE_GEODATA_REQUIRED=1
    export FINEAGE_GEODATA_DIR="${FINEAGE_GEODATA_DIR:-$ROOT/data/geodata}"
    FETCH=""
    for candidate in "$ROOT/fetch-geodata.sh" "$ROOT/../scripts/fetch-geodata.sh"; do
      if [[ -f "$candidate" ]]; then
        FETCH="$candidate"
        break
      fi
    done
    if [[ -z "$FETCH" ]]; then
      echo "missing fetch-geodata.sh; cannot load region files into $FINEAGE_GEODATA_DIR" >&2
      exit 1
    fi
    bash "$FETCH"
    ;;
esac

BIN="$ROOT/zone/Fineage.Zone"
if [[ ! -x "$BIN" ]]; then
  echo "missing executable: $BIN" >&2
  exit 1
fi

# Match any running Fineage.Zone (started as ./zone/... or absolute path) — an absolute-path
# pgrep missed relative launches, so the old process kept the port and new builds never ran.
PATTERN='(^|/)Fineage.Zone( |$)'
if pgrep -f "$PATTERN" >/dev/null 2>&1; then
  pkill -f "$PATTERN" || true
  for _ in $(seq 1 20); do
    pgrep -f "$PATTERN" >/dev/null 2>&1 || break
    sleep 0.5
  done
  pkill -9 -f "$PATTERN" 2>/dev/null || true
fi

nohup "$BIN" \
  --bind "$BIND" \
  --state-dir "$STATE_DIR" \
  >>"$ROOT/logs/zone.log" 2>&1 &
echo $! >"$ROOT/logs/zone.pid"
echo "Fineage.Zone pid $(cat "$ROOT/logs/zone.pid") net ${BIND}:${NET_ZONE_PORT}"