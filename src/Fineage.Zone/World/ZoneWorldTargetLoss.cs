namespace Fineage.Zone.World;

/// <summary>
/// BE-10 (#1426): when the knownlist link breaks, reconcile UI selection, combat intentions, and net fan-out without
/// aborting casts in flight.
/// </summary>
public sealed partial class ZoneWorld
{
    [ThreadStatic] static Stack<TargetLossBatch>? t_targetLossStack;

    sealed class TargetLossBatch
    {
        public readonly List<(ZoneEntity Observer, int LostObjectId)> Pairs = [];
        public readonly HashSet<(int ObserverId, int LostId)> Notified = [];
        public bool SuppressOutbound;
    }

    static TargetLossBatch? CurrentTargetLossBatch =>
        t_targetLossStack is { Count: > 0 } ? t_targetLossStack.Peek() : null;

    internal int TargetLossBatchNestingDepth => t_targetLossStack?.Count ?? 0;

    internal void BeginTargetLossBatch(bool suppressOutbound = false)
    {
        t_targetLossStack ??= new();
        t_targetLossStack.Push(new TargetLossBatch { SuppressOutbound = suppressOutbound });
    }

    internal void EndTargetLossBatch()
    {
        if (t_targetLossStack is { Count: > 0 })
            t_targetLossStack.Pop();
    }

    void QueueKnownlistTargetLoss(ZoneEntity observer, int lostObjectId)
    {
        if (observer.Session == null || lostObjectId <= 0)
            return;
        if (CurrentTargetLossBatch == null)
        {
            if (ApplyKnownlistTargetLoss(observer, lostObjectId, out bool clearedSelection))
                FanoutTargetUnselectedIfNeeded(observer, lostObjectId, clearedSelection);
            return;
        }

        CurrentTargetLossBatch.Pairs.Add((observer, lostObjectId));
    }

    void FlushTargetLossBatch()
    {
        var batch = CurrentTargetLossBatch;
        if (batch is not { Pairs.Count: > 0 })
            return;

        foreach (var (observer, lostId) in batch.Pairs)
        {
            if (ApplyKnownlistTargetLoss(observer, lostId, out bool clearedSelection))
                FanoutTargetUnselectedIfNeeded(observer, lostId, clearedSelection);
        }
        batch.Pairs.Clear();
    }

    bool ApplyKnownlistTargetLoss(ZoneEntity observer, int lostObjectId, out bool clearedSelection)
    {
        clearedSelection = false;
        if (observer.Session is not { } session)
            return false;
        if (ShouldSkipKnownlistTargetLoss(observer, lostObjectId))
            return false;

        if (session.SelectedTargetId == lostObjectId)
        {
            session.SelectedTargetId = 0;
            clearedSelection = true;
        }

        StopPlayerIntentsReferencingTarget(observer, lostObjectId);
        return true;
    }

    bool ShouldSkipKnownlistTargetLoss(ZoneEntity observer, int lostObjectId) =>
        lostObjectId == observer.ObjectId;

    void StopPlayerIntentsReferencingTarget(ZoneEntity player, int targetId)
    {
        var intent = player.Intent;
        if (intent.AutoAttackTargetId == targetId)
        {
            long now = NowUnixMs();
            if (player.Attack.IsAttackingNow(now))
                player.Attack.CancelInFlight(now);
            intent.AutoAttackTargetId = 0;
            intent.AutoAttackForced = false;
            intent.PendingForceRevalidate = false;
        }

        if (intent.ApproachTargetId == targetId)
        {
            intent.ApproachTargetId = 0;
            intent.ApproachArriveUnixMs = 0;
            intent.ApproachRetryAtUnixMs = 0;
            intent.ApproachAttempts = 0;
        }

        if (intent.PendingCastTargetId == targetId)
        {
            intent.PendingCastSkillId = 0;
            intent.PendingCastTargetId = 0;
            intent.PendingCastAtUnixMs = 0;
            intent.PendingCastCtrlPressed = false;
        }
    }

    void FanoutTargetUnselectedIfNeeded(ZoneEntity observer, int lostObjectId, bool clearedSelection)
    {
        if (!clearedSelection || observer.Session == null)
            return;
        if (CurrentTargetLossBatch is { SuppressOutbound: true })
            return;
        if (observer.Session is not { InWorld: true })
            return;

        var key = (observer.ObjectId, lostObjectId);
        if (CurrentTargetLossBatch != null)
        {
            if (!CurrentTargetLossBatch.Notified.Add(key))
                return;
        }

        NetBridge?.FanoutTargetUnselected([observer.ObjectId], lostObjectId);
        var peers = PeerWatchers(observer.ObjectId);
        peers.RemoveAll(id => !_byId.TryGetValue(id, out var peer) || peer.Session is not { InWorld: true });
        if (peers.Count > 0)
            NetBridge?.FanoutTargetUnselected(peers, lostObjectId, selectorObjectId: observer.ObjectId);
    }

    /// <summary>
    /// Mobius <c>Creature.teleToLocation</c> (<c>java/org/l2jmobius/gameserver/model/actor/Creature.java</c> @ CT0
    /// <c>e4b90cdf</c>): <c>abortAttack()</c>, <c>abortCast()</c>, unconditional <c>setTarget(null)</c>, then intention
    /// reset / <c>decayMe()</c>. Knownlist forget does not abort casts; teleport/relocate does.
    /// </summary>
    void ApplyMobiusTeleportRelocationReset(ZoneEntity entity)
    {
        if (entity.Session is not { } session)
            return;
        AbortCast(entity, "teleport", notify: false, force: true);
        entity.Intent.PendingPickupId = 0;
        entity.Intent.PendingPickupAtUnixMs = 0;
        AbortAttack(entity, "teleport", dropSwingInFlight: true);
        SetMoveActive(entity, false);
        entity.MovePath.Clear();
        entity.ClearMoveGeoHeightCache();

        int previous = session.SelectedTargetId;
        session.SelectedTargetId = 0;
        ClearAllQueuedCombatIntents(entity);
        if (previous > 0)
            FanoutTargetUnselectedIfNeeded(entity, previous, clearedSelection: true);
    }

    void ClearAllQueuedCombatIntents(ZoneEntity player)
    {
        long now = NowUnixMs();
        if (player.Intent.AutoAttackTargetId > 0 && player.Attack.IsAttackingNow(now))
            player.Attack.CancelInFlight(now);
        player.Intent.AutoAttackTargetId = 0;
        player.Intent.AutoAttackForced = false;
        player.Intent.PendingForceRevalidate = false;
        player.Intent.ApproachTargetId = 0;
        player.Intent.ApproachArriveUnixMs = 0;
        player.Intent.ApproachRetryAtUnixMs = 0;
        player.Intent.ApproachAttempts = 0;
        player.Intent.PendingCastSkillId = 0;
        player.Intent.PendingCastTargetId = 0;
        player.Intent.PendingCastAtUnixMs = 0;
        player.Intent.PendingCastCtrlPressed = false;
    }
}