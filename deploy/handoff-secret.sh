# shellcheck shell=bash
# Production handoff HMAC: single source is <app-root>/handoff.secret (not fineage.env).
# Sourced by deploy/run-login.sh, deploy/run-zone.sh, and deploy/release-switch.sh.

fineage_handoff_secret_file_mode_ok() {
  local secret_file="$1"
  local perm=""
  if stat -c '%a' "$secret_file" &>/dev/null; then
    perm="$(stat -c '%a' "$secret_file")"
  elif stat -f '%OLp' "$secret_file" &>/dev/null; then
    perm="$(stat -f '%OLp' "$secret_file")"
  else
    echo "handoff.secret: cannot read file mode for ${secret_file}" >&2
    return 1
  fi
  if [[ "${perm: -2}" != "00" ]]; then
    echo "handoff.secret must not be readable by group or other (mode ends in 00); got ${perm}" >&2
    return 1
  fi
  if [[ "$perm" != 600 && "$perm" != 400 ]]; then
    echo "handoff.secret must be mode 0600 or 0400; got ${perm}" >&2
    return 1
  fi
}

fineage_export_handoff_secret_from_file() {
  local root="$1"
  local secret_file="$root/handoff.secret"
  if [[ ! -f "$secret_file" ]]; then
    echo "handoff.secret is required at ${secret_file} (≥32 UTF-8 bytes). Generate with: openssl rand -base64 48 > handoff.secret" >&2
    return 1
  fi
  fineage_handoff_secret_file_mode_ok "$secret_file" || return 1
  local raw secret
  raw="$(<"$secret_file")"
  secret="${raw%$'\n'}"
  secret="${secret%$'\r'}"
  if [[ "$secret" == *$'\n'* ]] || [[ "$secret" == *$'\r'* ]]; then
    echo "handoff.secret must be a single line (no embedded newlines)" >&2
    return 1
  fi
  if [[ "$secret" =~ ^[[:space:]]*$ ]]; then
    echo "handoff.secret is empty or whitespace-only; set a random secret (≥32 UTF-8 bytes)" >&2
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