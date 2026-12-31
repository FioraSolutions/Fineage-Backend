using System.Collections.Concurrent;
using Fineage.Accounts;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    readonly Dictionary<int, int> _economyCommitFailuresByCharacter = [];

    /// <summary>
    /// Characters whose session left while economy was still in flight; worker commits those bags offline after handoff
    /// even when the logout-save registry has ended (#1581 reconnect-storm).
    /// </summary>
    readonly ConcurrentDictionary<int, byte> _evictedEconomyHandoff = new();

    internal bool EconomyEvictedHandoffCharacter(int characterId) => _evictedEconomyHandoff.ContainsKey(characterId);

    internal void RegisterEvictedEconomyHandoff(int characterId) => _evictedEconomyHandoff.TryAdd(characterId, 0);

    internal void ClearEvictedEconomyHandoff(int characterId) => _evictedEconomyHandoff.TryRemove(characterId, out _);

    /// <summary>
    /// A batch whose captured fences were rejected: nothing durable landed. Superseded sessions are ended; multi-party
    /// batches are fully restored so one side of a transfer never commits alone (#1581).
    /// </summary>
    internal void AbandonSupersededEconomyBatch(
        EconomyPersistBatch batch,
        IReadOnlyList<int> supersededCharacterIds,
        IReadOnlyList<ZoneCommandIngress.Applied>? heldReplies)
    {
        var superseded = supersededCharacterIds.ToHashSet();
        var batchCharacterIds = EconomyPersistService.CharacterIdsOfBatch(batch);
        bool multiParty = batchCharacterIds.Count > 1;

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

        if (multiParty)
        {
            DisconnectSupersededSessions(batch, superseded, discardInventoryChanges: false);
            RestoreDirtyEconomyInternal(batch);
        }
        else
        {
            DisconnectSupersededSessions(batch, superseded, discardInventoryChanges: true);
        }

        using (_economyLock.Enter())
            EndInFlightLocked(batch);

        if (heldReplies is { Count: > 0 })
        {
            var supersededReplies = new List<ZoneCommandIngress.Applied>();
            var otherReplies = new List<ZoneCommandIngress.Applied>();
            foreach (var row in heldReplies)
            {
                if (superseded.Contains(row.Submission.Session.ObjectId))
                    supersededReplies.Add(row);
                else
                    otherReplies.Add(row);
            }

            if (supersededReplies.Count > 0)
                ZoneCommandIngress.AnswerAfterFenceSuperseded(supersededReplies, superseded);
            if (otherReplies.Count > 0)
            {
                var uncommitted = batchCharacterIds.ToHashSet();
                ZoneCommandIngress.AnswerAfterFlush(
                    otherReplies, committed: false, uncommitted, EconomyPersistService.EconomyCommitFailed);
            }
        }
    }

    void DisconnectSupersededSessions(
        EconomyPersistBatch batch,
        HashSet<int> superseded,
        bool discardInventoryChanges)
    {
        foreach (var (objectId, session, inventory) in batch.Inventories)
        {
            if (!superseded.Contains(objectId))
                continue;
            if (discardInventoryChanges)
                inventory.DiscardChanges();
            EndSupersededLiveSession(session, objectId);
        }

        foreach (var (objectId, player) in batch.Warehouses)
        {
            if (!superseded.Contains(objectId) || player.Session == null)
                continue;
            EndSupersededLiveSession(player.Session, objectId);
        }

        foreach (var (objectId, player) in batch.Freight)
        {
            if (!superseded.Contains(objectId) || player.Session == null)
                continue;
            EndSupersededLiveSession(player.Session, objectId);
        }
    }

    void EndSupersededLiveSession(ZoneSession session, int objectId)
    {
        if (session.InWorld && _byId.TryGetValue(objectId, out var live) && ReferenceEquals(live.Session, session))
            TryDetachPlayer(session, capturePersist: false, out _, out _);
        session.ClearSessionFenceForEvictFlush();
    }

    void FlushLiveEconomyBeforeEvict(ZoneSession session, ZoneEntity entity)
    {
        if (session.ObjectId <= 0 || !session.InWorld)
            return;
        if (!TryFlushPlayerPersistBarrier(session.ObjectId, session, entity))
        {
            ZoneLog.Warn(
                $"evict economy flush incomplete character={session.ObjectId} account={session.Account}");
        }
    }
}