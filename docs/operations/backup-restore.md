# Backup and restore drill (#987)

PostgreSQL and the Zone JSON sidecars are one recovery unit. Losing either half loses
characters/inventory or world state (boss respawns, Seven Signs, Olympiad, lottery, raid
points, punishments, monster race, fishing championship). This document is the operator
contract and the executable drill. The incident procedure that uses these commands is
[`runbook.md`](runbook.md#backup-and-restore).

## What a backup contains

`scripts/backup-state.sh backup` writes one timestamped directory under
`FINEAGE_BACKUP_ROOT` (default `local-backups/`, gitignored):

| file | purpose |
| --- | --- |
| `postgres.dump` | `pg_dump --format=custom --no-owner --no-acl` |
| `sidecar.tar.gz` | `FINEAGE_STATE_DIR` archive (all JSON sidecars + `gm-audit.jsonl`) |
| `pg_restore.list` | `pg_restore --list` TOC; the archive readability/integrity record |
| `sidecars.tsv` | per-file SHA-256, size and path |
| `manifest.json` | dump/sidecar SHA-256, sizes, database name/version and creation time |

Since #996 those eight systems live in the `world_state` table and travel inside
`postgres.dump`; `backup-state.sh` refuses a dump whose TOC lacks `TABLE DATA public world_state`
(and the other value-bearing tables). The state directory is still archived (`gm-audit.jsonl` and
any `*.imported-*` cutover files), but no file in it is required. A test fails if the script
list of dump tables drifts or if it starts requiring the pre-#996 sidecar files again.

### Taking a backup

With a local `pg_dump` client and the live connection string (`FINEAGE_DATABASE_URL` in either the project Npgsql form `Host=...;Database=...;Username=...;Password=...` or a libpq URI — the script converts the former):

```bash
FINEAGE_BACKUP_RETENTION_DAYS=14 FINEAGE_BACKUP_RETENTION_COUNT=14 \
  ./scripts/backup-state.sh backup \
  --database-url "$FINEAGE_DATABASE_URL" \
  --state-dir /srv/fineage/state
```

Inside the database container (no client install):

```bash
./scripts/backup-state.sh backup \
  --pg-container fineage-postgres --pg-user fineage --pg-db fineage \
  --state-dir /srv/fineage/state
```

Retention removes only timestamped directories that contain `manifest.json`, oldest first,
when older than `FINEAGE_BACKUP_RETENTION_DAYS` (default 14) or beyond
`FINEAGE_BACKUP_RETENTION_COUNT` (default 14 copies).

### Integrity check

```bash
./scripts/backup-state.sh verify --backup-dir local-backups/20261127T123810Z
```

`verify` re-hashes both archives, reruns `pg_restore --list` and compares the TOC, and
requires the required table-data entries (`schema_migrations`, `characters`, `character_items`,
`store_snapshot`, `economy_ledger`, `world_state`). A checksum or TOC mismatch is a hard failure.

## Restore safety

Restore is deliberately not a general-purpose live operation. `backup-state.sh restore`
requires all of:

- `FINEAGE_RESTORE_CONFIRM=disposable-only`;
- a container name starting with `fineage-drill-` and labelled
  `fineage.role=backup-restore-drill`, **or** a `127.0.0.1`/`localhost` URL whose database
  starts with `fineage_restore` / `fineage_drill`;
- an empty target database (`store_snapshot` absent) and an empty target state directory.

Those guards make it impossible to point the restore path at the live database by accident.
Real disaster recovery into production hardware should use a fresh database/container and
the same guarded commands, then cut over explicitly.

## Executable drill

### PostgreSQL TCP readiness (#1329)

The official `postgres:16-alpine` entrypoint runs a **temporary init server on a unix socket
only**, then restarts and listens on TCP. Socket-only `pg_isready` inside the container can pass
while the published host port is not yet serving SQL, so host-side `Fineage.Login migrate`
(Npgsql over TCP) may fail with `Exception while reading from stream`.

`scripts/postgres-wait-tcp.sh` is the shared gate used by the drill, CI Postgres startup, and
`docker-compose` health semantics:

1. Optional `--container`: wait until init finished (`PostgreSQL init process complete` and
   `listening on IPv4 address`, or `Skipping initialization`).
2. Host TCP port open plus **two** consecutive `SELECT 1` probes through the same path Npgsql uses
   (`docker run --network host psql -h 127.0.0.1 -p …`).

`restore-drill.sh` calls it before the first migrate on each disposable container and
`migrate_with_retry` re-runs the gate between attempts. Drill containers enable PostgreSQL
TLS (`scripts/postgres-generate-tls.sh`) and use the same **VerifyFull** connection policy as
CI and production (`SSL Mode=VerifyFull` + `Root Certificate=` / `FINEAGE_DATABASE_SSL_ROOT_CERT`).

`scripts/restore-drill.sh` does the full disposable exercise:

1. two throwaway `postgres:16-alpine` containers (source + fresh restore target);
2. migrations and two app-created characters through `Fineage.Login create`, plus synthetic
   bulk characters/inventory (throwaway data, no production fixture);
3. source Zone start/graceful stop, which must persist all eight sidecars;
4. backup, `pg_restore --list` verification, restore into the fresh container and a new
   sidecar directory;
5. byte-level comparison of `characters`, `character_items`, `accounts`, `store_snapshot`
   and `schema_migrations`, and `migrate --plan` must say up to date;
6. restored Login+Zone with `FINEAGE_STATE_REQUIRE_EXISTING=1` on allocated high ports;
7. a restored app-created character is selected through Login;
8. optional world entry through the existing `Fineage.LoadTest` bot smoke;
9. the existing ledger invariant API must expose
   `fineage_ledger_invariant_violations_total`; the drill fails loudly if it is absent and
   fails when the value is non-zero. It never infers zero from a missing metric;
10. the #955 economy reconciler must expose `fineage_economy_reconcile_*` on the restored
    Zone; startup log must show `violations=0` and the summed
    `fineage_economy_reconcile_violations_total` must be zero;
11. the #984 / #996 stored-state audit must finish on the restored Zone with
    `state audit characters=… errors=0` in the log, no error-severity finding lines, and
    (when exported) zero summed `fineage_state_audit_issues_total{severity="error"}`;
12. restore start → restored Login+Zone listening must stay within
    `FINEAGE_DRILL_RTO_SERVICES_BUDGET_SECONDS` (default **120** seconds on the disposable
    fixture; CI sets the same).

Run locally:

```bash
./scripts/restore-drill.sh
```

Useful switches: `FINEAGE_DRILL_KEEP=1` (keep containers/logs),
`FINEAGE_DRILL_SKIP_BUILD=1`, `FINEAGE_DRILL_SKIP_SMOKE=1`, and
`FINEAGE_DRILL_REQUIRE_SMOKE=1` (CI gate for world entry).

## Measured drill (2026-11-27, local disposable run)

Environment: macOS, Docker 29.9.3, .NET 10.0.100, Debug binaries, source data 202
characters / 2,023 inventory rows, 53,538-byte custom dump, eight sidecars. This is a
synthetic fixture; production RTO scales with database size and host I/O.

| measurement | result |
| --- | ---: |
| backup (dump + sidecar archive + TOC + verify) | 4 s |
| restore into fresh container + extract sidecars | 1 s |
| restore start → restored Login/Zone listeners ready | 9 s |
| restore start → smoke/checkpoint end | 10 s |
| characters after restore | 202 |
| inventory rows after restore | 2,023 |
| restored migrations | 24 applied, 0 pending |
| restored characters/inventory/accounts/snapshot/migrations | byte-identical |
| sidecars restored and loaded with `FINEAGE_STATE_REQUIRE_EXISTING=1` | 8/8 |
| ledger invariant metric | present, `0` |

**RPO (target):** **24 hours** maximum with the nightly workflow (`0 3 * * *`), because there is
no WAL archiving. A manual `backup-state.sh backup` before a risky change lowers RPO to the time
since that run.

**RTO (targets):**

| scope | target | how it is checked |
| --- | ---: | --- |
| Disposable drill fixture (synthetic ~200 characters) | **120 s** restore start → Login+Zone listening | `restore-drill.sh` asserts `FINEAGE_DRILL_RTO_SERVICES_BUDGET_SECONDS` (default 120) |
| Production recovery (operator contract) | **30 minutes** to restored Login+Zone against a fresh database and state directory | Re-measure on production-sized backups; the drill does not substitute for that |

Measured on the 2026-11-27 fixture: backup 4 s, restore 1 s, listeners 9 s, smoke/checkpoint 10 s
(well inside the 120 s drill budget).

A repeated bounded smoke (8 bots, 3 s ramp-up, 15 s) reached the restored world but did not
pass the load-test acceptance gates: `botsInWorld=3`, 5/8 disconnected, and the existing hard
consistency oracle reported 113 `DuplicateSpawn` issues. This is the known AOI lifecycle bug
tracked by #1047, not a database or sidecar restore difference: all five database comparisons
remained byte-identical. The run also exposed and fixed a shared Login endpoint precedence bug:
`NetLoginServer` now defaults to `ZoneHandoff.AdvertisePort`, so `FINEAGE_ZONE_PORT` wins over a
stale `FINEAGE_NET_ZONE_PORT` for both tickets and the startup endpoint. Keep the smoke honest:
the drill reports `PASS_WITH_OPEN_ACCEPTANCE` unless explicitly required, and
`FINEAGE_DRILL_REQUIRE_SMOKE=1` / `require_world_entry=true` fails on this unresolved #1047
oracle rather than disguising it as a backup success.

## Invariants after restore

The drill reads production telemetry only (no test hooks in `src/`):

- **Ledger:** `fineage_ledger_invariant_violations_total` must exist and be **0** (backed by
  `EconomyInvariantChecker` on scrape).
- **Reconciler (#955):** `fineage_economy_reconcile_runs_total` must exist; the sum of
  `fineage_economy_reconcile_violations_total` must be **0**; startup log must include
  `economy reconcile phase=startup` with `violations=0`. Missing metrics fail the drill
  explicitly.

## CI

`.github/workflows/backup-restore-drill.yml` runs:

- on **dev pull requests** that change backup scripts, `scripts/backup/`, or this doc;
- nightly (`0 3 * * *`);
- via **workflow_dispatch**.

It builds Release, runs `restore-drill.sh` (RTO budget 120 s), uploads `report.md` /
`report.json` and logs as an artifact, and deletes local backup copies after upload. Set
`require_world_entry` on a manual dispatch to gate on the bot smoke (#1047 may still make
that optional).

Script index: [`scripts/backup/README.md`](../../scripts/backup/README.md).
