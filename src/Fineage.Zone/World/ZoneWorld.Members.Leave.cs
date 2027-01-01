using System.Collections.Concurrent;
using System.Diagnostics;
using Fineage.Accounts;
using Fineage.Accounts.Security;
using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Protocol;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Characters detached for same-session re-enter are waiting off-step for their own durable barrier.</summary>
    readonly ConcurrentDictionary<int, byte> _sameSessionReenterBarrier = new();

    /// <summary>
    /// Shared leave / kick / same-session re-enter barrier: auditable economy ledger flush, then durable inventory rows
    /// for <paramref name="objectId"/>, without leaving stale deferred maps.
    /// </summary>
    bool TryFlushPlayerPersistBarrier(int objectId, ZoneSession session, ZoneEntity live)
    {
        using (_economyLock.Enter())
        {
            if (live.Inventory != null)
                _dirtyInventories[objectId] = (session, live.Inventory);
        }

        if (!TryCommitDirtyEconomy(discardWithoutPublish: objectId))
        {
            ZoneLog.Warn($"player persist blocked object {objectId}: auditable economy commit failed");
            return false;
        }

        // Inside a step the batch is queued only; waiting here would block StepSimulation for up to 30s (#990 reconnect).
        if (InSimulationStep)
            return true;

        if (!AwaitEconomyPersistOffStepBlocking())
        {
            ZoneLog.Warn($"player persist timed out object {objectId}: economy batches still pending");
            return false;
        }

        live.Inventory?.DiscardChanges();
        return true;
    }

    /// <summary>
    /// Off the simulation step: enqueue this character's staged economy, waiting out reservation conflicts until
    /// <paramref name="deadlineTimestamp"/>.
    /// </summary>
    bool TryEnqueueReenterEconomyBarrier(
        int objectId,
        long deadlineTimestamp,
        CancellationToken ct,
        out Task<bool>? economyCompletion)
    {
        economyCompletion = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            TimeSpan budget = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadlineTimestamp);
            if (budget <= TimeSpan.Zero)
                return false;

            if (TryEnqueueDirtyEconomy(objectId, out economyCompletion))
                return true;

            if (_economyPersist == null)
                return false;

            if (!_economyPersist.WaitForReenterEnqueueUnblock(objectId, budget, this, ct))
                return false;
            Thread.Sleep(5);
        }
    }

    /// <summary>
    /// Off-step: no in-flight or dirty economy left for this character except what the barrier itself commits.
    /// </summary>
    bool DrainCharacterEconomyUntilDurable(int objectId, long deadlineTimestamp, CancellationToken ct)
    {
        if (_economyPersist == null)
            return !HasDirtyEconomyForCharacter(objectId) && !IsEconomyInFlight(objectId);

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            TimeSpan budget = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadlineTimestamp);
            if (budget <= TimeSpan.Zero)
                return false;

            if (!_economyPersist.WaitForCharacterEconomyQuiescence(objectId, budget, this, ct))
            {
                if (!HasDirtyEconomyForCharacter(objectId))
                    return false;
                Thread.Sleep(5);
                continue;
            }

            if (!HasDirtyEconomyForCharacter(objectId))
                return true;

            if (!TryEnqueueDirtyEconomy(objectId, out Task<bool>? completion))
            {
                if (!_economyPersist.WaitForReenterEnqueueUnblock(objectId, budget, this, ct))
                    return false;
                Thread.Sleep(5);
                continue;
            }

            if (completion == null)
                return !HasDirtyEconomyForCharacter(objectId);

            budget = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadlineTimestamp);
            if (budget <= TimeSpan.Zero)
                return false;
            if (!_economyPersist.WaitForBatch(completion, budget, this) || !completion.Result)
                return false;
        }
    }

    /// <summary>
    /// Simulation step only: capture logout-equivalent snapshots, detach, and mark between-world. Economy enqueue and
    /// durable wait happen off-step (#1587).
    /// </summary>
    internal bool TryPrepareSameSessionReenterDetach(ZoneSession session, out int petControlObjectId)
    {
        petControlObjectId = 0;
        if (!session.InWorld)
            return true;
        if (!TryGetLivePlayer(session, out var live))
        {
            string reason = $"enter refused: character {session.ObjectId} is marked in the world but has no live player";
            session.EnterRefusal = reason;
            ZoneLog.Warn(reason);
            session.InWorld = false;
            return false;
        }

        var unlink = new UnlinkPersistSnapshot(session, live);
        if (SummonOf(live) is { } summon && summon.Summon?.Pet != null)
            petControlObjectId = summon.Summon.Pet.ControlObjectId;

        StageUnlinkCharacterSnapshots(unlink);
        StageUnlinkEconomyDirty(unlink);

        if (!TryDetachPlayer(session, capturePersist: false, out _, out _))
        {
            session.EnterRefusal = $"enter refused: character {session.ObjectId} could not leave before re-enter";
            return false;
        }

        _lastPresenceSaveMs.TryRemove(session.ObjectId, out _);
        _pendingPresenceAccess.TryRemove(session.ObjectId, out _);
        _sameSessionReenterBarrier[session.ObjectId] = 0;
        return true;
    }

    internal bool IsSameSessionReenterBarrierPending(int objectId) =>
        _sameSessionReenterBarrier.ContainsKey(objectId);

    internal void ClearSameSessionReenterBarrier(int objectId) =>
        _sameSessionReenterBarrier.TryRemove(objectId, out _);

    internal async Task<string?> AwaitSameSessionReenterBarrierOffStepAsync(
        int objectId,
        Task<bool>? economyCompletion,
        int petControlObjectId,
        long deadlineTimestamp,
        CancellationToken ct)
    {
        try
        {
            TimeSpan Budget() => Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadlineTimestamp);
            if (Budget() <= TimeSpan.Zero)
            {
                return $"enter refused: character {objectId} re-enter barrier timed out after {EnterChainBudget.TotalSeconds:0.#}s";
            }

            bool ok;
            try
            {
                ok = await RunBarrierWaitWithCancellation(ct, () =>
                {
                    if (_economyPersist != null)
                    {
                        if (economyCompletion != null)
                        {
                            if (!_economyPersist.WaitForBatch(economyCompletion, Budget(), this)
                                || !economyCompletion.Result)
                                return false;
                        }

                        if (!DrainCharacterEconomyUntilDurable(objectId, deadlineTimestamp, ct))
                            return false;
                    }

                    var characterFlush =
                        _snapshots.RequestFlush(CharacterPersistWorker.CharacterDomain, objectId);
                    if (!_snapshots.WaitFlush(characterFlush, Budget()))
                        return false;
                    if (petControlObjectId > 0)
                    {
                        var petFlush =
                            _snapshots.RequestFlush(CharacterPersistWorker.PetDomain, petControlObjectId);
                        if (!_snapshots.WaitFlush(petFlush, Budget()))
                            return false;
                    }

                    return true;
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                ZoneLog.Warn(
                    $"re-enter barrier wait failed character={objectId}: {ex.GetType().Name}: {ex.Message}");
                return $"enter refused: character {objectId} re-enter durable barrier failed or timed out after {EnterChainBudget.TotalSeconds:0.#}s";
            }

            if (ok)
                return null;
            return $"enter refused: character {objectId} re-enter durable barrier failed or timed out after {EnterChainBudget.TotalSeconds:0.#}s";
        }
        finally
        {
            ClearSameSessionReenterBarrier(objectId);
        }
    }

    static async Task<bool> RunBarrierWaitWithCancellation(CancellationToken ct, Func<bool> work)
    {
        Task<bool> running = Task.Run(work, CancellationToken.None);
        Task completed = await Task.WhenAny(running, Task.Delay(Timeout.InfiniteTimeSpan, ct)).ConfigureAwait(false);
        if (completed != running)
            throw new OperationCanceledException(ct);
        return await running.ConfigureAwait(false);
    }

    void ClearDeferredPersistRows(int objectId)
    {
        using (_economyLock.Enter())
        {
            _dirtyInventories.Remove(objectId);
            _dirtyWarehouses.Remove(objectId);
            _dirtyFreight.Remove(objectId);
        }
        _lastPresenceSaveMs.TryRemove(objectId, out _);
        _pendingPresenceAccess.TryRemove(objectId, out _);
    }

    /// <summary>
    /// The account session lease is captured during zone auth (ticket consume). Enter verifies the fence is still valid.
    /// </summary>
    void RequireValidSessionLease(ZoneSession session)
    {
        if (_accounts == null)
            return;
        if (session.ObjectId <= 0)
            throw new InvalidOperationException($"session lease missing for character {session.ObjectId}");
        if (!session.HasValidSessionFence)
            throw new InvalidOperationException($"session fence missing for account {session.Account}");
        if (SessionFenceMatchesMirror(session))
            return;

        SecurityEventLog.Write(
            SecurityEvent.SessionLeaseRefused(
                SecurityEventSurfaces.ZoneAdmin,
                session.Account,
                session.ObjectId,
                SessionOwner));
        ZoneLog.Warn(
            $"session fence rejected character={session.ObjectId} account={session.Account} generation={session.SessionFence.Generation} zone={SessionOwner}");
        throw new InvalidOperationException(
            $"session fence rejected character={session.ObjectId} account={session.Account} generation={session.SessionFence.Generation}");
    }

    bool SessionFenceMatchesMirror(ZoneSession session)
    {
        if (_accounts == null || !session.HasValidSessionFence)
            return false;
        return _accounts.TryGetActiveSessionFence(session.Account, session.ObjectId, out AccountSessionFence active)
            && active.IsValid
            && active.SessionId == session.SessionFence.SessionId
            && active.Generation == session.SessionFence.Generation;
    }

    /// <summary>
    /// Drops the lease when the session's last write landed, so a delete is allowed again. Takes the id, not the live
    /// entity: this runs on the logout lane after the detach, when the id map no longer holds the character.
    /// </summary>
    void ReleaseCharacterSession(string account, int objectId, AccountSessionFence sessionFence)
    {
        if (_accounts == null || objectId <= 0)
            return;
        if (!sessionFence.IsValid)
            return;
        _sessionLeases.ReleaseAndWait(account, objectId, sessionFence, EnterChainBudget);
    }

    void ReleaseCharacterSession(ZoneSession session) =>
        ReleaseCharacterSession(session.Account, session.ObjectId, session.SessionFence);

    /// <summary>
    /// Drops a pre-enter auth lease when the player selects another character without having entered the world.
    /// </summary>
    internal void ReleasePreEnterCharacterLease(ZoneSession session) => ReleaseCharacterSession(session);

    /// <summary>
    /// Handoff takeover can bump the lease while this logout snapshot is still flushing; economy and vitals then use
    /// the offline fence path so the evicted session's last durable state still lands.
    /// </summary>
    void DropSupersededSessionFenceForLogoutFlush(ZoneSession session)
    {
        if (_accounts == null || !session.HasValidSessionFence || SessionFenceMatchesMirror(session))
            return;
        ZoneLog.Warn(
            $"session fence superseded at logout flush character={session.ObjectId} account={session.Account} generation={session.SessionFence.Generation}");
        session.ClearSessionFenceForEvictFlush();
    }

    /// <summary>Lease worker refresh showed another login owns the fence (#1586).</summary>
    internal bool EndSessionForStolenLease(int objectId, AccountSessionFence reportedFence)
    {
        if (!reportedFence.IsValid)
            return false;
        if (!_byId.TryGetValue(objectId, out var live) || live.Session is not { } session)
            return false;
        if (!session.HasValidSessionFence
            || session.SessionFence.SessionId != reportedFence.SessionId
            || session.SessionFence.Generation != reportedFence.Generation)
            return false;
        ZoneLog.Warn(
            $"session lease stolen; ending live session character={objectId} account={session.Account} generation={session.SessionFence.Generation}");
        SecurityEventLog.Write(
            SecurityEvent.SessionLeaseRefused(
                SecurityEventSurfaces.ZoneAdmin,
                session.Account,
                objectId,
                SessionOwner));
        ZoneEnterFailure.SetOwnershipLost(session, "session lease stolen; another login holds this character");
        DiscardStolenSessionUnsavedState(session, live);
        NetBridge?.FanoutSystemMessage(
            [objectId],
            new Fineage.Protocol.SystemMessageMsg
            {
                Id = ChatProtocol.SystemPlain,
                Text = ZoneEnterFailure.OwnershipLostClientMessage,
                Params = [],
            });
        if (session.InWorld)
            TryDetachPlayer(session, capturePersist: false, out _, out _);
        session.ClearSessionFenceForEvictFlush();
        DisconnectOwnershipLostImmediately(objectId);
        _sessionLeases.UntrackOnline(objectId, reportedFence);
        return true;
    }

    void DiscardStolenSessionUnsavedState(ZoneSession session, ZoneEntity live)
    {
        int objectId = session.ObjectId;
        var discardIds = new HashSet<int> { objectId };
        if (_tradeByPlayer.TryGetValue(objectId, out ZoneTradeSession? trade))
        {
            int partnerId = trade.RequestorObjectId == objectId
                ? trade.PartnerObjectId
                : trade.RequestorObjectId;
            discardIds.Add(partnerId);
            CancelTradeSession(trade);
            if (_byId.TryGetValue(partnerId, out var partner)
                && partner.Session is { } partnerSession
                && partner.Inventory is { } partnerInventory)
            {
                using (_economyLock.Enter())
                    _dirtyInventories[partnerId] = (partnerSession, partnerInventory);
            }
        }

        using (_economyLock.Enter())
        {
            foreach (int id in discardIds)
            {
                _dirtyInventories.Remove(id);
                _dirtyWarehouses.Remove(id);
                _dirtyFreight.Remove(id);
            }
        }

        TryCommitDirtyEconomy(discardWithoutPublish: null, discardIds);
        foreach (int id in discardIds)
        {
            if (_byId.TryGetValue(id, out var entity) && entity.Inventory != null)
                entity.Inventory.DiscardChanges();
        }
    }

    void DisconnectOwnershipLostImmediately(int objectId)
    {
        if (_netBridge is not OutboxingWorldEventPublisher outbox
            || outbox.InnerPublisher is not Net.NetWorldEventPublisher net)
        {
            return;
        }

        net.DisconnectOwnershipLost(objectId, ZoneEnterFailure.OwnershipLostClientMessage);
    }

    /// <summary>
    /// This zone's id (<c>FINEAGE_ZONE_ID</c>). Start-up recovery drops leases under this id because a fresh process
    /// holds nobody in the world.
    /// </summary>
    internal string SessionOwner { get; set; } = ResolveSessionOwner();

    internal const string SessionOwnerVariable = "FINEAGE_ZONE_ID";

    static string ResolveSessionOwner()
    {
        string? configured = Environment.GetEnvironmentVariable(SessionOwnerVariable);
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();
        try
        {
            return ZoneIdentity.Resolve();
        }
        catch (InvalidOperationException)
        {
            return "zone-1";
        }
    }

    bool PersistInventoryNow(ZoneSession session, PlayerInventory inventory)
    {
        RefreshWeightPenaltyAfterInventoryChange(session);
        using (_economyLock.Enter())
            _dirtyInventories[session.ObjectId] = (session, inventory);
        if (!TryCommitDirtyEconomy(discardWithoutPublish: session.ObjectId))
            return false;
        inventory.DiscardChanges();
        return true;
    }

    /// <summary>
    /// Waits until this character's snapshots and every pet snapshot have been written. False when that wait times out;
    /// the timeout itself is logged by the worker.
    /// </summary>
    bool DrainCharacterSnapshots(int objectId)
    {
        CharacterPersistThreading.AssertNoBlockingWaitOnSimulationThread(InSimulationStep, nameof(DrainCharacterSnapshots));
        TimeSpan budget = TimeSpan.FromSeconds(2);
        var characterFlush = _snapshots.RequestFlush(CharacterPersistWorker.CharacterDomain, objectId);
        var petFlush = _snapshots.RequestFlush(CharacterPersistWorker.PetDomain, ownerId: null);
        return _snapshots.WaitFlush(characterFlush, budget) && _snapshots.WaitFlush(petFlush, budget);
    }

    /// <summary>Logout / evict: durable character and pet snapshots on the persist thread. Failures stay queued.</summary>
    bool FlushCharacterSnapshots(int objectId, TimeSpan budget)
    {
        CharacterPersistThreading.AssertNoBlockingWaitOnSimulationThread(InSimulationStep, nameof(FlushCharacterSnapshots));
        var characterFlush = _snapshots.RequestFlush(CharacterPersistWorker.CharacterDomain, objectId);
        var petFlush = _snapshots.RequestFlush(CharacterPersistWorker.PetDomain, ownerId: null);
        return _snapshots.WaitFlush(characterFlush, budget) && _snapshots.WaitFlush(petFlush, budget);
    }

    bool CharacterStoreMoved(int objectId, long characterEpoch, long petEpoch) =>
        _snapshots.OwnerEpoch(CharacterPersistWorker.CharacterDomain, objectId) != characterEpoch
        || _snapshots.HasPending(CharacterPersistWorker.CharacterDomain, objectId)
        || _snapshots.DomainEpoch(CharacterPersistWorker.PetDomain) != petEpoch
        || _snapshots.HasPendingDomain(CharacterPersistWorker.PetDomain);

    /// <summary>Insert-time fence only: in-world detach + durable wait happen before the off-tick load (#1587).</summary>
    bool TryPrepareSameSessionReenter(ZoneSession session, long characterEpoch, long petEpoch, out bool reload)
    {
        if (session.InWorld)
        {
            session.EnterRefusal = $"enter refused: character {session.ObjectId} still in world at insert (re-enter prepare missing)";
            reload = false;
            return false;
        }

        reload = CharacterStoreMoved(session.ObjectId, characterEpoch, petEpoch);
        return !reload;
    }

    internal bool HasDeferredInventory(int objectId)
    {
        using (_economyLock.Enter())
            return _dirtyInventories.ContainsKey(objectId);
    }


    /// <summary>Test hook: the logout commit an off-step leaver runs (PersistUnlinkSnapshot), on the caller thread.</summary>
    internal bool CommitEconomyOffStep(int leavingObjectId) =>
        TryCommitDirtyEconomy(discardWithoutPublish: leavingObjectId);

    internal void StartCharacterSnapshots() => _snapshots.Start();

    internal void PauseCharacterSnapshots() => _snapshots.Pause();

    internal void ResumeCharacterSnapshots() => _snapshots.Resume();

    internal void StopCharacterSnapshots() => _snapshots.Stop();

    internal void StartEconomyPersist()
    {
        // Hand-stepped tests start economy without the full loop; the logout lane must be live too so
        // BeginLogoutSave stays visible until PersistUnlinkSnapshot runs off-thread (#1581 / #1586 relog chain).
        _logoutPersist.Start();
        _economyPersist?.Start();
    }

    internal void StopEconomyPersist() => _economyPersist?.Stop();

    internal int EconomyPersistWriterThreadId => _economyPersist?.LastWriterThreadId ?? 0;

    internal int EconomyPersistPending => _economyPersist?.PendingCount ?? 0;

    internal bool DrainEconomyPersist()
    {
        if (_economyPersist == null)
            return true;
        if (!_economyPersist.WaitForAllBatches(TimeSpan.FromSeconds(10), this))
            return false;
        DriveRegenAffinity();
        // A test hook runs off-step and DriveRegenAffinity leaves the world "driven", so this one needs the turn itself.
        using (_affinity.Step())
            _economyPersist.DrainCompletions(this);
        return true;
    }

    internal void WaitForEconomyPersistBatches() =>
        _economyPersist?.WaitForAllBatches(TimeSpan.FromSeconds(1), this);

    internal void StageDeferredInventory(ZoneSession session, PlayerInventory inventory)
    {
        using (_economyLock.Enter())
            _dirtyInventories[session.ObjectId] = (session, inventory);
    }

    internal void StageDirtyWarehouse(int objectId, ZoneEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        using (_economyLock.Enter())
            _dirtyWarehouses[objectId] = player;
    }

    internal void StageDirtyFreight(int objectId, ZoneEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        using (_economyLock.Enter())
            _dirtyFreight[objectId] = player;
    }

    internal PrivateWarehouse CreatePrivateWarehouse() => new(_game.Items, _itemIds);

    /// <summary>Queues an offline bag write the same way freight reopen does (#984).</summary>
    internal void QueueOfflineEconomyBag(EconomyBagWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);
        using (_economyLock.Enter())
        {
            for (int i = _dirtyOfflineBags.Count - 1; i >= 0; i--)
            {
                if (_dirtyOfflineBags[i].CharacterId != write.CharacterId)
                    continue;
                var existing = _dirtyOfflineBags[i];
                if (write.Inventory != null)
                    existing.Inventory = write.Inventory;
                if (write.Warehouse != null)
                    existing.Warehouse = write.Warehouse;
                if (write.Freight != null)
                    existing.Freight = write.Freight;
                return;
            }

            _dirtyOfflineBags.Add(write);
        }
    }
}