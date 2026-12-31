using Fineage.Accounts;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// Invalidates every other live session on this zone for the same account (second login / lease generation bump).
    /// </summary>
    public async Task SupersedeAccountSessionAsync(
        ZoneSession incoming,
        AccountSessionFence activeFence,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        if (!activeFence.IsValid)
            throw new ArgumentException("active session fence is invalid", nameof(activeFence));

        List<(UnlinkPersistSnapshot Snapshot, LogoutSave Save)>? evicted = await OnSimulationAsync(
            incoming,
            "session-supersede",
            () =>
            {
                var list = new List<(UnlinkPersistSnapshot Snapshot, LogoutSave Save)>();
                foreach (ZoneEntity entity in _byId.Values)
                {
                    if (entity.Kind != ZoneEntityKind.Player || entity.Session == null)
                        continue;
                    ZoneSession victim = entity.Session;
                    if (!string.Equals(victim.Account, incoming.Account, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (ReferenceEquals(victim, incoming))
                        continue;
                    if (victim.SessionFence.SessionId == activeFence.SessionId
                        && victim.SessionFence.Generation == activeFence.Generation)
                        continue;
                    if (!victim.InWorld)
                        continue;
                    FlushLiveEconomyBeforeEvict(victim, entity);
                    if (!TryDetachPlayer(victim, capturePersist: true, out _, out UnlinkPersistSnapshot? snapshot)
                        || snapshot == null)
                    {
                        ZoneLog.Warn(
                            $"session supersede detach failed account={victim.Account} char={victim.ObjectId} generation={victim.SessionFence.Generation}");
                        continue;
                    }

                    list.Add((snapshot.Value, BeginLogoutSave(victim.ObjectId)));
                }

                CountOnlinePlayers();
                return list;
            },
            ct).ConfigureAwait(false);

        if (evicted is { Count: > 0 })
            await PersistEvictedAsync(evicted).ConfigureAwait(false);
    }
}