#!/usr/bin/env bash
# Generate or reuse the dev Net TCP TLS PEM pair and export FINEAGE_NET_TLS_* for Login/Zone.
# Safe to source from other scripts: does not enable `set -euo pipefail` for the caller's shell.
fineage_ensure_dev_net_tls() {
  local ROOT TLS_DIR CERT KEY stamp current pin
  ROOT="$(cd "$(dirname "${BASH_SOURCE[1]:-${BASH_SOURCE[0]}}")/.." && pwd)"
  if [[ -n "${FINEAGE_NET_TLS_DIR+x}" ]]; then
    if [[ -z "$FINEAGE_NET_TLS_DIR" ]]; then
      echo "FINEAGE_NET_TLS_DIR is set but empty" >&2
      return 1
    fi
    TLS_DIR="$FINEAGE_NET_TLS_DIR"
  else
    TLS_DIR="$ROOT/local-data/tls"
  fi
  if [[ -n "${FINEAGE_NET_TLS_CERT_PATH+x}" ]]; then
    if [[ -z "$FINEAGE_NET_TLS_CERT_PATH" ]]; then
      echo "FINEAGE_NET_TLS_CERT_PATH is set but empty" >&2
      return 1
    fi
    CERT="$FINEAGE_NET_TLS_CERT_PATH"
  else
    CERT="$TLS_DIR/net-server.crt"
  fi
  if [[ -n "${FINEAGE_NET_TLS_KEY_PATH+x}" ]]; then
    if [[ -z "$FINEAGE_NET_TLS_KEY_PATH" ]]; then
      echo "FINEAGE_NET_TLS_KEY_PATH is set but empty" >&2
      return 1
    fi
    KEY="$FINEAGE_NET_TLS_KEY_PATH"
  else
    KEY="$TLS_DIR/net-server.key"
  fi
  mkdir -p "$(dirname "$CERT")" "$(dirname "$KEY")"
  if [[ ! -f "$CERT" || ! -f "$KEY" ]]; then
    if ! command -v openssl >/dev/null 2>&1; then
      echo "openssl is required to create the dev Net TLS certificate" >&2
      return 1
    fi
    openssl req -x509 -newkey rsa:2048 -nodes \
      -keyout "$KEY" \
      -out "$CERT" \
      -days 8250 \
      -subj "/CN=Fineage Dev Net TLS" \
      -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" 2>/dev/null
  fi
  chmod 600 "$KEY" 2>/dev/null || true
  export FINEAGE_NET_TLS_CERT_PATH="$CERT"
  export FINEAGE_NET_TLS_KEY_PATH="$KEY"
  if [[ -n "${FINEAGE_NET_TLS_HANDSHAKE_DEADLINE_MS+x}" ]]; then
    if [[ -z "$FINEAGE_NET_TLS_HANDSHAKE_DEADLINE_MS" ]]; then
      echo "FINEAGE_NET_TLS_HANDSHAKE_DEADLINE_MS is set but empty" >&2
      return 1
    fi
  else
    export FINEAGE_NET_TLS_HANDSHAKE_DEADLINE_MS="10000"
  fi
  stamp="$TLS_DIR/.net-server-cert-mtime"
  current="$(stat -c %Y "$CERT" 2>/dev/null || stat -f %m "$CERT")"
  need_pin_refresh=0
  if [[ -n "${FINEAGE_NET_TLS_SPKI_PINS+x}" ]]; then
    if [[ -z "$FINEAGE_NET_TLS_SPKI_PINS" ]]; then
      echo "FINEAGE_NET_TLS_SPKI_PINS is set but empty" >&2
      return 1
    fi
  else
    need_pin_refresh=1
  fi
  if [[ "$need_pin_refresh" -eq 1 || ! -f "$stamp" || "$(cat "$stamp")" != "$current" ]]; then
    pin="$(
      openssl x509 -in "$CERT" -pubkey -noout \
        | openssl pkey -pubin -outform DER \
        | openssl dgst -sha256 -binary \
        | openssl base64
    )"
    export FINEAGE_NET_TLS_SPKI_PINS="$pin"
    echo "$current" > "$stamp"
  fi
}

# Load-test runners invoke Fineage.LoadTest in the parent shell (run-local-net only exports TLS in its
# subprocess). Use one ephemeral cert+pin per CI run; locally reuse local-data/tls unless overridden.
fineage_ensure_loadtest_net_tls() {
  local ROOT
  ROOT="$(cd "$(dirname "${BASH_SOURCE[1]:-${BASH_SOURCE[0]}}")/.." && pwd)"
  if [[ -n "${GITHUB_RUN_ID:-}" ]]; then
    if [[ -n "${FINEAGE_NET_TLS_DIR+x}" && -z "${FINEAGE_NET_TLS_DIR}" ]]; then
      echo "FINEAGE_NET_TLS_DIR is set but empty" >&2
      return 1
    fi
    export FINEAGE_NET_TLS_DIR="${FINEAGE_NET_TLS_DIR:-$ROOT/local-data/ci-net-tls-${GITHUB_RUN_ID}-${GITHUB_RUN_ATTEMPT:-0}}"
    mkdir -p "$FINEAGE_NET_TLS_DIR"
    unset FINEAGE_NET_TLS_CERT_PATH FINEAGE_NET_TLS_KEY_PATH FINEAGE_NET_TLS_SPKI_PINS
  fi
  fineage_ensure_dev_net_tls
}

if [[ "${BASH_SOURCE[0]}" == "${0}" ]]; then
  set -euo pipefail
  fineage_ensure_dev_net_tls
else
  fineage_ensure_dev_net_tls
fi