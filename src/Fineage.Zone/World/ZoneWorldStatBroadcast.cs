using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>
/// #1230: the ONE path from "a recalculated stat changed" to "watchers are told" — the port of Mobius
/// <c>Creature.broadcastModifiedStats(List&lt;Stat&gt;)</c> (Creature.java:3660-3755). Every source that can change a
/// peer-visible speed goes through <see cref="MarkStatsDirty"/>: buff/debuff add &amp; expiry &amp; toggle end
/// (<c>FanoutAbnormal</c>), gear publish (<c>PublishGear</c>), level/class/weight refreshes
/// (<c>RefreshPlayerMaxima</c> callers). There is no second sender.
/// <para>
/// Wire (Mobius semantics, Fineage frames): POWER_ATTACK_SPEED → <c>StatusUpdate ATK_SPD</c> (0x12),
/// MAGIC_ATTACK_SPEED → <c>StatusUpdate CAST_SPD</c> (0x18), sent to the knownlist watchers only — the owner
/// already gets the full sheet via <c>SelfUserInfo</c>; the pawn is never rebuilt for a speed change.
/// MOVE_SPEED keeps its own full-info path (<c>FanoutNetMoveType</c> / CharInfo), exactly like Mobius'
/// <c>broadcastFull</c> branch.
/// </para>
/// <para>
/// Coalescing: Mobius batches one call's whole func list into one packet (addStatFuncs :3482-3491,
/// removeStatFuncs :3570-3583, removeStatsOwner :3621-3665). Fineage sources fire one call per buff, so dirty
/// marks accumulate and flush once the 100 ms window closes, drained by the world abnormal stage tick —
/// no watcher threads. The flush sends the CURRENT speeds, so a change-and-revert inside the window is silent.
/// </para>
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Broadcast coalescing window in world-clock ms (#1230).</summary>
    internal const long StatBroadcastWindowMs = 100;

    /// <summary>Interlude StatusUpdate attribute for PAtkSpd — Mobius <c>StatusUpdate.ATK_SPD</c> (StatusUpdate.java:43).</summary>
    internal const int StatusAtkSpd = 0x12;
    /// <summary>Interlude StatusUpdate attribute for MAtkSpd — Mobius <c>StatusUpdate.CAST_SPD</c> (StatusUpdate.java:49).</summary>
    internal const int StatusCastSpd = 0x18;

    readonly Dictionary<int, long> _statDirtySince = [];
    readonly List<int> _statDirtyScratch = [];

    /// <summary>The MAtkSpd every remote spawn frame carries for <paramref name="player"/>, remembered as what peers now hold.</summary>
    internal int PeerVisibleMAtkSpd(ZoneEntity player)
    {
        int mAtkSpd = PlayerStats(player).MAtkSpd;
        player.PeerMAtkSpd = mAtkSpd;
        return mAtkSpd;
    }

    /// <summary>Mark a player's peer-visible stats changed; the broadcast flushes when the window closes.</summary>
    void MarkStatsDirty(ZoneEntity player)
    {
        if (player.Kind != ZoneEntityKind.Player)
            return;
        _statDirtySince.TryAdd(player.ObjectId, NowUnixMs());
    }

    /// <summary>
    /// World-tick drain (abnormal stage): flush every dirty player whose window has closed. Called once per
    /// stage run; <see cref="BroadcastModifiedStats"/> itself is the single send path.
    /// </summary>
    internal void FlushStatBroadcasts()
    {
        if (_statDirtySince.Count == 0)
            return;
        long now = NowUnixMs();
        _statDirtyScratch.Clear();
        foreach (var (id, since) in _statDirtySince)
        {
            if (now - since >= StatBroadcastWindowMs)
                _statDirtyScratch.Add(id);
        }

        foreach (int id in _statDirtyScratch)
        {
            _statDirtySince.Remove(id);
            if (_byId.TryGetValue(id, out var entity))
                BroadcastModifiedStats(entity);
        }
    }

    /// <summary>
    /// Port of Mobius <c>broadcastModifiedStats</c> (Creature.java:3660-3755) for the speed pair: if the live
    /// PAtkSpd/MAtkSpd differ from what watchers were last told, send ONE <c>StatusUpdate</c> with the changed
    /// attributes to the knownlist. Nothing changed → nothing sent (a PDef buff is silent).
    /// </summary>
    void BroadcastModifiedStats(ZoneEntity player)
    {
        if (player.Kind != ZoneEntityKind.Player || NetBridge == null)
            return;
        var stats = PlayerStats(player);
        int[]? attrs = null;
        int[]? values = null;
        if (stats.PAtkSpd != player.PeerPAtkSpd)
        {
            (attrs, values) = AppendAttr(attrs, values, StatusAtkSpd, stats.PAtkSpd);
            player.PeerPAtkSpd = stats.PAtkSpd;
        }

        if (stats.MAtkSpd != player.PeerMAtkSpd)
        {
            (attrs, values) = AppendAttr(attrs, values, StatusCastSpd, stats.MAtkSpd);
            player.PeerMAtkSpd = stats.MAtkSpd;
        }

        if (attrs == null)
            return;
        var watchers = NetWatchersOf(player);
        if (watchers.Count == 0)
            return;
        NetBridge.FanoutStatusUpdate(watchers,
            new StatusUpdateMsg { ObjectId = player.ObjectId, AttributeIds = attrs, Values = values! });
    }

    static (int[], int[]) AppendAttr(int[]? attrs, int[]? values, int attr, int value)
    {
        if (attrs == null)
            return ([attr], [value]);
        return ([.. attrs, attr], [.. values!, value]);
    }
}
