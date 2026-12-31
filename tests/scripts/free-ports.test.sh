#!/usr/bin/env bash
# scripts/lib/free-ports.sh must return N distinct ephemeral ports every time (#1592).
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$HERE/../.."
# shellcheck source=../../scripts/lib/free-ports.sh
source "$ROOT/scripts/lib/free-ports.sh"

run=0
while (( run < 100 )); do
  run=$((run + 1))
  raw="$(allocate_ephemeral_ports 6)" || {
    echo "FAIL: allocate_ephemeral_ports 6 exited non-zero on iteration $run"
    exit 1
  }
  ports=()
  line=""
  while IFS= read -r line || [[ -n "$line" ]]; do
    [[ -z "$line" ]] && continue
    ports+=("$line")
  done <<<"$raw"
  if (( ${#ports[@]} != 6 )); then
    echo "FAIL: iteration $run expected 6 ports, got ${#ports[@]}: $raw"
    exit 1
  fi
  seen="$(printf '%s\n' "${ports[@]}" | sort -u | wc -l | tr -d ' ')"
  if [[ "$seen" != "6" ]]; then
    echo "FAIL: iteration $run ports not distinct: ${ports[*]}"
    exit 1
  fi
done

echo "free-ports.test.sh: OK (${run} iterations)"