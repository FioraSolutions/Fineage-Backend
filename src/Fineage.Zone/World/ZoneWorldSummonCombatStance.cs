using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>
/// aCis Interlude C6: one 15 s combat stance timer on the owner. Summon combat refreshes that timer;
/// the servitor's visible stance and unsummon gate read it instead of a diverging summon-local clock.
/// </summary>
public sealed partial class ZoneWorld
{
    internal void RefreshSharedOwnerCombatStance(ZoneEntity owner, long now)
    {
        owner.CombatUntilUnixMs = now + ClanProtocol.CombatStanceMillis;
        NoteStance(owner, now);
        if (SummonOf(owner) is { } summon)
            NoteSummonStance(summon, now);
    }

    /// <summary>
    /// Stamp combat stance on a fighting entity: summons refresh the owner's shared timer instead of a local one.
    /// </summary>
    internal void RefreshCombatStanceActor(ZoneEntity actor, long now)
    {
        if (actor.Summon != null && OwnerOf(actor) is { } owner)
            RefreshSharedOwnerCombatStance(owner, now);
        else if (actor.Kind == ZoneEntityKind.Player)
            RefreshSharedOwnerCombatStance(actor, now);
        else
            actor.CombatUntilUnixMs = now + ClanProtocol.CombatStanceMillis;
    }

    /// <summary>True when this entity should show AutoAttackStart on spawn-in-view for observers.</summary>
    internal bool EntityShowsAttackStanceOnSpawn(ZoneEntity entity)
    {
        long now = NowUnixMs();
        return SummonEntityShowsAttackStance(entity, now) || PlayerShowsAttackStance(entity, now);
    }

    static bool PlayerShowsAttackStance(ZoneEntity entity, long now) =>
        entity.Kind == ZoneEntityKind.Player && !entity.Dead && entity.CombatUntilUnixMs > now;

    bool SummonEntityShowsAttackStance(ZoneEntity entity, long now) =>
        entity.Summon != null && !entity.Dead && entity.CurHp > 0 && SummonShowsSharedCombatStance(entity, now);

    bool SummonShowsSharedCombatStance(ZoneEntity summon, long now) =>
        OwnerOf(summon) is { } owner && !owner.Dead && owner.CombatUntilUnixMs > now;

    void NoteSummonStance(ZoneEntity summon, long now)
    {
        bool inStance = SummonShowsSharedCombatStance(summon, now);
        if (inStance == summon.StanceShown)
            return;
        summon.StanceShown = inStance;
        var watchers = NetWatchersOf(summon);
        if (watchers.Count > 0 && NetBridge != null)
            NetBridge.FanoutAttackStance(watchers, summon.ObjectId, RequireWireGeneration(summon), inStance);
    }

    void StopSummonAttackStanceDisplay(ZoneEntity summon)
    {
        if (!summon.StanceShown)
            return;
        summon.StanceShown = false;
        var watchers = NetWatchersOf(summon);
        if (watchers.Count > 0 && NetBridge != null)
            NetBridge.FanoutAttackStance(watchers, summon.ObjectId, RequireWireGeneration(summon), inStance: false);
    }

    internal void StopSummonAttackStanceForOwner(ZoneEntity owner)
    {
        if (SummonOf(owner) is { } summon)
            StopSummonAttackStanceDisplay(summon);
    }
}