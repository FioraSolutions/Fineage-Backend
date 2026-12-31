using Fineage.Accounts;
using Fineage.Accounts.Security;
using Fineage.Game;
using Fineage.Game.Services;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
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
        if (_accounts.TryRefreshAccountSessionLease(session.Account, session.SessionFence))
            return;
        if (_accounts.TryGetActiveSessionFence(session.Account, session.ObjectId, out AccountSessionFence active)
            && active.IsValid
            && active.SessionId == session.SessionFence.SessionId
            && active.Generation == session.SessionFence.Generation
            && _accounts.TryRefreshAccountSessionLease(session.Account, active))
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

    /// <summary>Keeps the lease fresh while the session lives; a stale fence is not refreshed.</summary>
    void RefreshCharacterSession(ZoneSession session)
    {
        if (_accounts == null || session.ObjectId <= 0 || !session.HasValidSessionFence)
            return;
        if (!_accounts.TryRefreshAccountSessionLease(session.Account, session.SessionFence))
            ZoneLog.Warn(
                $"session lease refresh failed character={session.ObjectId} account={session.Account} generation={session.SessionFence.Generation}");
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
        if (!_accounts.TryReleaseAccountSessionLease(account, objectId, sessionFence))
            ZoneLog.Warn(
                $"session lease release failed character={objectId} account={account} generation={sessionFence.Generation}");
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
        if (_accounts == null
            || !session.HasValidSessionFence
            || _accounts.TryRefreshAccountSessionLease(session.Account, session.SessionFence))
            return;
        ZoneLog.Warn(
            $"session fence superseded at logout flush character={session.ObjectId} account={session.Account} generation={session.SessionFence.Generation}");
        session.ClearSessionFenceForEvictFlush();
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

    void ReloadCharacterRecord(ZoneSession session, ref CharacterRecord? stored)
    {
        if (_accounts == null || session.ObjectId <= 0)
            return;
        stored = _accounts.FindById(session.Account, session.ObjectId);
    }

    /// <summary>
    /// Waits until this character's snapshots and every pet snapshot have been written. False when that wait times out;
    /// the timeout itself is logged by the worker.
    /// </summary>
    bool DrainCharacterSnapshots(int objectId) =>
        _snapshots.DrainOwner(CharacterPersistWorker.CharacterDomain, objectId, TimeSpan.FromSeconds(2))
        && _snapshots.DrainDomain(CharacterPersistWorker.PetDomain, TimeSpan.FromSeconds(2));

    /// <summary>Logout / evict: write this character and any pet snapshots on the caller. Failures stay queued.</summary>
    bool FlushCharacterSnapshots(int objectId) =>
        _snapshots.FlushSync(CharacterPersistWorker.CharacterDomain, objectId)
        && _snapshots.FlushSync(CharacterPersistWorker.PetDomain, ownerId: null);

    bool CharacterStoreMoved(int objectId, long characterEpoch, long petEpoch) =>
        _snapshots.OwnerEpoch(CharacterPersistWorker.CharacterDomain, objectId) != characterEpoch
        || _snapshots.HasPending(CharacterPersistWorker.CharacterDomain, objectId)
        || _snapshots.DomainEpoch(CharacterPersistWorker.PetDomain) != petEpoch
        || _snapshots.HasPendingDomain(CharacterPersistWorker.PetDomain);

    /// <summary>Flush + reload durable state, then detach without double-writing the same snapshot.</summary>
    /// <summary>
    /// True when the off-tick load is still current. A store that moved, or a player still in the world, returns
    /// false without reading the database. <paramref name="reload"/> is true when the caller should load again
    /// off the simulation thread (the player was detached, or the store moved). A failed economy commit sets
    /// <see cref="ZoneSession.EnterRefusal"/> and leaves <paramref name="reload"/> false.
    /// </summary>
    bool TryPrepareSameSessionReenter(ZoneSession session, long characterEpoch, long petEpoch, out bool reload)
    {
        if (!session.InWorld)
        {
            reload = CharacterStoreMoved(session.ObjectId, characterEpoch, petEpoch);
            return !reload;
        }

        if (!TryGetLivePlayer(session, out var live))
        {
            string reason = $"enter refused: character {session.ObjectId} is marked in the world but has no live player";
            session.EnterRefusal = reason;
            ZoneLog.Warn(reason);
            session.InWorld = false;
            reload = false;
            return false;
        }

        if (!TryFlushPlayerPersistBarrier(session.ObjectId, session, live))
        {
            session.EnterRefusal = $"enter refused: character {session.ObjectId} economy commit failed";
            reload = false;
            return false;
        }

        if (!TryDetachPlayer(session, capturePersist: false, out _, out _))
        {
            session.EnterRefusal = $"enter refused: character {session.ObjectId} could not leave before re-enter";
            reload = false;
            return false;
        }

        ClearDeferredPersistRows(session.ObjectId);
        reload = true;
        return false;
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

    internal void StartEconomyPersist() => _economyPersist?.Start();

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