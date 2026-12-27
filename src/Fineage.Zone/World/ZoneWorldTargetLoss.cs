namespace Fineage.Zone.World;

/// <summary>
/// BE-10 (#1426): when the knownlist link breaks, reconcile UI selection, combat intentions, and net fan-out without
/// aborting casts in flight.
/// </summary>
public sealed partial class ZoneWorld
{
    [ThreadStatic] static TargetLossBatch? t_targetLoss;

    sealed class TargetLossBatch
    {
        public readonly List<(ZoneEntity Observer, int LostObjectId, bool RetainDeadNpcSelection)> Pairs = [];
        public readonly HashSet<(int ObserverId, int LostId)> Notified = [];
        public bool SuppressOutbound;
        public int CoRelocateOwnerObjectId;
    }

    internal void BeginTargetLossBatch(bool suppressOutbound = false, int coRelocateOwnerObjectId = 0) =>
        t_targetLoss = new TargetLossBatch { SuppressOutbound = suppressOutbound, CoRelocateOwnerObjectId = coRelocateOwnerObjectId };

    internal void EndTargetLossBatch() => t_targetLoss = null;

    void QueueKnownlistTargetLoss(ZoneEntity observer, int lostObjectId, bool retainDeadNpcSelection = true)
    {
        if (observer.Session == null || lostObjectId <= 0)
            return;
        if (t_targetLoss == null)
        {
            if (ApplyKnownlistTargetLoss(observer, lostObjectId, retainDeadNpcSelection, out bool clearedSelection))
                FanoutTargetUnselectedIfNeeded(observer, lostObjectId, clearedSelection);
            return;
        }

        t_targetLoss.Pairs.Add((observer, lostObjectId, retainDeadNpcSelection));
    }

    void FlushTargetLossBatch()
    {
        var batch = t_targetLoss;
        if (batch is not { Pairs.Count: > 0 })
            return;

        foreach (var (observer, lostId, retainDeadNpc) in batch.Pairs)
        {
            if (ApplyKnownlistTargetLoss(observer, lostId, retainDeadNpc, out bool clearedSelection))
                FanoutTargetUnselectedIfNeeded(observer, lostId, clearedSelection);
        }
        batch.Pairs.Clear();
    }

    bool ApplyKnownlistTargetLoss(ZoneEntity observer, int lostObjectId, bool retainDeadNpcSelection, out bool clearedSelection)
    {
        clearedSelection = false;
        if (observer.Session is not { } session)
            return false;
        if (ShouldSkipKnownlistTargetLoss(observer, lostObjectId))
            return false;
        if (retainDeadNpcSelection && IsDeadNpcStillInWorld(lostObjectId))
            return false;

        if (session.SelectedTargetId == lostObjectId)
        {
            session.SelectedTargetId = 0;
            clearedSelection = true;
        }

        StopPlayerIntentsReferencingTarget(observer, lostObjectId);
        return true;
    }

    bool IsDeadNpcStillInWorld(int objectId) =>
        _byId.TryGetValue(objectId, out var entity) && entity.Kind == ZoneEntityKind.Npc && (entity.Dead || entity.CurHp <= 0);

    bool ShouldSkipKnownlistTargetLoss(ZoneEntity observer, int lostObjectId)
    {
        if (lostObjectId == observer.ObjectId)
            return true;
        if (t_targetLoss is { CoRelocateOwnerObjectId: > 0 } batch && observer.ObjectId == batch.CoRelocateOwnerObjectId
            && IsOwnedSummonOf(observer, lostObjectId))
            return true;
        return IsOwnedSummonOf(observer, lostObjectId);
    }

    bool IsOwnedSummonOf(ZoneEntity owner, int objectId)
    {
        if (SummonOf(owner)?.ObjectId == objectId)
            return true;
        return _byId.TryGetValue(objectId, out var entity) && entity.Summon?.OwnerObjectId == owner.ObjectId;
    }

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
        if (t_targetLoss is { SuppressOutbound: true })
            return;
        if (observer.Session is not { InWorld: true })
            return;

        var key = (observer.ObjectId, lostObjectId);
        if (t_targetLoss != null)
        {
            if (!t_targetLoss.Notified.Add(key))
                return;
        }

        NetBridge?.FanoutTargetUnselected([observer.ObjectId], lostObjectId);
        var peers = PeerWatchers(observer.ObjectId);
        peers.RemoveAll(id => !_byId.TryGetValue(id, out var peer) || peer.Session is not { InWorld: true });
        if (peers.Count > 0)
            NetBridge?.FanoutTargetUnselected(peers, lostObjectId, selectorObjectId: observer.ObjectId);
    }

    /// <summary>Mobius <c>Creature.teleToLocation</c> always calls <c>setTarget(null)</c> before rebuilding the knownlist.</summary>
    void ClearPlayerTargetOnTeleport(ZoneEntity player)
    {
        if (player.Session is not { } session)
            return;
        int previous = session.SelectedTargetId;
        if (previous == 0 || IsOwnedSummonOf(player, previous))
            return;
        session.SelectedTargetId = 0;
        FanoutTargetUnselectedIfNeeded(player, previous, clearedSelection: true);
    }
}