using Fineage.Zone.Geo;
using Fineage.Game;
using Fineage.Game.Quests;
using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Zone.Chat;
using Fineage.Zone.Combat;
using Fineage.Zone.Interest;
using Fineage.Zone.Spawns;
using Fineage.Zone.Drops;
using Fineage.Zone.Bosses;
using Fineage.Game.Shops;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Shops;
using Fineage.Zone.SevenSigns;
using Fineage.Zone.Dungeons;
using Fineage.Zone.Siege;
using Fineage.Zone.Olympiad;
using Fineage.Game.Services;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// Sanity clamp for one client move request (L2 units). This is a "is the packet plausible" guard,
    /// not a region boundary: click-to-move crosses a whole village, and every spawn map shares it.
    /// See <see cref="MoveLimits"/>.
    /// </summary>
    static bool WithinMoveRequest(int fromX, int fromY, int toX, int toY) =>
        MoveLimits.WithinStep(fromX, fromY, toX, toY);

    MoveTryResult TryMove(ZoneSession session, int destX, int destY, int destZ)
    {
        if (!IsLive(session))
            return MoveTryResult.Other("world");

        var entity = _byId[session.ObjectId];
        if (entity.Dead)
            return MoveTryResult.Other(InventoryProtocol.Dead);
        if (RefuseIfClientTeleportPending(entity) is { } teleportPending)
            return MoveTryResult.Other(teleportPending);
        // Mobius Creature.isMovementDisabled → isAlikeDead → Player.isAlikeDead includes _isFakeDeath, so a prone pawn
        // simply does not move; the move request is refused without standing it up.
        if (entity.FakeDeath)
            return MoveTryResult.Other(ActionProtocol.Blocked);
        if (IsImmobilized(entity))
            return MoveTryResult.Immobilized;
        if (entity.Sitting)
            return MoveTryResult.Sitting;

        // Mobius MoveBackwardToLocation.java:115-127: a GM click-teleport (Player.getTeleMode() > 0,
        // armed by admin_teleto / admin_instant_move) turns the ground click into a teleport to the
        // clicked point. Mode 1 is one-shot (reset to 0); mode 2 (admin_teleto r) stays armed.
        // The destination is still gated by the same loaded-region check every GM relocate uses.
        if (session.TeleMode > 0)
        {
            if (session.TeleMode == 1)
                session.TeleMode = 0;
            return MoveTryResult.FromOptionalError(AdminRelocate(session, entity, destX, destY, destZ, message: null));
        }

        // Origin/ObjectId filled here so Net and tests only pass destination; MoveToMsg remains the internal/ack shape.
        var move = new MoveToMsg
        {
            ObjectId = session.ObjectId,
            DestX = destX,
            DestY = destY,
            DestZ = destZ,
            OriginX = session.X,
            OriginY = session.Y,
            OriginZ = session.Z
        };

        if (entity.CastingUntilMs > NowUnixMs())
        {
            // Mobius PlayerAI.onIntentionMoveTo: casting → ActionFailed + saveNextIntention(MOVE_TO); runs after the cast.
            entity.Intent.QueuedMove = move;
            return MoveTryResult.Ok;
        }
        long moveNow = NowUnixMs();
        if (entity.Attack.IsAttackingNow(moveNow))
        {
            // Mobius PlayerAI.setIntentionMoveTo: isAllSkillsDisabled() || isCastingNow() || isAttackingNow() →
            // clientActionFailed(); _savedIntention = MOVE_TO; _savedMoveTo = loc; return. The swing (and the hit it
            // already scheduled) finishes; notifyActionReadyToAct replays the move at the swing end (OnReadyToAct).
            // The newest click replaces the saved one, as _savedMoveTo does.
            entity.Intent.QueuedMove = move;
            if (CombatTrace.Enabled)
                CombatTrace.Write("combat.move-queued",
                    ("t", moveNow), ("atk", entity.ObjectId), ("dest", $"{move.DestX},{move.DestY}"),
                    ("swingEnd", entity.Attack.SwingEndUnixMs));
            return MoveTryResult.Ok;
        }
        entity.Intent.QueuedMove = null;
        ClearSpawnProtectionOnPlayerAction(entity);
        // Sanity clamp for a single client move request, not a region gate: a click can be far away
        // (click-to-move across a village) and the same code runs for every spawn map.
        if (!WithinMoveRequest(entity.X, entity.Y, move.DestX, move.DestY))
            return MoveTryResult.Other("range");

        // Mobius PlayerAI.setIntentionMoveTo: every MoveToLocation replaces ATTACK / CAST / PICK_UP. The client only
        // sends MoveTo for a ground click or a keyboard step (position sync is ValidatePosition), so there is no
        // "approach sync" to keep: treating clicks near the approach path as sync swallowed the cancel.
        CancelAttackIntentionOnMove(session, move);
        // Mobius NextAction(EVT_ARRIVED, MOVE_TO, sitDown): a fresh move order cancels the pending sit.
        entity.Intent.SitOnArrive = false;
        if (NetBridge != null)
            return MoveTryResult.FromOptionalError(StartTimedMove(entity, session, move));

        // No Net client attached (unit-level world / selftest): keep the old snap so the caller's position is final.
        entity.X = move.DestX;
        entity.Y = move.DestY;
        entity.Z = move.DestZ;
        session.X = entity.X;
        session.Y = entity.Y;
        session.Z = entity.Z;
        ReconcileKnownlist(entity, ack: null);
        RecordBehavioralMove(session, move.DestX, move.DestY, move.DestZ);
        return MoveTryResult.Ok;
    }

    /// <summary>
    /// After <paramref name="entity"/> moved: AOI move, CharInfo to newly visible, MoveToAck to self + stayed,
    /// DeleteObject past the forget radius with <see cref="RangeAoi.ForgetSlack"/> hysteresis (Mobius knownlist).
    /// </summary>
    void ReconcileKnownlist(ZoneEntity entity, MoveToMsg? ack, HashSet<int>? captureAfter = null) =>
        ReconcileKnownlist(entity, ack, out _, captureAfter);

    /// <summary>
    /// The overload that also hands back the before-list. It is the reconcile scratch, so it is valid only until the
    /// next reconcile on this thread — which is all a caller that diffs the move needs.
    /// </summary>
    /// <param name="before">
    /// The mover's knownlist as it was before the AOI move. Same instance as the scratch: do not store it.
    /// </param>
    void ReconcileKnownlist(ZoneEntity entity, MoveToMsg? ack, out HashSet<int> before, HashSet<int>? captureAfter = null)
    {
        before = ReconcileBeforeScratch;
        before.Clear();
        before.UnionWith(entity.Knownlist);
        _aoi.Move(entity.ObjectId, entity.X, entity.Y);

        var after = captureAfter ?? ReconcileAfterScratch;
        after.Clear();
        CollectVisible(entity, after);
        foreach (int id in before)
        {
            if (!after.Contains(id) && _byId.TryGetValue(id, out var other) && other.InstanceId == entity.InstanceId &&
                _aoi.StillKnown(entity.ObjectId, id))
                after.Add(id);
        }

        List<int>? netWatchers = null;
        if (NetBridge != null && entity.Session != null && ack != null)
        {
            netWatchers = [entity.ObjectId];
        }

        foreach (int id in SortedExcept(after, before))
            LinkSeen(entity, id);
        foreach (int id in SortedShared(after, before))
        {
            if (ack != null && _byId.TryGetValue(id, out var other) && other.Session != null)
                netWatchers?.Add(other.ObjectId);
        }

        BeginTargetLossBatch();
        try
        {
            foreach (int id in SortedExcept(before, after))
                Forget(entity, id);
            FlushTargetLossBatch();
        }
        finally
        {
            EndTargetLossBatch();
        }

        // The anchor advances with the reconcile, not with the AOI store: a move-start shortcut compares the
        // destination cell against this value, so it must name the cell whose watch set is actually in Knownlist.
        StampKnownlistRefreshAnchor(entity);

        if (netWatchers is { Count: > 0 } && NetBridge != null && ack != null)
        {
            if (_knownlistDiffActive)
                CapturePendingPacketMoveFanout(netWatchers, ack, entity.Running);
            else
                NetBridge.FanoutMoveState(
                    netWatchers,
                    entity.ObjectId,
                    RequireWireGeneration(entity),
                    ack.OriginX, ack.OriginY, ack.OriginZ,
                    ack.DestX, ack.DestY, ack.DestZ,
                    entity.Running);
        }
    }

    void LinkSeen(ZoneEntity self, int otherId)
    {
        if (self.Session == null || !_byId.TryGetValue(otherId, out var other))
            return;

        self.Knownlist.Add(otherId);
        TrackWatcher(self.ObjectId, otherId);
        if (other.Session != null)
        {
            // Invisible self must not appear on a non-GM peer's knownlist (Mobius hide / admin_invis).
            if (!(self.Invisible && !_admin.IsAdminAccount(other)))
            {
                other.Knownlist.Add(self.ObjectId);
                TrackWatcher(other.ObjectId, self.ObjectId);
            }
        }
        else
            TrackThink(other);
    }

    void Forget(ZoneEntity self, int otherId)
    {
        bool selfRemoved = false;
        if (self.Session != null)
        {
            if (self.Knownlist.Remove(otherId))
            {
                UntrackWatcher(self.ObjectId, otherId);
                selfRemoved = true;
            }
        }

        if (!_byId.TryGetValue(otherId, out var other))
        {
            if (selfRemoved)
                QueueKnownlistTargetLoss(self, otherId);
            return;
        }
        bool otherRemoved = other.Knownlist.Remove(self.ObjectId);
        if (otherRemoved)
            UntrackWatcher(other.ObjectId, self.ObjectId);

        if (selfRemoved)
            QueueKnownlistTargetLoss(self, otherId);
        if (otherRemoved && other.Session != null)
            QueueKnownlistTargetLoss(other, self.ObjectId);
    }

    /// <returns>False when nothing was detached (stale session / object id).</returns>
    internal bool TryDetachPlayer(
        ZoneSession session,
        bool capturePersist,
        out ZoneEntity? detached,
        out UnlinkPersistSnapshot? snapshot)
    {
        detached = null;
        snapshot = null;
        if (session.ObjectId == 0 || !_byId.TryGetValue(session.ObjectId, out var entity))
        {
            session.InWorld = false;
            return false;
        }

        if (!ReferenceEquals(entity.Session, session))
        {
            session.InWorld = false;
            return false;
        }

        DiscardPlayerTeleportSpawnShieldTracking(entity);

        session.InWorld = false;
        session.SelectedTargetId = 0;
        entity.Intent.AutoAttackTargetId = 0;
        entity.Intent.ClearApproach();
        entity.Intent.PendingCastSkillId = 0;
        entity.Intent.PendingCastTargetId = 0;
        entity.Intent.PendingCastAtUnixMs = 0;

        int leaverId = session.ObjectId;
        int[] seen = entity.Knownlist.ToArray();
        BeginTargetLossBatch();
        try
        {
            foreach (var player in Players())
            {
                if (player.Session is not { InWorld: true } ps || ps.ObjectId == leaverId)
                    continue;
                if (ps.SelectedTargetId == leaverId
                    || player.Intent.AutoAttackTargetId == leaverId
                    || player.Intent.ApproachTargetId == leaverId
                    || player.Intent.PendingCastTargetId == leaverId)
                    QueueKnownlistTargetLoss(player, leaverId);
            }

            foreach (int id in seen)
            {
                if (!_byId.TryGetValue(id, out var other))
                    continue;
                if (other.Knownlist.Remove(leaverId))
                {
                    UntrackWatcher(other.ObjectId, leaverId);
                    if (other.Session is { InWorld: true })
                        QueueKnownlistTargetLoss(other, leaverId);
                }
            }
            FlushTargetLossBatch();
        }
        finally
        {
            EndTargetLossBatch();
        }

        EndNpcTalkSession(entity);
        AbortCast(entity, "logout", notify: false, force: true);
        NoteOlympiadDisconnect(entity);
        UnsummonOnLeave(entity);
        RemoveAllCubics(entity, broadcast: false);
        DuelOnLeave(entity);

        foreach (int id in entity.Knownlist)
            UntrackWatcher(session.ObjectId, id);
        entity.Knownlist.Clear();
        entity.DropNetWatcherAudience();
        DropWatcherIndex(session.ObjectId);
        _aoi.Leave(session.ObjectId);
        // Drop the HP hook with the entity: a later write on the detached body must not reach the tutorial engine.
        entity.HpChanged = null;
        _byId.Remove(session.ObjectId);
        ForgetInWorldPlayer(session.ObjectId);
        foreach (int id in seen)
        {
            if (_byId.TryGetValue(id, out var other))
                ReleaseThink(other);
        }
        RefreshPlayerActiveRegions();
        session.InWorld = false;
        _chat.Left(session.ObjectId);

        PartyPlayerLeftWorld(session.ObjectId, session.Name);
        ClearPartyMatchOnLeave(session.ObjectId);
        TradePlayerLeftWorld(session.ObjectId);
        BossZoneOnPlayerLogout(entity);
        ForgetRuleZoneState(session.ObjectId);
        PrivateStorePlayerLeftWorld(session.ObjectId);
        FriendPlayerLeftWorld(session.ObjectId);
        ClanPlayerLeftWorld(session.ObjectId, session.Name);
        // The one cleanup of the request board, after every kind's own leave handler had its chance to read the asks
        // (the clan one tells the inviter): Mobius Player.deleteMe clears the active requester; the zone also drops the
        // asks the leaver sent, so no target stays blocked by a dead ask.
        DropPendingRequestsOf(session.ObjectId);

        detached = entity;
        if (capturePersist)
        {
            // The economy is NOT staged here. TryDetachPlayer only detaches the entity and captures
            // the unlinked persist snapshot. Economy staging and commit happen in PersistUnlinkSnapshot
            // on the logout lane (fineage-logout-persist), where InSimulationStep == false so
            // TryCommitDirtyEconomy waits for the durable batch (WaitForBatch) without tripping
            // AssertNoBlockingWaitOnSimulationThread.
            snapshot = new UnlinkPersistSnapshot(session, entity);
        }

        // The Net despawn for the leaver is owned by NetZoneServer.LeaveNetAsync (it knows the connection's
        // EntityId and unregisters the presence); fanning it here too would double-remove the same entity.
        return true;
    }

    /// <summary>Vitals / quests / effects / presence / economy — runs after the leave, from its snapshot.
    /// Economy is staged and committed here on the logout lane (fineage-logout-persist), where
    /// InSimulationStep == false so TryCommitDirtyEconomy waits for the durable batch (WaitForBatch)
    /// without tripping AssertNoBlockingWaitOnSimulationThread.
    /// </summary>
    void StageUnlinkEconomyDirty(UnlinkPersistSnapshot snapshot)
    {
        var session = snapshot.Session;
        var entity = snapshot.Entity;
        using (_economyLock.Enter())
        {
            if (entity.Inventory != null)
                _dirtyInventories[session.ObjectId] = (session, entity.Inventory);
            if (entity.Warehouse != null)
                _dirtyWarehouses[session.ObjectId] = entity;
            if (entity.Freight != null)
                _dirtyFreight[session.ObjectId] = entity;
        }
    }

    /// <summary>Character snapshot rows queued for the persist worker (same fields as logout, without economy).</summary>
    void StageUnlinkCharacterSnapshots(UnlinkPersistSnapshot snapshot)
    {
        var session = snapshot.Session;
        var entity = snapshot.Entity;
        SaveVitals(session, entity);
        SaveQuestProgress(session, entity);
        SaveEffects(session, entity);
        SavePresence(session, entity.X, entity.Y, entity.Z, touchAccess: false);
    }

    void PersistUnlinkSnapshot(UnlinkPersistSnapshot snapshot)
    {
        var session = snapshot.Session;
        var entity = snapshot.Entity;

        DropSupersededSessionFenceForLogoutFlush(session);

        // Only when a stolen batch is still in flight: wait for it, then load the durable bag so this logout commit
        // does not restage inventory the batch already wrote (#1581). Skip when nothing is in flight — the snapshot
        // inventory is authoritative and must not be replaced from a stale store row (weight, shortcuts, leave tests).
        bool priorInFlight = !InSimulationStep && IsEconomyInFlight(session.ObjectId);
        if (priorInFlight)
            ResyncInventoryAfterDurableEconomy(session, entity);

        // When a step batch for this character is already durable, restaging bags queues a redundant logout batch.
        // Reconnect storms backed up the logout lane and exceeded EnterChainBudget (#1581 reconnect-storm).
        bool economyAlreadyDurable = priorInFlight && !EconomyPendingFor(session.ObjectId);

        if (!economyAlreadyDurable)
        {
            StageUnlinkEconomyDirty(snapshot);
            DropSupersededSessionFenceForLogoutFlush(session);
            TryCommitDirtyEconomy(discardWithoutPublish: session.ObjectId);
        }
        else
        {
            entity.Inventory?.DiscardChanges();
        }

        StageUnlinkCharacterSnapshots(snapshot);
    }

    /// <summary>Test hook: the next logout flush throws (simulates a failing character store).</summary>
    internal bool FailNextLogoutFlush { get; set; }

    /// <summary>Tests only. When &gt;= 0, the trade row transfer with this zero-based index fails after prior rows succeed.</summary>
    internal int TradeFailTransferAfterSuccess { get; set; } = -1;

    /// <summary>
    /// Drains queued character snapshots, then drops the account session lease. Lease release must follow the flush so
    /// background persist workers still hold a valid <see cref="AccountSessionFence"/>.
    /// </summary>
    void CompleteCharacterLogoutPersist(int objectId, ZoneSession session, TimeSpan? flushBudget = null)
    {
        AccountSessionFence leaseToRelease = session.SessionFence;
        bool releaseLease = false;
        try
        {
            if (_accounts != null
                && session.SessionFence.IsValid
                && _accounts.TryGetActiveSessionFence(session.Account, objectId, out AccountSessionFence active)
                && active.IsValid
                && (active.SessionId != session.SessionFence.SessionId
                    || active.Generation != session.SessionFence.Generation))
            {
                _snapshots.CancelOwner(CharacterPersistWorker.CharacterDomain, objectId, "session superseded");
                return;
            }

            releaseLease = true;
            TimeSpan budget = flushBudget ?? EnterChainBudget;
            if (FailNextLogoutFlush)
            {
                FailNextLogoutFlush = false;
                throw new InvalidOperationException(
                    $"Character {objectId} for account {session.Account} could not be saved on logout.");
            }

            if (!FlushCharacterSnapshots(objectId, budget))
            {
                DropSupersededSessionFenceForLogoutFlush(session);
                session.ClearSessionFenceForEvictFlush();
                if (!FlushCharacterSnapshots(objectId, budget))
                {
                    ZoneLog.Error(
                        $"logout snapshot flush failed character={objectId} account={session.Account}");
                    _snapshots.CancelOwner(CharacterPersistWorker.CharacterDomain, objectId, "logout flush abandoned");
                    throw new InvalidOperationException(
                        $"Character {objectId} for account {session.Account} could not be saved on logout.");
                }
            }
        }
        finally
        {
            if (releaseLease)
                ReleaseCharacterSession(session.Account, objectId, leaseToRelease);
        }
    }
}
