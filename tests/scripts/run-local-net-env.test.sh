#!/usr/bin/env bash
# Pins local Login HTTP env defaults in scripts/run-local-net.sh (no full stack start).
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$HERE/../.."
SCRIPT="$ROOT/scripts/run-local-net.sh"

grep -Fq 'export FINEAGE_HTTP_ALLOWED_ORIGINS="${FINEAGE_HTTP_ALLOWED_ORIGINS:-http://127.0.0.1:5080,http://localhost:5080}"' "$SCRIPT"
grep -Fq 'export FINEAGE_HTTP_TRUSTED_PROXIES="${FINEAGE_HTTP_TRUSTED_PROXIES:-127.0.0.0/8,::1/128}"' "$SCRIPT"
grep -Fq 'export FINEAGE_ZONE_ID="${FINEAGE_ZONE_ID:-zone-local}"' "$SCRIPT"

echo "run-local-net-env.test.sh: OK"