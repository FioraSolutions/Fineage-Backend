namespace Fineage.Zone.World;

/// <summary>P1-9/P1-10: durable journal flush with failure logging and shutdown drain.</summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// After persist workers stop, commits every dirty bag, journal row and world-state sidecar synchronously until
    /// quiescent or the budget expires. Dirty data stays dirty when this returns false.
    /// </summary>
    public bool FlushLedgerOnShutdown(TimeSpan? budget = null) =>
        QuiesceEconomy(budget ?? TimeSpan.FromSeconds(30), "shutdown", promoteDetachedOffline: true);

    /// <returns>False when the auditable economy commit failed. The same transaction writes the bags.</returns>
    internal bool TryFlushLedger() => FlushDirtyInventories();
}