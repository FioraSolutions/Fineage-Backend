using Fineage.Accounts;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// Invalidates every other live session on this zone for the same account (second login / lease generation bump).
    /// </summary>
    public Task SupersedeAccountSessionAsync(
        ZoneSession incoming,
        AccountSessionFence activeFence,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        if (!activeFence.IsValid)
            throw new ArgumentException("active session fence is invalid", nameof(activeFence));

        List<ZoneSession> victims = [];
        foreach (ZoneEntity entity in _byId.Values)
        {
            if (entity.Kind != ZoneEntityKind.Player || entity.Session == null)
                continue;
            ZoneSession session = entity.Session;
            if (!string.Equals(session.Account, incoming.Account, StringComparison.OrdinalIgnoreCase))
                continue;
            if (ReferenceEquals(session, incoming))
                continue;
            if (session.SessionFence.SessionId == activeFence.SessionId
                && session.SessionFence.Generation == activeFence.Generation)
                continue;
            victims.Add(session);
        }

        if (victims.Count == 0)
            return Task.CompletedTask;

        return OnSimulationAsync(incoming, "session-supersede", () =>
        {
            foreach (ZoneSession victim in victims)
            {
                if (!victim.InWorld)
                    continue;
                if (!TryDetachPlayer(victim, capturePersist: true, out _, out _))
                    ZoneLog.Warn(
                        $"session supersede detach failed account={victim.Account} char={victim.ObjectId} generation={victim.SessionFence.Generation}");
            }

            return 0;
        }, ct);
    }
}