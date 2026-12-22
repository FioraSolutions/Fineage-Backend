#!/usr/bin/env bash
# Migrates a pre-SEC-11/12 local-run-secrets.env without clobbering existing secrets.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$HERE/../.."
# shellcheck source=../../scripts/lib/run-secrets.sh
source "$ROOT/scripts/lib/run-secrets.sh"

WORK="$(mktemp -d)"
cleanup() { rm -rf "$WORK"; }
trap cleanup EXIT

export FINEAGE_RUN_SECRETS_FILE="$WORK/local-run-secrets.env"
LEGACY_HANDOFF='legacy-handoff-secret-must-stay-unchanged-48charsbase64=='
LEGACY_PG_PW='legacy-postgres-password-stays'
LEGACY_DB_URL='Host=127.0.0.1;Port=5432;Database=fineage;Username=fineage;Password='"$LEGACY_PG_PW"

umask 077
{
  printf 'FINEAGE_HANDOFF_SECRET=%q\n' "$LEGACY_HANDOFF"
  printf 'POSTGRES_PASSWORD=%q\n' "$LEGACY_PG_PW"
  printf 'FINEAGE_DATABASE_URL=%q\n' "$LEGACY_DB_URL"
} >"$FINEAGE_RUN_SECRETS_FILE"
chmod 600 "$FINEAGE_RUN_SECRETS_FILE"

# CI jobs export FINEAGE_DATABASE_* for integration tests; this fixture must exercise
# legacy migration from the file alone (production still honors an explicit migrate URL).
unset FINEAGE_DATABASE_URL FINEAGE_DATABASE_MIGRATE_URL FINEAGE_DATABASE_SSL_ROOT_CERT

fineage_load_or_ensure_run_secrets "$ROOT"

[[ "$FINEAGE_HANDOFF_SECRET" == "$LEGACY_HANDOFF" ]] || {
  echo "FAIL: FINEAGE_HANDOFF_SECRET was overwritten"
  exit 1
}
[[ "$POSTGRES_PASSWORD" == "$LEGACY_PG_PW" ]] || {
  echo "FAIL: POSTGRES_PASSWORD was overwritten"
  exit 1
}
[[ -n "${FINEAGE_SECURITY_LOG_IP_KEY:-}" ]] || {
  echo "FAIL: FINEAGE_SECURITY_LOG_IP_KEY missing after migration"
  exit 1
}
[[ -n "${FINEAGE_DATABASE_SSL_ROOT_CERT:-}" ]] || {
  echo "FAIL: FINEAGE_DATABASE_SSL_ROOT_CERT missing after migration"
  exit 1
}
[[ -f "$FINEAGE_DATABASE_SSL_ROOT_CERT" ]] || {
  echo "FAIL: TLS root cert file does not exist"
  exit 1
}
[[ "$FINEAGE_DATABASE_URL" == *"SSL Mode=VerifyFull"* ]] || {
  echo "FAIL: FINEAGE_DATABASE_URL missing VerifyFull TLS"
  exit 1
}
[[ "$FINEAGE_DATABASE_URL" == *"Root Certificate="* ]] || {
  echo "FAIL: FINEAGE_DATABASE_URL missing Root Certificate"
  exit 1
}
[[ "$FINEAGE_DATABASE_MIGRATE_URL" == "$FINEAGE_DATABASE_URL" ]] || {
  echo "FAIL: FINEAGE_DATABASE_MIGRATE_URL not aligned with TLS URL"
  exit 1
}
[[ -f "$FINEAGE_RUN_SECRETS_FILE" ]] || {
  echo "FAIL: secrets file not re-persisted"
  exit 1
}
mode="$(stat -c '%a' "$FINEAGE_RUN_SECRETS_FILE" 2>/dev/null || stat -f '%OLp' "$FINEAGE_RUN_SECRETS_FILE")"
[[ "$mode" == "600" ]] || {
  echo "FAIL: secrets file mode is $mode, expected 600"
  exit 1
}

# shellcheck disable=SC1090
set -a
source "$FINEAGE_RUN_SECRETS_FILE"
set +a
[[ "$FINEAGE_HANDOFF_SECRET" == "$LEGACY_HANDOFF" ]]
[[ "$POSTGRES_PASSWORD" == "$LEGACY_PG_PW" ]]
[[ "$FINEAGE_DATABASE_URL" == *"SSL Mode=VerifyFull"* ]]

echo "run-secrets.test.sh: OK"