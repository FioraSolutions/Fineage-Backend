#!/usr/bin/env bash
# Write ephemeral handoff, load-test, and database passwords to GITHUB_ENV without logging values.
set -euo pipefail
github_env="${GITHUB_ENV:?GITHUB_ENV is required}"

handoff="$(openssl rand -base64 48 | tr -d $'\n')"
loadtest_pw="$(openssl rand -base64 24 | tr -d $'\n')"
if [[ -n "${POSTGRES_PASSWORD:-}" ]]; then
  pg_password="$POSTGRES_PASSWORD"
else
  pg_password="$(openssl rand -base64 24 | tr -d $'\n')"
  printf '%s\n' "::add-mask::${pg_password}"
  printf '%s\n' "POSTGRES_PASSWORD=${pg_password}" >>"$github_env"
fi
db_url="Host=127.0.0.1;Port=5432;Database=fineage;Username=fineage;Password=${pg_password}"

printf '%s\n' "::add-mask::${handoff}" "::add-mask::${loadtest_pw}"
printf '%s\n' \
  "FINEAGE_HANDOFF_SECRET=${handoff}" \
  "FINEAGE_LOGIN_LOADTEST_PASSWORD=${loadtest_pw}" \
  "FINEAGE_DATABASE_URL=${db_url}" >>"$github_env"