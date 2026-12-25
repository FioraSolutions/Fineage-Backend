# PostgreSQL privileges and TLS (SEC-12, #1317)

Fineage shares one PostgreSQL database between Login and Zone. Production must use **separate runtime roles**, a **dedicated migration role**, **TLS `VerifyFull`**, and **opaque handoff ticket consumption** through a `SECURITY DEFINER` function so Zone does not need broad access to credential tables for ticket consume.

## Roles

| Role | Purpose |
|------|---------|
| `fineage_migrate` | Applies `src/Fineage.Accounts/Persistence/Migrations/*.sql`, owns `fineage_consume_zone_ticket` |
| `fineage_login` | Login runtime: accounts (full), characters, `zone_tickets` insert/prune, ledger, world state, `store_snapshot` backup (scrubbed — login reads credentials from `accounts` only) |
| `fineage_zone` | Zone runtime: gameplay tables; **no** direct DML on `zone_tickets`; **no** read of `accounts.password_hash` / `password_salt` / `iterations`; **no** access to `store_snapshot` (clan/castle graph loads from normalized SQL; migration `033`) |

Migration `030_postgres_roles_zone_consume.sql` creates roles and grants. Set passwords outside the migration (fail-closed: roles cannot log in until provisioned).

Bootstrap on empty clusters:

```bash
# As the database superuser after first migrate:
psql "$DATABASE_ADMIN_URL" -f scripts/postgres-provision-role-passwords.sql
```

The provision script reads passwords from the environment (`FINEAGE_PG_LOGIN_PASSWORD`, `FINEAGE_PG_ZONE_PASSWORD`, `FINEAGE_PG_MIGRATE_PASSWORD`). Do not commit passwords.

### One-time ownership transfer (existing databases)

If tables or sequences were first created by a PostgreSQL superuser (or any role other than `fineage_migrate`), `Fineage.Login migrate` and migrations that call `ALTER … OWNER TO fineage_migrate` (for example sequence ownership in migration `033`) can fail with **`must be owner of …`**.

Run this **once** as a cluster superuser on the Fineage database, then re-run migrate:

```sql
-- Replace my_fineage_db with your database name.
\c my_fineage_db

DO $$
DECLARE
  r record;
BEGIN
  FOR r IN
    SELECT format('%I.%I', n.nspname, c.relname) AS fqname,
           c.relkind
      FROM pg_class c
      JOIN pg_namespace n ON n.oid = c.relnamespace
     WHERE n.nspname = 'public'
       AND c.relkind IN ('r', 'S', 'v', 'm')
  LOOP
    IF r.relkind = 'S' THEN
      EXECUTE format('ALTER SEQUENCE %s OWNER TO fineage_migrate', r.fqname);
    ELSE
      EXECUTE format('ALTER TABLE %s OWNER TO fineage_migrate', r.fqname);
    END IF;
  END LOOP;

  EXECUTE 'ALTER TABLE public.schema_migrations OWNER TO fineage_migrate';
END $$;
```

After ownership matches `fineage_migrate`, runtime roles keep the grants from migrations `030`–`034`; only object owner was wrong.

## Connection environment variables

| Variable | Use |
|----------|-----|
| `FINEAGE_DATABASE_URL` | **Runtime** connection for the process (Login uses `Username=fineage_login`, Zone uses `Username=fineage_zone`). Must include `SSL Mode=VerifyFull` and `Root Certificate=` **or** set `FINEAGE_DATABASE_SSL_ROOT_CERT`. |
| `FINEAGE_DATABASE_MIGRATE_URL` | **Migrations only** (`Fineage.Login migrate`, store boot migration pass). `Username=fineage_migrate`. Same TLS requirements. |
| `FINEAGE_DATABASE_SSL_ROOT_CERT` | Path to the CA PEM when `Root Certificate` is omitted from the URL. |

`Trust Server Certificate=true` is rejected. Missing or non-`VerifyFull` `SslMode` throws at connection build time.

The bootstrap superuser `fineage` is allowed only when `FINEAGE_ENV` is not `production` (local Docker / CI). Production must use the role-specific usernames; Login/Zone boot validates the username.

## TLS (local Docker and CI)

Generate dev/CI material:

```bash
./scripts/postgres-generate-tls.sh docker/postgres/tls
export FINEAGE_DATABASE_SSL_ROOT_CERT="$PWD/docker/postgres/tls/ca.crt"
```

Start local Postgres with TLS (after `POSTGRES_PASSWORD` is set):

```bash
docker compose up -d postgres
# Configure postgres service ssl cert paths to docker/postgres/tls (see docker-compose.yml).
```

CI workflows use the composite action `.github/actions/postgres-tls-verifyfull` (wraps `scripts/ci-start-postgres-tls.sh --write-github-env`) so every job sets `FINEAGE_DATABASE_URL` / `FINEAGE_DATABASE_MIGRATE_URL` with `SSL Mode=VerifyFull` and `FINEAGE_DATABASE_SSL_ROOT_CERT`.

## Handoff ticket consumption

Zone calls `fineage_consume_zone_ticket(token_hash, account, zone_id)` (migration 029). The function runs as `fineage_migrate`, performs the atomic consume, character lookup, and ban check in one transaction, and returns a status row consumed by `NormalizedStoreWriter.TryConsumeZoneTicket`.

`fineage_zone` has `EXECUTE` on the function and **no** table grants on `zone_tickets`.