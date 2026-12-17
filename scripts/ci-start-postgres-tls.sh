#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
tls_dir="/tmp/fineage-pg-tls"
"$root/scripts/postgres-generate-tls.sh" "$tls_dir" >/dev/null
# postgres:16-alpine runs as UID/GID 70; mount is read-only so certs must be world-readable.
chmod 755 "$tls_dir"
chmod 644 "$tls_dir/ca.crt" "$tls_dir/server.crt"
chown 70:70 "$tls_dir/server.key"
chmod 600 "$tls_dir/server.key"
container=fineage-ci-postgres
docker rm -f "$container" 2>/dev/null || true
docker run -d --name "$container" \
  -e POSTGRES_USER=fineage \
  -e POSTGRES_PASSWORD=fineage \
  -e POSTGRES_DB=fineage \
  -v "$tls_dir:/tls:ro" \
  -p 127.0.0.1:5432:5432 \
  postgres:16-alpine \
  postgres -c ssl=on -c ssl_cert_file=/tls/server.crt -c ssl_key_file=/tls/server.key >/dev/null
for _ in $(seq 1 60); do
  if docker exec "$container" pg_isready -U fineage -d fineage -h 127.0.0.1 >/dev/null 2>&1; then
    echo "FINEAGE_DATABASE_SSL_ROOT_CERT=$tls_dir/ca.crt"
    echo "FINEAGE_DATABASE_URL=Host=127.0.0.1;Port=5432;Database=fineage;Username=fineage;Password=fineage;SSL Mode=VerifyFull;Root Certificate=$tls_dir/ca.crt"
    echo "FINEAGE_DATABASE_MIGRATE_URL=Host=127.0.0.1;Port=5432;Database=fineage;Username=fineage;Password=fineage;SSL Mode=VerifyFull;Root Certificate=$tls_dir/ca.crt"
    exit 0
  fi
  sleep 1
done
echo "PostgreSQL with TLS did not become ready in time" >&2
docker logs "$container" >&2 || true
exit 1