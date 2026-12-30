namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    readonly Dictionary<int, int> _economyCommitFailuresByCharacter = [];

    /// <summary>
    /// A batch whose captured fences were rejected inside <see cref="IAccountStore.CommitEconomy"/>: nothing durable landed.
    /// Superseded sessions are ended; other characters in the batch are restored dirty for a later commit.
    /// </summary>
    internal void AbandonSupersededEconomyBatch(
        EconomyPersistBatch batch,
        IReadOnlyList<int> supersededCharacterIds,
        IReadOnlyList<ZoneCommandIngress.Applied>? heldReplies)
    {
        var superseded = supersededCharacterIds.ToHashSet();
        foreach (int id in superseded)
        {
            int fails = _economyCommitFailuresByCharacter.GetValueOrDefault(id) + 1;
            _economyCommitFailuresByCharacter[id] = fails;
            ZoneLog.Warn(
                $"economy commit fence superseded character={id} consecutive={fails}; ending superseded session without restoring its bag");
            if (fails >= 3)
                ZoneLog.Error(
                    $"ALARM economy fence superseded character={id} {fails} times without durable commit; investigate handoff/relog churn");
        }

        foreach (var (objectId, session, inventory) in batch.Inventories)
        {
            if (!superseded.Contains(objectId))
                continue;
            inventory.DiscardChanges();
            if (session.InWorld && _byId.TryGetValue(objectId, out var live) && ReferenceEquals(live.Session, session))
            {
                TryDetachPlayer(session, capturePersist: false, out _, out _);
            }

            session.ClearSessionFenceForEvictFlush();
        }

        RestoreDirtyEconomyExcept(batch, superseded);
        using (_economyLock.Enter())
            EndInFlightLocked(batch);

        if (heldReplies is { Count: > 0 })
        {
            var uncommitted = superseded;
            ZoneCommandIngress.AnswerAfterFlush(
                heldReplies, committed: false, uncommitted, EconomyPersistService.EconomyCommitFailed);
        }
    }

    /// <summary>Caller holds no economy lock; re-dirties every container in <paramref name="batch"/> except superseded ids.</summary>
    void RestoreDirtyEconomyExcept(EconomyPersistBatch batch, HashSet<int> except)
    {
        using (_economyLock.Enter())
        {
            foreach (var (objectId, session, inventory) in batch.Inventories)
            {
                if (except.Contains(objectId))
                    continue;
                _dirtyInventories.TryAdd(objectId, (session, inventory));
            }

            foreach (var (objectId, player) in batch.Warehouses)
            {
                if (except.Contains(objectId))
                    continue;
                _dirtyWarehouses.TryAdd(objectId, player);
            }

            foreach (var (objectId, player) in batch.Freight)
            {
                if (except.Contains(objectId))
                    continue;
                _dirtyFreight.TryAdd(objectId, player);
            }

            foreach (var extra in batch.OfflineBags)
            {
                if (except.Contains(extra.CharacterId))
                    continue;
                _dirtyOfflineBags.InsertRange(0, [extra]);
            }

            if (batch.WorldState.Count > 0)
                _worldState.Restore(batch.WorldState);
        }
    }
}