#!/usr/bin/env bash
# Pins TCP readiness checks for disposable postgres containers (no Docker required).
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$HERE/../.."
WAIT="$ROOT/scripts/postgres-wait-tcp.sh"
DRILL="$ROOT/scripts/restore-drill.sh"
COMPOSE="$ROOT/docker-compose.yml"
CI_TLS="$ROOT/scripts/ci-start-postgres-tls.sh"

grep -Fq 'listening on IPv4 address' "$WAIT"
grep -Fq 'PostgreSQL init process complete' "$WAIT"
grep -Fq 'SELECT 1' "$WAIT"
grep -Fq -- '--network host' "$WAIT"
grep -Fq 'postgres-wait-tcp.sh' "$DRILL"
grep -Fq 'migrate_with_retry' "$DRILL"
grep -Fq 'migrate --database "$url"' "$DRILL"
grep -Fq 'env -u FINEAGE_DATABASE_MIGRATE_URL' "$DRILL"
grep -Fq 'migrate_with_retry "$DST_URL" "$RUN_DIR/migrate-plan.txt"' "$DRILL"
grep -Fq 'pg_isready -h 127.0.0.1' "$COMPOSE"
grep -Fq 'postgres-wait-tcp.sh' "$CI_TLS"

# Drill must not trust socket-only pg_isready inside the container.
if grep -E 'docker exec.*pg_isready' "$DRILL" | grep -v '127.0.0.1' >/dev/null; then
  echo "restore-drill.sh still has pg_isready without -h 127.0.0.1" >&2
  exit 1
fi

echo "postgres-wait-tcp.test.sh: OK"