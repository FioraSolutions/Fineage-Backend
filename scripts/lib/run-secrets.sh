# Ephemeral secrets for local scripts (sourced, not executed directly).
# No ${VAR:-default} — generates missing values per run.
fineage_ensure_run_secrets() {
  if [[ -z "${FINEAGE_HANDOFF_SECRET:-}" ]]; then
    FINEAGE_HANDOFF_SECRET="$(openssl rand -base64 48 | tr -d $'\n')"
    export FINEAGE_HANDOFF_SECRET
  fi
  if [[ -z "${FINEAGE_LOGIN_LOADTEST_PASSWORD:-}" ]]; then
    FINEAGE_LOGIN_LOADTEST_PASSWORD="$(openssl rand -base64 24 | tr -d $'\n')"
    export FINEAGE_LOGIN_LOADTEST_PASSWORD
  fi
}

fineage_ensure_postgres_password() {
  if [[ -z "${POSTGRES_PASSWORD:-}" ]]; then
    POSTGRES_PASSWORD="$(openssl rand -base64 24 | tr -d $'\n')"
    export POSTGRES_PASSWORD
  fi
}

fineage_ensure_database_url() {
  fineage_ensure_postgres_password
  if [[ -z "${FINEAGE_DATABASE_URL:-}" ]]; then
    FINEAGE_DATABASE_URL="Host=127.0.0.1;Port=5432;Database=fineage;Username=fineage;Password=${POSTGRES_PASSWORD}"
    export FINEAGE_DATABASE_URL
  fi
}