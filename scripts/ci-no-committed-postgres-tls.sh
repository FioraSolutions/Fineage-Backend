#!/usr/bin/env bash
# Fail if tracked private keys or generated certs exist under docker/postgres/tls/.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
tracked=$(git ls-files 'docker/postgres/tls/*.key' 'docker/postgres/tls/*.crt' 2>/dev/null || true)
if [[ -n "$tracked" ]]; then
  echo "Committed TLS material must not be tracked (use CI generate script):" >&2
  echo "$tracked" >&2
  exit 1
fi
echo "OK: no tracked docker/postgres/tls keys or certs"