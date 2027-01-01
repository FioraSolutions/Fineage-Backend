using System.Diagnostics;
using Fineage.Accounts;

namespace Fineage.Zone.World;

/// <summary>Breakdown of why <see cref="ZoneWorld"/> economy is not quiescent (#1477 diagnostics).</summary>
internal readonly record struct EconomyDirtyDiagnostics(
    int LedgerPendingFlush,
    int DirtyInventories,
    int DirtyWarehouses,
    int DirtyFreight,
    int DirtyOfflineBags,
    int EconomyInFlightCharacters,
    int PersistQueuedOrInFlight,
    int PersistUnfinishedBatches,
    int ClanWorldPersistPending,
    IReadOnlyList<string> DirtyWorldStateSystems)
{
    public bool IsQuiescent =>
        LedgerPendingFlush == 0
        && DirtyInventories == 0
        && DirtyWarehouses == 0
        && DirtyFreight == 0
        && DirtyOfflineBags == 0
        && EconomyInFlightCharacters == 0
        && PersistQueuedOrInFlight == 0
        && PersistUnfinishedBatches == 0
        && ClanWorldPersistPending == 0
        && DirtyWorldStateSystems.Count == 0;

    public override string ToString() =>
        $"ledger-pending={LedgerPendingFlush} dirty-inventories={DirtyInventories} dirty-warehouses={DirtyWarehouses} " +
        $"dirty-freight={DirtyFreight} dirty-offline-bags={DirtyOfflineBags} economy-in-flight-chars={EconomyInFlightCharacters} " +
        $"persist-pending={PersistQueuedOrInFlight} persist-unfinished={PersistUnfinishedBatches} " +
        $"clan-world-persist-pending={ClanWorldPersistPending} " +
        $"dirty-world-state=[{string.Join(",", DirtyWorldStateSystems)}]";
}

/// <summary>#1477: drain persist completions and commit every dirty container until the economy is quiescent.</summary>
public sealed partial class ZoneWorld
{
    internal const int MaxQuiesceFailedAttempts = 5;

    static readonly TimeSpan[] QuiesceBackoff =
    [
        TimeSpan.FromMilliseconds(25),
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200),
        TimeSpan.FromMilliseconds(400),
    ];

    internal EconomyDirtyDiagnostics DescribeEconomyDirty()
    {
        int ledgerPending;
        int dirtyInventories;
        int dirtyWarehouses;
        int dirtyFreight;
        int dirtyOffline;
        int inFlightChars;
        List<string> dirtyWorld;
        using (_economyLock.Enter())
        {
            ledgerPending = _ledger.PendingFlushCount;
            dirtyInventories = _dirtyInventories.Count;
            dirtyWarehouses = _dirtyWarehouses.Count;
            dirtyFreight = _dirtyFreight.Count;
            dirtyOffline = _dirtyOfflineBags.Count;
            inFlightChars = _economyInFlight.Count;
            dirtyWorld = _worldState.Current()
                .Where(document => _worldState.IsDirty(document.System))
                .Select(document => document.System)
                .OrderBy(system => system, StringComparer.Ordinal)
                .ToList();
        }

        return new EconomyDirtyDiagnostics(
            ledgerPending,
            dirtyInventories,
            dirtyWarehouses,
            dirtyFreight,
            dirtyOffline,
            inFlightChars,
            _economyPersist?.PendingCount ?? 0,
            _economyPersist?.UnfinishedBatchCount ?? 0,
            _clanWorldPersist.PendingCount,
            dirtyWorld);
    }

    static bool CharacterIsInWorld(ZoneEntity entity) =>
        entity.Kind == ZoneEntityKind.Player && entity.Session is { InWorld: true };

    /// <summary>
    /// After disconnect/logout races, warehouse and freight can sit in the live dirty maps while the character is no longer
    /// in the world. Those rows cannot fence through a live session; queue them as offline bags so shutdown quiescence
    /// can commit them with the evict path (#1477).
    /// </summary>
    void PromoteDetachedDirtyEconomyToOfflineBags()
    {
        if (_accounts == null)
            return;
        using (_economyLock.Enter())
        {
            foreach (var (objectId, (session, inventory)) in _dirtyInventories.ToList())
            {
                if (_byId.TryGetValue(objectId, out var entity) && CharacterIsInWorld(entity))
                    continue;
                var bag = OfflineBagWriteFor(objectId, session.Account);
                bag.Inventory = CharacterInventory.Rows(inventory);
                _dirtyInventories.Remove(objectId);
            }

            foreach (var (objectId, player) in _dirtyWarehouses.ToList())
            {
                if (_byId.TryGetValue(objectId, out var entity) && CharacterIsInWorld(entity))
                    continue;
                if (!TryAccountForOfflineEconomy(objectId, player.Session, out string? account))
                    continue;
                if (player.Warehouse != null)
                {
                    var bag = OfflineBagWriteFor(objectId, account);
                    bag.Warehouse = WarehouseRows(player.Warehouse);
                }

                _dirtyWarehouses.Remove(objectId);
            }

            foreach (var (objectId, player) in _dirtyFreight.ToList())
            {
                if (_byId.TryGetValue(objectId, out var entity) && CharacterIsInWorld(entity))
                    continue;
                if (!TryAccountForOfflineEconomy(objectId, player.Session, out string? account))
                    continue;
                if (player.Freight != null)
                {
                    var bag = OfflineBagWriteFor(objectId, account);
                    bag.Freight = WarehouseRows(player.Freight);
                }

                _dirtyFreight.Remove(objectId);
            }
        }
    }

    EconomyBagWrite OfflineBagWriteFor(int characterId, string account)
    {
        // BagsOf applies offline rows in queue order (last wins); newest data must land on the last row.
        for (int i = _dirtyOfflineBags.Count - 1; i >= 0; i--)
        {
            if (_dirtyOfflineBags[i].CharacterId == characterId)
                return _dirtyOfflineBags[i];
        }

        var write = new EconomyBagWrite(account, characterId);
        _dirtyOfflineBags.Add(write);
        return write;
    }

    static bool EconomyQuiescenceImproved(EconomyDirtyDiagnostics before, EconomyDirtyDiagnostics after) =>
        after.IsQuiescent
        || after.LedgerPendingFlush < before.LedgerPendingFlush
        || after.DirtyInventories < before.DirtyInventories
        || after.DirtyWarehouses < before.DirtyWarehouses
        || after.DirtyFreight < before.DirtyFreight
        || after.DirtyOfflineBags < before.DirtyOfflineBags
        || after.EconomyInFlightCharacters < before.EconomyInFlightCharacters
        || after.PersistQueuedOrInFlight < before.PersistQueuedOrInFlight
        || after.PersistUnfinishedBatches < before.PersistUnfinishedBatches
        || after.ClanWorldPersistPending < before.ClanWorldPersistPending
        || after.DirtyWorldStateSystems.Count < before.DirtyWorldStateSystems.Count;

    bool TryAccountForOfflineEconomy(int characterId, ZoneSession? session, out string account)
    {
        if (session != null && !string.IsNullOrWhiteSpace(session.Account))
        {
            account = session.Account;
            return true;
        }

        var row = _accounts!.FindByCharacterId(characterId);
        if (row != null && !string.IsNullOrWhiteSpace(row.Account))
        {
            account = row.Account;
            return true;
        }

        ZoneLog.Error($"shutdown economy: no account for offline dirty character={characterId}");
        account = "";
        return false;
    }

    bool QuiesceEconomy(TimeSpan budget, string phase, bool promoteDetachedOffline)
    {
        EconomyReconcileReport? ignored = null;
        return QuiesceEconomy(budget, phase, promoteDetachedOffline, atomicReconcilePhase: null, atomicReconcile: ref ignored);
    }

    bool QuiesceEconomy(
        TimeSpan budget,
        string phase,
        bool promoteDetachedOffline,
        string? atomicReconcilePhase,
        ref EconomyReconcileReport? atomicReconcile)
    {
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);

        if (promoteDetachedOffline)
        {
            using (_affinity.Step())
                PromoteDetachedDirtyEconomyToOfflineBags();
        }

        int failedAttempts = 0;
        while (Stopwatch.GetTimestamp() < deadline)
        {
            using (_affinity.Step())
            {
                _economyPersist?.DrainCompletions(this);
                var beforeRound = DescribeEconomyDirty();
                if (beforeRound.IsQuiescent
                    && (_economyPersist?.PendingCount ?? 0) == 0
                    && (_economyPersist?.UnfinishedBatchCount ?? 0) == 0
                    && _clanWorldPersist.PendingCount == 0)
                {
                    if (atomicReconcilePhase != null)
                        atomicReconcile = ReconcileEconomyOnStep(atomicReconcilePhase);
                    return true;
                }

                if (_clanWorldPersist.PendingCount > 0)
                    _clanWorldPersist.Drain(TimeSpan.FromMilliseconds(100));

                bool commitOk = true;
                if (HasDirtyEconomy())
                    commitOk = TryCommitDirtyEconomy(discardWithoutPublish: null);

                bool batchesOk = true;
                if (_economyPersist != null)
                {
                    double secondsLeft = (deadline - Stopwatch.GetTimestamp()) / (double)Stopwatch.Frequency;
                    if (secondsLeft <= 0)
                        break;
                    var slice = TimeSpan.FromSeconds(Math.Min(secondsLeft, 2));
                    batchesOk = _economyPersist.WaitForAllBatches(slice, this);
                    _economyPersist.DrainCompletions(this);
                }

                var afterRound = DescribeEconomyDirty();
                bool progressed = EconomyQuiescenceImproved(beforeRound, afterRound);
                bool roundFailed = !commitOk || !batchesOk || (!progressed && !afterRound.IsQuiescent);
                if (roundFailed)
                {
                    failedAttempts++;
                    if (failedAttempts >= MaxQuiesceFailedAttempts)
                    {
                        ZoneLog.Error(
                            $"economy quiesce phase={phase}: giving up after {failedAttempts} failed attempts ({afterRound})");
                        break;
                    }

                    ZoneLog.Warn(
                        $"economy quiesce phase={phase}: attempt {failedAttempts}/{MaxQuiesceFailedAttempts} failed, " +
                        $"commitOk={commitOk} batchesOk={batchesOk} progressed={progressed} ({afterRound})");
                    var pause = QuiesceBackoff[Math.Min(failedAttempts - 1, QuiesceBackoff.Length - 1)];
                    if (pause > TimeSpan.Zero && Stopwatch.GetTimestamp() < deadline)
                        Thread.Sleep(pause);
                }
                else if (progressed)
                {
                    failedAttempts = 0;
                }
            }
        }

        var remaining = DescribeEconomyDirty();
        if (!remaining.IsQuiescent
            || (_economyPersist?.PendingCount ?? 0) > 0
            || (_economyPersist?.UnfinishedBatchCount ?? 0) > 0
            || _clanWorldPersist.PendingCount > 0)
        {
            ZoneLog.Error($"economy quiesce phase={phase} failed within {budget.TotalSeconds:0.#}s: {remaining}");
            return false;
        }

        return true;
    }
}