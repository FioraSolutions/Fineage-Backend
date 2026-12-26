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
        && DirtyWorldStateSystems.Count == 0;

    public override string ToString() =>
        $"ledger-pending={LedgerPendingFlush} dirty-inventories={DirtyInventories} dirty-warehouses={DirtyWarehouses} " +
        $"dirty-freight={DirtyFreight} dirty-offline-bags={DirtyOfflineBags} economy-in-flight-chars={EconomyInFlightCharacters} " +
        $"persist-pending={PersistQueuedOrInFlight} persist-unfinished={PersistUnfinishedBatches} " +
        $"dirty-world-state=[{string.Join(",", DirtyWorldStateSystems)}]";
}

/// <summary>#1477: drain persist completions and commit every dirty container until the economy is quiescent.</summary>
public sealed partial class ZoneWorld
{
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
        foreach (var bag in _dirtyOfflineBags)
        {
            if (bag.CharacterId == characterId)
                return bag;
        }

        var write = new EconomyBagWrite(account, characterId);
        _dirtyOfflineBags.Add(write);
        return write;
    }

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

    bool QuiesceEconomy(TimeSpan budget, string phase)
    {
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);

        if (_economyPersist == null)
            return TryCommitDirtyEconomy(discardWithoutPublish: null) && DescribeEconomyDirty().IsQuiescent;

        PromoteDetachedDirtyEconomyToOfflineBags();

        while (Stopwatch.GetTimestamp() < deadline)
        {
            using (_affinity.Step())
            {
                _economyPersist.DrainCompletions(this);
                var snapshot = DescribeEconomyDirty();
                if (snapshot.IsQuiescent && _economyPersist.PendingCount == 0 && _economyPersist.UnfinishedBatchCount == 0)
                    return true;

                if (HasDirtyEconomy()
                    && !TryCommitDirtyEconomy(discardWithoutPublish: null))
                {
                    ZoneLog.Warn($"economy quiesce phase={phase}: commit returned false ({DescribeEconomyDirty()})");
                }

                double secondsLeft = (deadline - Stopwatch.GetTimestamp()) / (double)Stopwatch.Frequency;
                if (secondsLeft <= 0)
                    break;
                var slice = TimeSpan.FromSeconds(Math.Min(secondsLeft, 2));
                _economyPersist.WaitForAllBatches(slice, this);
                _economyPersist.DrainCompletions(this);
            }
        }

        var remaining = DescribeEconomyDirty();
        if (!remaining.IsQuiescent || (_economyPersist?.PendingCount ?? 0) > 0 || (_economyPersist?.UnfinishedBatchCount ?? 0) > 0)
        {
            ZoneLog.Error($"economy quiesce phase={phase} failed within {budget.TotalSeconds:0.#}s: {remaining}");
            return false;
        }

        return true;
    }
}