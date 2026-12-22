#!/usr/bin/env bash
# deploy/handoff-secret.sh validation (whitespace, multiline, file mode).
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$HERE/../.."
# shellcheck source=../../deploy/handoff-secret.sh
source "$ROOT/deploy/handoff-secret.sh"
WORK="$(mktemp -d)"
cleanup() { rm -rf "$WORK"; }
trap cleanup EXIT

APP="$WORK/app"
mkdir -p "$APP"
secret_file="$APP/handoff.secret"

write_secret() {
  printf '%s' "$1" >"$secret_file"
  chmod 600 "$secret_file"
}

long_secret="$(openssl rand -base64 48 | tr -d $'\n')"

write_secret "$long_secret"
fineage_export_handoff_secret_from_file "$APP"
[[ "$FINEAGE_HANDOFF_SECRET" == "$long_secret" ]]

write_secret "$(printf '%*s' 40 '')"
if fineage_export_handoff_secret_from_file "$APP" 2>/dev/null; then
  echo "FAIL: whitespace-only handoff.secret must be rejected"
  exit 1
fi

write_secret $'line1\n'"${long_secret}"$'\nline2'
if fineage_export_handoff_secret_from_file "$APP" 2>/dev/null; then
  echo "FAIL: multiline handoff.secret must be rejected"
  exit 1
fi

write_secret "$long_secret"
chmod 644 "$secret_file"
if fineage_export_handoff_secret_from_file "$APP" 2>/dev/null; then
  echo "FAIL: world-readable handoff.secret must be rejected"
  exit 1
fi

echo "handoff-secret.test.sh: OK"