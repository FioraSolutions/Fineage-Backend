#!/usr/bin/env bash
# Generate or reuse the dev Net TCP TLS PEM pair and export FINEAGE_NET_TLS_* for Login/Zone.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TLS_DIR="${FINEAGE_NET_TLS_DIR:-$ROOT/local-data/tls}"
CERT="${FINEAGE_NET_TLS_CERT_PATH:-$TLS_DIR/net-server.crt}"
KEY="${FINEAGE_NET_TLS_KEY_PATH:-$TLS_DIR/net-server.key}"
mkdir -p "$(dirname "$CERT")" "$(dirname "$KEY")"
if [[ ! -f "$CERT" || ! -f "$KEY" ]]; then
  if ! command -v openssl >/dev/null 2>&1; then
    echo "openssl is required to create the dev Net TLS certificate" >&2
    exit 1
  fi
  openssl req -x509 -newkey rsa:2048 -nodes \
    -keyout "$KEY" \
    -out "$CERT" \
    -days 8250 \
    -subj "/CN=Fineage Dev Net TLS" \
    -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" 2>/dev/null
fi
export FINEAGE_NET_TLS_CERT_PATH="$CERT"
export FINEAGE_NET_TLS_KEY_PATH="$KEY"
if [[ -z "${FINEAGE_NET_TLS_HANDSHAKE_DEADLINE_MS:-}" ]]; then
  export FINEAGE_NET_TLS_HANDSHAKE_DEADLINE_MS="10000"
fi
if [[ -z "${FINEAGE_NET_TLS_SPKI_PINS:-}" ]]; then
  export FINEAGE_NET_TLS_SPKI_PINS="$(
    openssl x509 -in "$CERT" -pubkey -noout \
      | openssl pkey -pubin -outform DER \
      | openssl dgst -sha256 -binary \
      | openssl base64
  )"
fi