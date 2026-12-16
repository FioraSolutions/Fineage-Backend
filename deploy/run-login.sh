#!/usr/bin/env bash
# Restart Fineage Login from the deploy layout (see deploy/deploy-to-host.sh).
# Public ports: Net TCP 9106 (FINEAGE_NET_LOGIN_PORT), HTTP 5080 (FINEAGE_LOGIN_HTTP_PORT).
# Net (PacketEnvelope) is the only client transport; the legacy MessagePack V2 listener is gone.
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

# Handoff HMAC: only handoff.secret at app root (see deploy/handoff-secret.sh). Ignore any FINEAGE_HANDOFF_SECRET in fineage.env.
unset FINEAGE_HANDOFF_SECRET
# shellcheck disable=SC1091
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/handoff-secret.sh"
fineage_export_handoff_secret_from_file "$ROOT"

STATE_DIR="${FINEAGE_STATE_DIR:-$ROOT/data}"
HTTP_PORT="${FINEAGE_LOGIN_HTTP_PORT:-5080}"
BIND="${FINEAGE_BIND:-0.0.0.0}"
NET_LOGIN_PORT="${FINEAGE_NET_LOGIN_PORT:-9106}"

BIN="$ROOT/login/Fineage.Login"
if [[ ! -x "$BIN" ]]; then
  echo "missing executable: $BIN" >&2
  exit 1
fi

# Match any running Fineage.Login (started as ./login/... or absolute path) — an absolute-path
# pgrep missed relative launches, so the old process kept the port and new builds never ran.
PATTERN='(^|/)Fineage.Login( |$)'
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
  --http-port "$HTTP_PORT" \
  >>"$ROOT/logs/login.log" 2>&1 &
echo $! >"$ROOT/logs/login.pid"
echo "Fineage.Login pid $(cat "$ROOT/logs/login.pid") net ${BIND}:${NET_LOGIN_PORT} http ${HTTP_PORT}"