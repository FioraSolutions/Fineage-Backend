namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    readonly HashSet<int> _knownlistDiffBefore = new();
    readonly HashSet<int> _knownlistDiffAfter = new();
    bool _knownlistDiffActive;

    /// <summary>
    /// Knownlist reconcile scratch: the before/after sets of one move. Region bodies of different regions run at the
    /// same time on worker threads (<c>auto-attacks</c>, <c>pending-hits</c>, …) and every one of them reconciles its
    /// movers, so this scratch is per thread. A shared pair let two bodies clear and fill it under each other and threw
    /// <c>Collection was modified</c> mid-diff in the parallel executor.
    /// </summary>
    [ThreadStatic] static HashSet<int>? t_reconcileBefore;

    /// <inheritdoc cref="t_reconcileBefore"/>
    [ThreadStatic] static HashSet<int>? t_reconcileAfter;

    static HashSet<int> ReconcileBeforeScratch => t_reconcileBefore ??= [];

    static HashSet<int> ReconcileAfterScratch => t_reconcileAfter ??= [];

    /// <summary>On the simulation thread before a move command applies: seeds <see cref="KnownlistDiffBefore"/>.</summary>
    internal void BeginKnownlistDiff(ZoneSession session)
    {
        _knownlistDiffActive = true;
        _knownlistDiffBefore.Clear();
        _knownlistDiffAfter.Clear();
        if (TryGetLivePlayer(session, out var self))
            _knownlistDiffBefore.UnionWith(self.Knownlist);

        // The default outcome of a move command is "the knownlist did not change": After starts as Before, and only a
        // move that actually reconciles (ZoneWorldMovement) overwrites it. A command that returns without reconciling
        // (move deferred behind a swing or a cast, rooted, rejected) therefore plans an empty diff. Starting After
        // empty read as "everything left the knownlist" and despawned every visible entity on the client while the
        // server kept simulating them (mobs vanished but kept hitting).
        _knownlistDiffAfter.UnionWith(_knownlistDiffBefore);
    }

    internal void EndKnownlistDiff() => _knownlistDiffActive = false;

    internal bool KnownlistDiffActive => _knownlistDiffActive;

    internal HashSet<int> KnownlistDiffBefore => _knownlistDiffBefore;

    internal HashSet<int> KnownlistDiffAfter => _knownlistDiffAfter;
}