#!/usr/bin/env bash
# Generate a dev/CI PostgreSQL TLS CA + server certificate for localhost.
set -euo pipefail
out_dir="${1:?output directory required}"
mkdir -p "$out_dir"
chmod 755 "$out_dir"
ca_key="$out_dir/ca.key"
ca_crt="$out_dir/ca.crt"
srv_key="$out_dir/server.key"
srv_csr="$out_dir/server.csr"
srv_crt="$out_dir/server.crt"
if [[ -f "$ca_crt" && -f "$srv_crt" && -f "$srv_key" ]]; then
  exit 0
fi
openssl req -x509 -newkey rsa:2048 -nodes -days 3650 \
  -subj "/CN=Fineage dev PostgreSQL CA" \
  -keyout "$ca_key" -out "$ca_crt" 2>/dev/null
openssl req -newkey rsa:2048 -nodes \
  -subj "/CN=localhost" \
  -keyout "$srv_key" -out "$srv_csr" 2>/dev/null
openssl x509 -req -in "$srv_csr" -CA "$ca_crt" -CAkey "$ca_key" -CAcreateserial \
  -out "$srv_crt" -days 825 \
  -extfile <(printf '%s\n' 'subjectAltName=DNS:localhost,IP:127.0.0.1') 2>/dev/null
chmod 644 "$ca_crt" "$srv_crt"
chown 70:70 "$srv_key" 2>/dev/null || true
chmod 600 "$ca_key" "$srv_key"
rm -f "$srv_csr" "$out_dir/ca.srl"
echo "$out_dir"