# Ephemeral secrets for local scripts (sourced, not executed directly).
# No ${VAR:-default} — generates missing values per run.
fineage_run_secrets_file() {
  local root="${1:-.}"
  printf '%s' "${FINEAGE_RUN_SECRETS_FILE:-$root/local-data/local-run-secrets.env}"
}

fineage_ensure_run_secrets() {
  if [[ -z "${FINEAGE_HANDOFF_SECRET:-}" ]]; then
    FINEAGE_HANDOFF_SECRET="$(openssl rand -base64 48 | tr -d $'\n')"
    export FINEAGE_HANDOFF_SECRET
  fi
  if [[ -z "${FINEAGE_LOGIN_LOADTEST_PASSWORD:-}" ]]; then
    FINEAGE_LOGIN_LOADTEST_PASSWORD="$(openssl rand -base64 24 | tr -d $'\n')"
    export FINEAGE_LOGIN_LOADTEST_PASSWORD
  fi
  if [[ -z "${FINEAGE_SECURITY_LOG_IP_KEY:-}" ]]; then
    FINEAGE_SECURITY_LOG_IP_KEY="$(openssl rand -base64 32 | tr -d $'\n')"
    export FINEAGE_SECURITY_LOG_IP_KEY
  fi
  if [[ -z "${FINEAGE_DEVICE_TOKEN_HASH_KEY:-}" ]]; then
    FINEAGE_DEVICE_TOKEN_HASH_KEY="$(openssl rand -base64 32 | tr -d $'\n')"
    export FINEAGE_DEVICE_TOKEN_HASH_KEY
  fi
  if [[ -z "${FINEAGE_DEVICE_TOKEN_TTL_DAYS:-}" ]]; then
    export FINEAGE_DEVICE_TOKEN_TTL_DAYS=30
  fi
}

fineage_sync_postgres_password_from_database_url() {
  if [[ -n "${FINEAGE_DATABASE_URL:-}" ]] && [[ -z "${POSTGRES_PASSWORD:-}" ]]; then
    if [[ "$FINEAGE_DATABASE_URL" =~ Password=([^;\"]+) ]]; then
      export POSTGRES_PASSWORD="${BASH_REMATCH[1]}"
    fi
  fi
}

fineage_ensure_postgres_password() {
  if [[ -z "${POSTGRES_PASSWORD:-}" ]]; then
    POSTGRES_PASSWORD="$(openssl rand -base64 24 | tr -d $'\n')"
    export POSTGRES_PASSWORD
  fi
}

fineage_ensure_postgres_tls() {
  local root="${1:-.}"
  local tls_dir="$root/docker/postgres/tls"
  if [[ ! -f "$tls_dir/ca.crt" ]]; then
    "$root/scripts/postgres-generate-tls.sh" "$tls_dir" >/dev/null
  fi
  export FINEAGE_DATABASE_SSL_ROOT_CERT="$tls_dir/ca.crt"
}

fineage_ensure_database_url() {
  local root="${1:-.}"
  if [[ -n "${FINEAGE_DATABASE_URL:-}" ]]; then
    fineage_sync_postgres_password_from_database_url
    if [[ -z "${FINEAGE_DATABASE_SSL_ROOT_CERT:-}" ]]; then
      fineage_ensure_postgres_tls "$root"
    fi
    if [[ "$FINEAGE_DATABASE_URL" != *"SSL Mode="* && "$FINEAGE_DATABASE_URL" != *"Ssl Mode="* ]]; then
      FINEAGE_DATABASE_URL="${FINEAGE_DATABASE_URL};SSL Mode=VerifyFull;Root Certificate=${FINEAGE_DATABASE_SSL_ROOT_CERT}"
      export FINEAGE_DATABASE_URL
    fi
    if [[ -z "${FINEAGE_DATABASE_MIGRATE_URL:-}" ]]; then
      export FINEAGE_DATABASE_MIGRATE_URL="$FINEAGE_DATABASE_URL"
    fi
    return
  fi
  fineage_ensure_postgres_password
  fineage_ensure_postgres_tls "$root"
  FINEAGE_DATABASE_URL="Host=127.0.0.1;Port=5432;Database=fineage;Username=fineage;Password=${POSTGRES_PASSWORD};SSL Mode=VerifyFull;Root Certificate=${FINEAGE_DATABASE_SSL_ROOT_CERT}"
  export FINEAGE_DATABASE_URL
  export FINEAGE_DATABASE_MIGRATE_URL="$FINEAGE_DATABASE_URL"
}

fineage_persist_run_secrets() {
  local root="${1:-.}"
  local file
  file="$(fineage_run_secrets_file "$root")"
  mkdir -p "$(dirname "$file")"
  umask 077
  {
    printf 'FINEAGE_HANDOFF_SECRET=%q\n' "$FINEAGE_HANDOFF_SECRET"
    printf 'FINEAGE_LOGIN_LOADTEST_PASSWORD=%q\n' "$FINEAGE_LOGIN_LOADTEST_PASSWORD"
    printf 'FINEAGE_SECURITY_LOG_IP_KEY=%q\n' "$FINEAGE_SECURITY_LOG_IP_KEY"
    printf 'FINEAGE_DEVICE_TOKEN_HASH_KEY=%q\n' "$FINEAGE_DEVICE_TOKEN_HASH_KEY"
    printf 'FINEAGE_DEVICE_TOKEN_TTL_DAYS=%q\n' "$FINEAGE_DEVICE_TOKEN_TTL_DAYS"
    printf 'POSTGRES_PASSWORD=%q\n' "${POSTGRES_PASSWORD:-}"
    printf 'FINEAGE_DATABASE_URL=%q\n' "$FINEAGE_DATABASE_URL"
    printf 'FINEAGE_DATABASE_MIGRATE_URL=%q\n' "${FINEAGE_DATABASE_MIGRATE_URL:-$FINEAGE_DATABASE_URL}"
    printf 'FINEAGE_DATABASE_SSL_ROOT_CERT=%q\n' "${FINEAGE_DATABASE_SSL_ROOT_CERT:-}"
  } >"$file"
  chmod 600 "$file"
}

# Stable serialization for comparing persisted secret fields before/after migration.
fineage_run_secrets_snapshot() {
  printf '%q\n%q\n%q\n%q\n%q\n%q\n%q' \
    "${FINEAGE_HANDOFF_SECRET:-}" \
    "${FINEAGE_LOGIN_LOADTEST_PASSWORD:-}" \
    "${FINEAGE_SECURITY_LOG_IP_KEY:-}" \
    "${POSTGRES_PASSWORD:-}" \
    "${FINEAGE_DATABASE_URL:-}" \
    "${FINEAGE_DATABASE_MIGRATE_URL:-}" \
    "${FINEAGE_DATABASE_SSL_ROOT_CERT:-}"
}

# Load secrets written by run-local-net.sh so run-load-test.sh shares the same stack credentials.
fineage_load_or_ensure_run_secrets() {
  local root="${1:-.}"
  local file before after
  file="$(fineage_run_secrets_file "$root")"
  if [[ -f "$file" ]]; then
    # shellcheck disable=SC1090
    set -a
    source "$file"
    set +a
    fineage_sync_postgres_password_from_database_url
    before="$(fineage_run_secrets_snapshot)"
    fineage_ensure_run_secrets
    fineage_ensure_database_url "$root"
    after="$(fineage_run_secrets_snapshot)"
    if [[ "$before" != "$after" ]]; then
      fineage_persist_run_secrets "$root"
    fi
    return
  fi
  fineage_ensure_run_secrets
  fineage_ensure_database_url "$root"
  fineage_persist_run_secrets "$root"
}