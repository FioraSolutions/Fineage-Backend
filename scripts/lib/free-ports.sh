# Ephemeral loopback TCP ports for local drills (sourced, not executed directly).
# allocate_ephemeral_ports binds N sockets in one Python process so port numbers cannot repeat
# before callers read them (see #1592).

allocate_ephemeral_ports() {
  local count="${1:?allocate_ephemeral_ports: port count required}"
  python3 - "$count" <<'PY'
import socket, sys

n = int(sys.argv[1])
if n < 1:
    raise SystemExit("allocate_ephemeral_ports: count must be >= 1")
socks = []
try:
    for _ in range(n):
        s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        s.bind(("127.0.0.1", 0))
        socks.append(s)
    ports = [s.getsockname()[1] for s in socks]
    if len(set(ports)) != n:
        raise SystemExit(f"allocate_ephemeral_ports: duplicate port in {ports!r}")
    for p in ports:
        print(p)
finally:
    for s in socks:
        try:
            s.close()
        except OSError:
            pass
PY
}

# Bash 3.2 / macOS safe: parse newline-separated ports from allocate_ephemeral_ports stdout.
# Usage: fineage_assign_ephemeral_ports_from_raw <count> "<raw>" VAR1 VAR2 ...
fineage_assign_ephemeral_ports_from_raw() {
  local expect="$1"
  local raw="$2"
  shift 2
  local ports=()
  local line
  while IFS= read -r line || [[ -n "$line" ]]; do
    [[ -z "$line" ]] && continue
    ports+=("$line")
  done <<<"$raw"
  if (( ${#ports[@]} != expect )); then
    echo "fineage_assign_ephemeral_ports_from_raw: expected $expect ports, got ${#ports[@]}" >&2
    return 1
  fi
  local i=0 name
  for name in "$@"; do
    if (( i >= ${#ports[@]} )); then
      echo "fineage_assign_ephemeral_ports_from_raw: not enough variable names for ${#ports[@]} ports" >&2
      return 1
    fi
    printf -v "$name" '%s' "${ports[$i]}"
    i=$((i + 1))
  done
  if (( i != ${#ports[@]} )); then
    echo "fineage_assign_ephemeral_ports_from_raw: $(( ${#ports[@]} - i )) port(s) had no variable name" >&2
    return 1
  fi
}

fineage_report_ephemeral_bind_failure() {
  local logfile="$1"
  local varname="$2"
  local port="$3"
  local service="$4"
  [[ -f "$logfile" ]] || return 0
  if grep -qE 'listen failed|Address already in use|EADDRINUSE' "$logfile" 2>/dev/null; then
    printf 'bind collision: %s could not bind 127.0.0.1:%s (ephemeral %s=%s); port taken before process listen\n' \
      "$service" "$port" "$varname" "$port" >&2
  fi
}