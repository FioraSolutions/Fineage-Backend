#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
# shellcheck source=ci-github-env-set.sh
source "$root/scripts/ci-github-env-set.sh"

write_github_env=0
for arg in "$@"; do
  if [[ "$arg" == "--write-github-env" ]]; then
    write_github_env=1
  fi
done

pg_user="${POSTGRES_USER:-fineage}"
pg_password="${POSTGRES_PASSWORD:-fineage}"
pg_db="${POSTGRES_DB:-fineage}"

tls_dir="/tmp/fineage-pg-tls"
"$root/scripts/postgres-generate-tls.sh" "$tls_dir" >/dev/null
chmod 755 "$tls_dir"
chmod 644 "$tls_dir/ca.crt" "$tls_dir/server.crt"
chmod 600 "$tls_dir/server.key"

container=fineage-ci-postgres
docker rm -f "$container" 2>/dev/null || true

# Copy TLS material inside the container as postgres (UID 70). Host chown to 70:70 fails on GitHub-hosted runners.
docker run -d --name "$container" \
  -e POSTGRES_USER="$pg_user" \
  -e POSTGRES_PASSWORD="$pg_password" \
  -e POSTGRES_DB="$pg_db" \
  -v "$tls_dir:/tls:ro" \
  -p 127.0.0.1:5432:5432 \
  postgres:16-alpine \
  bash -ec '
    install -d -o postgres -g postgres -m 0700 /var/lib/postgresql/tls
    install -o postgres -g postgres -m 0600 /tls/server.key /var/lib/postgresql/tls/server.key
    install -o postgres -g postgres -m 0644 /tls/server.crt /var/lib/postgresql/tls/server.crt
    exec docker-entrypoint.sh postgres \
      -c ssl=on \
      -c ssl_cert_file=/var/lib/postgresql/tls/server.crt \
      -c ssl_key_file=/var/lib/postgresql/tls/server.key \
      -c max_connections=300
  ' >/dev/null

if ! bash "$root/scripts/postgres-wait-tcp.sh" \
  --host 127.0.0.1 --port 5432 \
  --user "$pg_user" --password "$pg_password" --database "$pg_db" \
  --image postgres:16-alpine --container "$container" --timeout 60; then
  echo "PostgreSQL with TLS did not become ready in time" >&2
  exit 1
fi

ssl_root="$tls_dir/ca.crt"
db_url="Host=127.0.0.1;Port=5432;Database=${pg_db};Username=${pg_user};Password=${pg_password};SSL Mode=VerifyFull;Root Certificate=${ssl_root}"
migrate_url="$db_url"

if [[ "$write_github_env" -eq 1 ]]; then
  if [[ -z "${GITHUB_ENV:-}" ]]; then
    echo "ci-start-postgres-tls.sh: --write-github-env requires GITHUB_ENV" >&2
    exit 1
  fi
  ci_github_env_set FINEAGE_DATABASE_SSL_ROOT_CERT "$ssl_root"
  ci_github_env_set FINEAGE_DATABASE_URL "$db_url"
  ci_github_env_set FINEAGE_DATABASE_MIGRATE_URL "$migrate_url"
else
  echo "FINEAGE_DATABASE_SSL_ROOT_CERT=$ssl_root"
  echo "FINEAGE_DATABASE_URL=$db_url"
  echo "FINEAGE_DATABASE_MIGRATE_URL=$migrate_url"
fi