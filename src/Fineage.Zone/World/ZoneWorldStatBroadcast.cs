using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>
/// #1230: the ONE path from "a recalculated stat changed" to "watchers are told" — the port of Mobius
/// <c>Creature.broadcastModifiedStats(List&lt;Stat&gt;)</c> (Creature.java:3780-3830 in the current tree;
/// entries at :3595 addStatFuncs-like, :3687 removeStatFuncs-like, :3776 removeStatsOwner-like).
/// Every source that can change a peer-visible speed goes through <see cref="MarkStatsDirty"/>:
/// buff/debuff add &amp; expiry &amp; toggle end (<c>FanoutAbnormal</c>), gear publish (<c>PublishGear</c>),
/// level/class/weight refreshes (<c>RefreshPlayerMaxima</c> callers). There is no second sender.
/// <para>
/// Wire (Mobius semantics, Fineage frames): POWER_ATTACK_SPEED → <c>StatusUpdate ATK_SPD</c> (0x12),
/// MAGIC_ATTACK_SPEED → <c>StatusUpdate CAST_SPD</c> (0x18), sent to the knownlist watchers only — the owner
/// already gets the full sheet via <c>SelfUserInfo</c>; the pawn is never rebuilt for a speed change.
/// MOVE_SPEED keeps its own full-info path (<c>FanoutNetMoveType</c> / CharInfo), exactly like Mobius'
/// <c>broadcastFull</c> branch.
/// </para>
/// <para>
/// Batching (review fix #1287): Mobius has no delay — one func list per call becomes one packet immediately.
/// Fineage sources fire one call per buff, so dirty marks accumulate only within the current world step and
/// <see cref="FlushStatBroadcasts"/> runs at the END of that same step (the <c>stat-broadcast</c> stage right
/// after <c>abnormals</c>): five buffs in one tick → one <c>StatusUpdate</c>; a buff in the next tick → another.
/// No time window, no watcher threads. The flush sends the CURRENT speeds, so a change-and-revert inside one
/// step is silent.
/// </para>
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Interlude StatusUpdate attribute for PAtkSpd — Mobius <c>StatusUpdate.ATK_SPD</c> (StatusUpdate.java:43).</summary>
    internal const int StatusAtkSpd = 0x12;
    /// <summary>Interlude StatusUpdate attribute for MAtkSpd — Mobius <c>StatusUpdate.CAST_SPD</c> (StatusUpdate.java:49).</summary>
    internal const int StatusCastSpd = 0x18;

    readonly HashSet<int> _statDirty = [];
    readonly List<int> _statDirtyScratch = [];

    /// <summary>The MAtkSpd every remote spawn frame carries for <paramref name="player"/>, remembered as what peers now hold.</summary>
    internal int PeerVisibleMAtkSpd(ZoneEntity player)
    {
        int mAtkSpd = PlayerStats(player).MAtkSpd;
        player.PeerMAtkSpd = mAtkSpd;
        return mAtkSpd;
    }

    /// <summary>Mark a player's peer-visible stats changed; flushed at the end of the current world step.</summary>
    void MarkStatsDirty(ZoneEntity player)
    {
        if (player.Kind != ZoneEntityKind.Player)
            return;
        _statDirty.Add(player.ObjectId);
    }

    /// <summary>
    /// End-of-step drain (stage <c>stat-broadcast</c>, right after <c>abnormals</c>): every player marked dirty
    /// during this step gets ONE <see cref="BroadcastModifiedStats"/>. Marks made during the flush itself wait
    /// for the next step's stage.
    /// </summary>
    internal void FlushStatBroadcasts()
    {
        if (_statDirty.Count == 0)
            return;
        _statDirtyScratch.Clear();
        _statDirtyScratch.AddRange(_statDirty);
        _statDirty.Clear();
        foreach (int id in _statDirtyScratch)
        {
            if (_byId.TryGetValue(id, out var entity))
                BroadcastModifiedStats(entity);
        }
    }

    /// <summary>
    /// Port of Mobius <c>broadcastModifiedStats</c> (Creature.java:3780-3830) for the speed pair: if the live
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
