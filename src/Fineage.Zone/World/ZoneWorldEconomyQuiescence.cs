using System.Diagnostics;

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
    internal const int MaxEconomyQuiesceAttempts = 5;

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

    /// <summary>Tests and shutdown reconciliation.</summary>
    internal bool HasDirtyEconomyForTests() => HasDirtyEconomy();

    bool QuiesceEconomy(TimeSpan budget, string phase)
    {
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);

        if (_economyPersist == null)
            return TryCommitDirtyEconomy(discardWithoutPublish: null) && DescribeEconomyDirty().IsQuiescent;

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