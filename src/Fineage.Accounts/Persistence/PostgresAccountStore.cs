using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Fineage.Accounts.Persistence;
using Fineage.Game.Quests;
using Fineage.Protocol.Telemetry;
using Npgsql;

namespace Fineage.Accounts;

/// <summary>
/// PostgreSQL-backed <see cref="IAccountStore"/>. In-process mutations reuse
/// <see cref="MemoryAccountStore"/>; normalized character/item/quest tables are the
/// durable character-domain source of truth. <c>store_snapshot</c> remains a backup export.
/// </summary>
public sealed partial class PostgresAccountStore : IAccountStore, IDisposable
{
    readonly NpgsqlDataSource _dataSource;
    readonly MemoryAccountStore _inner;
    readonly object _persistGate = new();

    readonly bool _zoneRuntime;

    PostgresAccountStore(NpgsqlDataSource dataSource, MemoryAccountStore inner, bool zoneRuntime)
    {
        _dataSource = dataSource;
        _inner = inner;
        _zoneRuntime = zoneRuntime;
        // Backup JSON only — never UpsertFromSnapshot here (Claude B9 Login residual).
        // Character-domain SQL is written by RunSilent / TryAddCharacter paths.
        // Zone never writes store_snapshot (least privilege + avoids clobbering Login backup JSON).
        if (!zoneRuntime)
            _inner.AfterSaveSnapshot = WriteSnapshotBackup;
    }

    static bool IsZoneRuntime(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        return builder.Username?.Equals(PostgresConnectionStrings.ZoneRuntimeRole, StringComparison.Ordinal) == true;
    }

    static bool ParallelSnapshotImportWon(InvalidOperationException ex) =>
        ex.Message.Contains("snapshot_imported is already set", StringComparison.Ordinal);

    public static PostgresAccountStore Open(string connectionString, string? migrateConnectionString = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        bool zoneRuntime = IsZoneRuntime(connectionString);
        string migrateUrl = PostgresConnectionStrings.ResolveMigrate(migrateConnectionString, connectionString);
        ApplyMigrations(migrateUrl);
        var dataSource = PostgresConnectionStrings.CreateDataSource(connectionString);
        try
        {
            using var bootHotPostgres = AccountsSimulationThreadGuard.EnterBootHotPostgresScope();
            // Normalized tables are the character-domain SoT (FindById reads SQL). Reprojecting
            // from store_snapshot on every Open would let a stale Login/Zone JSON wipe live rows
            // (Claude B9).
            //
            // Whether the normalized tables were already imported from the snapshot is recorded in the database, never
            // inferred from how many rows they happen to hold: "no characters" is a valid state, and a row-count test
            // turned it into "not initialized" — so deleting the last character made boot re-import the stale snapshot
            // and resurrect it.
            //
            // The flag gates the REPROJECT only. store_snapshot stays the backup the in-memory graph is seeded from;
            // gating that as well would boot an empty memory store over a populated database.
            bool imported;
            using (var conn = dataSource.OpenConnection())
                imported = NormalizedStoreMeta.HasImportedSnapshot(conn);

            bool clanWorldImported;
            using (var conn = dataSource.OpenConnection())
                clanWorldImported = NormalizedStoreMeta.HasClanWorldImported(conn);

            if (zoneRuntime && !imported)
            {
                throw new InvalidOperationException(
                    "PostgreSQL is not initialized for Zone: store_meta.snapshot_imported is missing. "
                    + "Start Fineage.Login first so it imports store_snapshot into normalized tables.");
            }

            if (zoneRuntime && imported && !clanWorldImported)
            {
                throw new InvalidOperationException(
                    "PostgreSQL clan-world import is pending: store_meta.clan_world_imported is missing. "
                    + "Start Fineage.Login first so it imports clan/castle state from store_snapshot into SQL.");
            }

            string? existing = zoneRuntime ? null : LoadSnapshot(dataSource);
            var inner = string.IsNullOrWhiteSpace(existing)
                ? MemoryAccountStore.InMemory()
                : MemoryAccountStore.FromSnapshot(existing);
            var store = new PostgresAccountStore(dataSource, inner, zoneRuntime);
            bool backfilledThisOpen = false;
            if (!imported)
            {
                try
                {
                    store.BackfillNormalizedFromSnapshot();
                    backfilledThisOpen = true;
                }
                catch (InvalidOperationException ex) when (ParallelSnapshotImportWon(ex))
                {
                    // Login and Zone open Postgres together on local/CI boot; the first import wins.
                    using (var conn = dataSource.OpenConnection())
                        imported = NormalizedStoreMeta.HasImportedSnapshot(conn);
                    if (!imported)
                        throw;
                }
            }
            if (imported && !zoneRuntime && !backfilledThisOpen)
            {
                store.RunClanWorldUpgradeImportOnce();
                store.ReconcileInnerAgainstSqlOnOpen();
            }
            inner.ClearCredentialSecretsInMemory();
            if (zoneRuntime)
                store.HydrateClanWorldFromNormalized();
            else
            {
                store.RewriteSnapshotBackupIfCredentialsPresent();
                store.RefreshSnapshotClanWorldSectionsOnly();
            }
            // Migration 002 seeds store_meta.next_item_object_id from item_object_id_seq (+1), which can sit
            // above an empty in-memory snapshot (100000). Without syncing here, ReserveItemObjectIds and durable
            // item replaces see SQL ahead of memory and tests observe allocator / meta drift.
            store.SyncAllocationCountersFromDatabase();
            store.HydrateWeddingFromNormalized();
            store.HydrateCursedWeaponsFromNormalized();
            WorldStatePunishments.SeedEmptyIfMissing(store);
            return store;
        }
        catch
        {
            dataSource.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Re-project normalized tables from the current in-memory snapshot (boot import, CLI / recovery).
    /// <para>
    /// The import and the mark that records it commit together: a crash between them would either lose the rows or
    /// leave the database thinking it never imported and import again.
    /// </para>
    /// </summary>
    void RunClanWorldUpgradeImportOnce()
    {
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            string? snapshotJson = LoadSnapshot(_dataSource);
            NormalizedStoreWriter.RunClanWorldUpgradeImport(conn, snapshotJson);
        }
    }

    public void BackfillNormalizedFromSnapshot(bool forceReimport = false)
    {
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            if (NormalizedStoreMeta.HasImportedSnapshot(conn) && !forceReimport)
            {
                throw new InvalidOperationException(
                    "store_meta.snapshot_imported is already set; refusing backfill-normalized because it would "
                    + "overwrite live clan/castle/manor SQL with possibly stale store_snapshot JSON. "
                    + "Pass --force to Fineage.Login backfill-normalized only when you intend a full destructive reimport.");
            }
        }

        string snapshotJson = forceReimport
            ? LoadSnapshot(_dataSource)
              ?? throw new InvalidOperationException(
                  "store_snapshot row is missing; cannot --force backfill-normalized without backup JSON.")
            : _inner.ExportSnapshot();
        if (string.IsNullOrWhiteSpace(snapshotJson))
            throw new InvalidOperationException("store_snapshot payload is empty; refusing backfill-normalized.");
        using var _ = JsonDocument.Parse(snapshotJson);
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            UpsertSnapshotRow(conn, tx, snapshotJson);
            NormalizedStoreWriter.UpsertFromSnapshot(conn, tx, snapshotJson);
            NormalizedStoreWriter.EnsureStaticCastlesSeeded(conn, tx);
            NormalizedStoreMeta.MarkSnapshotImported(conn, tx);
            NormalizedStoreMeta.MarkClanWorldImported(conn, tx);
            tx.Commit();
        }
    }

    /// <summary>The economy ledger journal in the same database.</summary>
    public PostgresLedgerJournal OpenLedgerJournal() => new(_dataSource);

    public void Dispose() => _dataSource.Dispose();

    /// <summary>
    /// Lock order is strict: durable persistence first, memory second. Snapshot callbacks run after the memory
    /// lock is released (see <see cref="MemoryAccountStore.AfterSaveSnapshot"/>), so the adapter may take this gate
    /// there. Any caller that enters this gate while already holding the memory store lock would recreate the
    /// register/create inversion and is rejected instead of deadlocking.
    /// </summary>
    static readonly KeyValuePair<string, object?> GateWait = new("kind", "store_gate_wait");
    static readonly KeyValuePair<string, object?> GateHold = new("kind", "store_gate_hold");

    readonly struct PersistGuard : IDisposable
    {
        readonly object _gate;
        readonly long _entered;

        internal PersistGuard(object gate, long entered)
        {
            _gate = gate;
            _entered = entered;
        }

        public void Dispose()
        {
            FineageTelemetry.PersistWriteMilliseconds.Record(Stopwatch.GetElapsedTime(_entered).TotalMilliseconds, GateHold);
            Monitor.Exit(_gate);
        }
    }

    /// <summary>
    /// A single-statement read on its own pooled connection, outside the write gate (#1112). Every write commits before
    /// it releases the gate, so a read that starts after a write returned already sees it; holding the gate added
    /// nothing but a place in the queue. On enter-world that queue was behind every logout write in the process:
    /// 23 handler threads sat in <c>GetLanguage</c> waiting for the gate during a reconnect storm.
    /// </summary>
    /// <summary>Opens a pooled connection; throws when the zone simulation marker is active (#1589).</summary>
    NpgsqlConnection OpenPgConnection([CallerMemberName] string operation = "")
    {
        AccountsSimulationThreadGuard.AssertHotPostgresNotOnSimulationThread(operation);
        return _dataSource.OpenConnection();
    }

    NpgsqlConnection OpenReadConnection([CallerMemberName] string operation = "")
    {
        if (Monitor.IsEntered(_inner.SyncRoot))
            throw new InvalidOperationException(
                "durable store read opened while holding the memory store lock; lock order is persist -> memory");
        return OpenPgConnection(operation);
    }

    PersistGuard EnterPersist()
    {
        if (Monitor.IsEntered(_inner.SyncRoot))
            throw new InvalidOperationException(
                "durable store gate entered while holding the memory store lock; lock order is persist -> memory");
        long waitStart = Stopwatch.GetTimestamp();
        Monitor.Enter(_persistGate);
        long entered = Stopwatch.GetTimestamp();
        // #1112: every durable write in the process queues on this one gate; wait and hold are what size it.
        FineageTelemetry.PersistWriteMilliseconds.Record(Stopwatch.GetElapsedTime(waitStart, entered).TotalMilliseconds, GateWait);
        return new PersistGuard(_persistGate, entered);
    }

    static void ApplyMigrations(string migrateConnectionString)
    {
        // Boot uses the same runner as `Fineage.Login migrate`; checksums and pending plans are
        // validated before anything is written. See docs/operations/migrations.md.
        MigrationRunner runner = MigrationRunner.CreateDefault();
        using var conn = PostgresConnectionStrings.OpenMigrationConnection(migrateConnectionString);
        runner.Apply(new NpgsqlMigrationDatabase(conn));
    }

    static string? LoadSnapshot(NpgsqlDataSource dataSource)
    {
        using var conn = dataSource.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload::text FROM store_snapshot WHERE id = 1";
        return cmd.ExecuteScalar() as string;
    }

    /// <summary>
    /// Writes <c>store_snapshot</c> backup JSON only. Does not reproject normalized character tables —
    /// Login’s in-memory graph can lag Zone hot-path SQL (Claude B9).
    /// </summary>
    void WriteSnapshotBackup(string snapshotJson)
    {
        string merged = BuildSnapshotBackupJson(snapshotJson);
        string scrubbed = StoreSnapshotDocument.ScrubCredentialSecrets(merged);
        using var _ = JsonDocument.Parse(scrubbed);
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            UpsertSnapshotRow(conn, tx, scrubbed);
            tx.Commit();
        }
    }

    string BuildSnapshotBackupJson(string innerSnapshotJson)
    {
        using var conn = OpenPgConnection();
        var graph = NormalizedStoreReader.LoadClanWorld(conn);
        return StoreSnapshotClanWorldMerge.MergeClanWorldFromSql(innerSnapshotJson, graph);
    }

    /// <summary>
    /// Patches only clan-world arrays in the persisted backup document from SQL. Account/character rows are left as-is
    /// so legacy snapshot ghosts are not dropped during open (#1447).
    /// </summary>
    void RefreshSnapshotClanWorldSectionsOnly()
    {
        string? existing = LoadSnapshot(_dataSource);
        if (string.IsNullOrWhiteSpace(existing))
            return;
        NormalizedStoreReader.ClanWorldGraph graph;
        using (var conn = OpenPgConnection())
        using (var tx = conn.BeginTransaction(System.Data.IsolationLevel.RepeatableRead))
        {
            graph = NormalizedStoreReader.LoadClanWorld(conn);
            tx.Commit();
        }

        string merged = StoreSnapshotClanWorldMerge.MergeClanWorldFromSql(existing, graph);
        string scrubbed = StoreSnapshotDocument.ScrubCredentialSecrets(merged);
        using var _ = JsonDocument.Parse(scrubbed);
        using (EnterPersist())
        {
            using var writeConn = OpenPgConnection();
            using var tx = writeConn.BeginTransaction();
            UpsertSnapshotRow(writeConn, tx, scrubbed);
            tx.Commit();
        }
    }

    /// <summary>One-time scrub for legacy rows that still embed password hashes in backup JSON.</summary>
    void RewriteSnapshotBackupIfCredentialsPresent()
    {
        string? existing = LoadSnapshot(_dataSource);
        if (string.IsNullOrWhiteSpace(existing) || !StoreSnapshotDocument.ContainsCredentialSecrets(existing))
            return;
        WriteSnapshotBackup(existing);
    }

    static void UpsertSnapshotRow(NpgsqlConnection conn, NpgsqlTransaction tx, string snapshotJson)
    {
        using var upsert = conn.CreateCommand();
        upsert.Transaction = tx;
        upsert.CommandText =
            """
            INSERT INTO store_snapshot (id, version, payload, updated_at)
            VALUES (1, 1, @payload::jsonb, now())
            ON CONFLICT (id) DO UPDATE
            SET payload = excluded.payload,
                updated_at = now();
            """;
        upsert.Parameters.AddWithValue("payload", snapshotJson);
        upsert.ExecuteNonQuery();
    }

    bool RunSilent(Func<bool> mutation, Func<NpgsqlConnection, bool> sql, [CallerMemberName] string operation = "")
    {
        // Hot paths write normalized SQL first so Postgres is the sole authority for session
        // fences and cross-process character state (e.g. characters created in Login after Zone
        // started). Rewriting store_snapshot from this process's partial MemoryAccountStore
        // would clobber the other process's backup JSON (Claude B9).
        using (EnterPersist())
        {
            using var conn = OpenPgConnection(operation);
            if (!sql(conn))
                return false;
        }

        bool previous = _inner.EmitSnapshots;
        _inner.EmitSnapshots = false;
        bool mutationOk;
        try
        {
            mutationOk = mutation();
        }
        finally
        {
            _inner.EmitSnapshots = previous;
        }

        return mutationOk;
    }

    void SyncAllocationCountersFromDatabase()
    {
        using var conn = OpenPgConnection();
        var counters = NormalizedStoreMeta.ReadAllocationCounters(conn);
        _inner.SyncAllocationCounters(
            counters.NextCharacterId,
            counters.NextClanId,
            counters.NextItemObjectId);
    }

    // --- IAccountStore ---
}
