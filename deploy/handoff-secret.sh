# shellcheck shell=bash
# Production handoff HMAC: single source is <app-root>/handoff.secret (not fineage.env).
# Sourced by deploy/run-login.sh, deploy/run-zone.sh, and deploy/release-switch.sh.

fineage_export_handoff_secret_from_file() {
  local root="$1"
  local secret_file="$root/handoff.secret"
  if [[ ! -f "$secret_file" ]]; then
    echo "handoff.secret is required at ${secret_file} (≥32 UTF-8 bytes). Generate with: openssl rand -base64 48 > handoff.secret" >&2
    return 1
  fi
  local secret
  secret="$(tr -d '\n\r' < "$secret_file")"
  if [[ -z "$secret" ]]; then
    echo "handoff.secret is empty; set a random secret (≥32 UTF-8 bytes)" >&2
    return 1
  fi
  local bytes
  bytes="$(printf '%s' "$secret" | LC_ALL=C wc -c | tr -d ' ')"
  if (( bytes < 32 )); then
    echo "handoff.secret must be at least 32 UTF-8 bytes (got ${bytes}). Regenerate with: openssl rand -base64 48 > handoff.secret" >&2
    return 1
  fi
  export FINEAGE_HANDOFF_SECRET="$secret"
}