#!/usr/bin/env bash
# Wait until PostgreSQL accepts TCP queries on host:port (the same path Npgsql uses).
# The official postgres image runs a temporary initdb server on a unix socket only; socket
# readiness must not release callers. When --container is set, we also wait for init shutdown
# and the real server listening on IPv4, then require two consecutive TCP SELECT 1 probes.
set -euo pipefail

HOST=127.0.0.1
PORT=
USER=fineage
PASSWORD=
DATABASE=fineage
IMAGE=postgres:16-alpine
TIMEOUT=90
CONTAINER=

usage() {
  echo "usage: postgres-wait-tcp.sh --port PORT --password PASSWORD [--host HOST] [--user USER]" >&2
  echo "       [--database DB] [--image IMAGE] [--timeout SEC] [--container NAME]" >&2
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --host) HOST="$2"; shift 2;;
    --port) PORT="$2"; shift 2;;
    --user) USER="$2"; shift 2;;
    --password) PASSWORD="$2"; shift 2;;
    --database) DATABASE="$2"; shift 2;;
    --image) IMAGE="$2"; shift 2;;
    --timeout) TIMEOUT="$2"; shift 2;;
    --container) CONTAINER="$2"; shift 2;;
    -h|--help) usage; exit 0;;
    *) echo "postgres-wait-tcp.sh: unknown argument: $1" >&2; usage; exit 2;;
  esac
done

[[ -n "$PORT" ]] || { echo "postgres-wait-tcp.sh: required --port" >&2; exit 2; }
[[ -n "$PASSWORD" ]] || { echo "postgres-wait-tcp.sh: required --password" >&2; exit 2; }

port_open() {
  python3 - "$HOST" "$PORT" <<'PY'
import socket, sys
host, port = sys.argv[1], int(sys.argv[2])
s = socket.socket()
s.settimeout(0.5)
try:
    raise SystemExit(0 if s.connect_ex((host, port)) == 0 else 1)
finally:
    s.close()
PY
}

container_past_init() {
  [[ -z "$CONTAINER" ]] && return 0
  local logs
  logs="$(docker logs "$CONTAINER" 2>&1 || true)"
  if printf '%s\n' "$logs" | grep -Fq 'Skipping initialization'; then
    return 0
  fi
  if printf '%s\n' "$logs" | grep -Fq 'PostgreSQL init process complete' \
    && printf '%s\n' "$logs" | grep -qE 'listening on IPv4 address'; then
    return 0
  fi
  return 1
}

tcp_select1() {
  docker run --rm --network host -e PGPASSWORD="$PASSWORD" "$IMAGE" \
    psql -h "$HOST" -p "$PORT" -U "$USER" -d "$DATABASE" -Atqc 'SELECT 1' >/dev/null 2>&1
}

wait_past_init() {
  [[ -z "$CONTAINER" ]] && return 0
  local n=0
  while (( n < TIMEOUT )); do
    if container_past_init; then
      return 0
    fi
    sleep 1
    n=$((n + 1))
  done
  echo "postgres-wait-tcp.sh: container $CONTAINER did not finish init within ${TIMEOUT}s" >&2
  docker logs "$CONTAINER" >&2 || true
  return 1
}

wait_past_init

n=0
while (( n < TIMEOUT )); do
  if port_open && tcp_select1; then
    sleep 1
    if tcp_select1; then
      exit 0
    fi
  fi
  sleep 1
  n=$((n + 1))
done

echo "postgres-wait-tcp.sh: PostgreSQL did not accept TCP queries on ${HOST}:${PORT} within ${TIMEOUT}s" >&2
[[ -z "$CONTAINER" ]] || docker logs "$CONTAINER" >&2 || true
exit 1