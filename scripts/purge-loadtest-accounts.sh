#!/usr/bin/env bash
# Remove load-test bot accounts (and their characters / economy journal) from Postgres so a matrix
# scenario does not inherit prior scenarios' ledgers and bags. Must run while Login+Zone are stopped:
# Login keeps accounts in memory at boot while TryGetCredential reads SQL — purging after start made
# AccountExists true but credentials missing (invalid_credentials on RegisterIfMissing=false path).
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# shellcheck source=lib/run-secrets.sh
source "$ROOT/scripts/lib/run-secrets.sh"
fineage_load_or_ensure_run_secrets "$ROOT"

PREFIX="${FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX:-}"
if [[ -z "$PREFIX" ]]; then
  exit 0
fi

if [[ -z "${POSTGRES_PASSWORD:-}" ]]; then
  echo "purge-loadtest-accounts: POSTGRES_PASSWORD unset; skipping" >&2
  exit 0
fi

export PGPASSWORD="$POSTGRES_PASSWORD"
escaped_prefix="${PREFIX//\'/\'\'}"
psql -h 127.0.0.1 -U fineage -d fineage -v ON_ERROR_STOP=1 -q <<SQL
DO \$\$
BEGIN
  IF to_regclass('public.accounts') IS NULL THEN
    RETURN;
  END IF;
  IF to_regclass('public.zone_tickets') IS NOT NULL THEN
    EXECUTE format('DELETE FROM zone_tickets WHERE lower(account_id) LIKE lower(%L)', '${escaped_prefix}%%');
  END IF;
  IF to_regclass('public.account_session_leases') IS NOT NULL THEN
    EXECUTE format('DELETE FROM account_session_leases WHERE lower(account_id) LIKE lower(%L)', '${escaped_prefix}%%');
  END IF;
  IF to_regclass('public.characters') IS NOT NULL THEN
    EXECUTE format('DELETE FROM characters WHERE lower(account) LIKE lower(%L)', '${escaped_prefix}%%');
  END IF;
  EXECUTE format('DELETE FROM accounts WHERE name LIKE %L', '${escaped_prefix}%%');
  IF to_regclass('public.economy_ledger') IS NOT NULL THEN
    ALTER TABLE economy_ledger DISABLE TRIGGER economy_ledger_no_mutate;
    DELETE FROM economy_ledger;
    ALTER TABLE economy_ledger ENABLE TRIGGER economy_ledger_no_mutate;
  END IF;
END \$\$;
SQL