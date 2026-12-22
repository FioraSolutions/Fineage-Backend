# Backup and restore scripts (#987)

Operator entry points live next to this folder:

| script | role |
| --- | --- |
| [`../backup-state.sh`](../backup-state.sh) | `backup`, `verify`, and guarded `restore` (PostgreSQL custom dump + `FINEAGE_STATE_DIR` archive, manifest, retention) |
| [`../restore-drill.sh`](../restore-drill.sh) | Disposable end-to-end drill: seed → backup → restore → Login/Zone boot → ledger invariant + economy reconciler checks |

Full contract (RPO/RTO, layout, CI, reading drill reports): [`../../docs/operations/backup-restore.md`](../../docs/operations/backup-restore.md).

## Quick start (generic placeholders)

```bash
# Backup while Postgres runs in a labelled disposable container (drill / lab only for restore)
./scripts/backup-state.sh backup \
  --pg-container fineage-postgres --pg-user fineage --pg-db fineage \
  --state-dir /var/lib/fineage/state

./scripts/backup-state.sh verify --backup-dir local-backups/<timestamp>

# Full drill (creates its own throwaway containers; needs Docker)
./scripts/restore-drill.sh
```

Restore always requires `FINEAGE_RESTORE_CONFIRM=disposable-only` and a target that is explicitly
throwaway (see the main doc). Never point restore at a live database.