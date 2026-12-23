#!/usr/bin/env bash
# Write ephemeral handoff and load-test passwords to GITHUB_ENV without logging values.
# Expects FINEAGE_DATABASE_* from .github/actions/postgres-tls-verifyfull when Postgres is required.
set -euo pipefail
github_env="${GITHUB_ENV:?GITHUB_ENV is required}"
root="$(cd "$(dirname "$0")/../.." && pwd)"
# shellcheck source=../../scripts/lib/run-secrets.sh
source "$root/scripts/lib/run-secrets.sh"

handoff="$(openssl rand -base64 48 | tr -d $'\n')"
loadtest_pw="$(openssl rand -base64 24 | tr -d $'\n')"

if [[ -n "${POSTGRES_PASSWORD:-}" ]]; then
  pg_password="$POSTGRES_PASSWORD"
else
  pg_password="$(openssl rand -base64 24 | tr -d $'\n')"
  printf '%s\n' "::add-mask::${pg_password}"
  printf '%s\n' "POSTGRES_PASSWORD=${pg_password}" >>"$github_env"
fi

if [[ -z "${FINEAGE_DATABASE_URL:-}" ]]; then
  POSTGRES_PASSWORD="$pg_password" fineage_ensure_database_url "$root"
  # shellcheck source=../../scripts/ci-github-env-set.sh
  source "$root/scripts/ci-github-env-set.sh"
  GITHUB_ENV="$github_env" ci_github_env_set FINEAGE_DATABASE_SSL_ROOT_CERT "${FINEAGE_DATABASE_SSL_ROOT_CERT:-}"
  GITHUB_ENV="$github_env" ci_github_env_set FINEAGE_DATABASE_URL "$FINEAGE_DATABASE_URL"
  GITHUB_ENV="$github_env" ci_github_env_set FINEAGE_DATABASE_MIGRATE_URL "${FINEAGE_DATABASE_MIGRATE_URL:-$FINEAGE_DATABASE_URL}"
fi

printf '%s\n' "::add-mask::${handoff}" "::add-mask::${loadtest_pw}"
printf '%s\n' \
  "FINEAGE_HANDOFF_SECRET=${handoff}" \
  "FINEAGE_LOGIN_LOADTEST_PASSWORD=${loadtest_pw}" >>"$github_env"

# Ephemeral Net TCP TLS (Login, Zone, and LoadTest bots share one cert + SPKI pin per CI run).
# shellcheck source=../../scripts/ensure-dev-net-tls.sh
source "$root/scripts/ensure-dev-net-tls.sh"
tls_dir="$root/local-data/ci-net-tls-${GITHUB_RUN_ID:-local}-${GITHUB_RUN_ATTEMPT:-0}"
mkdir -p "$tls_dir"
export FINEAGE_NET_TLS_DIR="$tls_dir"
unset FINEAGE_NET_TLS_CERT_PATH FINEAGE_NET_TLS_KEY_PATH FINEAGE_NET_TLS_SPKI_PINS
fineage_ensure_dev_net_tls
# shellcheck source=../../scripts/ci-github-env-set.sh
source "$root/scripts/ci-github-env-set.sh"
GITHUB_ENV="$github_env" ci_github_env_set FINEAGE_NET_TLS_CERT_PATH "$FINEAGE_NET_TLS_CERT_PATH"
GITHUB_ENV="$github_env" ci_github_env_set FINEAGE_NET_TLS_KEY_PATH "$FINEAGE_NET_TLS_KEY_PATH"
GITHUB_ENV="$github_env" ci_github_env_set FINEAGE_NET_TLS_HANDSHAKE_DEADLINE_MS "${FINEAGE_NET_TLS_HANDSHAKE_DEADLINE_MS}"
GITHUB_ENV="$github_env" ci_github_env_set FINEAGE_NET_TLS_SPKI_PINS "${FINEAGE_NET_TLS_SPKI_PINS}"