using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// aCis <c>L2AttackableAI.thinkAttack</c> faction loop plus damage-path notify when an attackable is hit
/// (<c>ref/acis-382-stable/java/attackable-ai/AttackableAI-thinkAttack-faction-assist-excerpt.java</c>).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>aCis <c>L2Attackable.stopHating</c> — zero hate for one attacker without clearing the whole list.</summary>
    void StopHating(ZoneEntity npc, int targetObjectId)
    {
        if (npc.Kind != ZoneEntityKind.Npc || targetObjectId <= 0)
            return;
        npc.HateList.Remove(targetObjectId);
        if (npc.AggroTargetId == targetObjectId)
            SetAggroTarget(npc, MostHated(npc));
    }

    /// <summary>
    /// aCis faction assist: same-clan idle peers within <see cref="ZoneEntity.ClanHelpRange"/> that have LOS to the caller
    /// join the fight against <paramref name="attackTarget"/> when the caller is already hating that target (attack-by list).
    /// </summary>
    /// <param name="thinkAttackThrottle">
    /// When true, at most one broadcast per <see cref="ZoneWorldAggro.ClanCallIntervalMs"/> from <c>thinkAttack</c>;
    /// damage-path calls set this false so every hit can wake allies.
    /// </param>
    void NotifyFactionAssist(ZoneEntity caller, ZoneEntity attackTarget, long now, bool thinkAttackThrottle = false)
    {
        if (caller.Kind != ZoneEntityKind.Npc || caller.Summon != null || caller.CurHp <= 0)
            return;
        if (caller.Clans == null || caller.ClanHelpRange <= 0)
            return;
        if (attackTarget == null || attackTarget.CurHp <= 0)
            return;
        if (!caller.HateList.ContainsKey(attackTarget.ObjectId))
            return;
        if (thinkAttackThrottle)
        {
            if (now < caller.NextClanCallMs)
                return;
            caller.NextClanCallMs = now + ClanCallIntervalMs;
        }

        long callerHate = Math.Max(1, caller.HateList.GetValueOrDefault(attackTarget.ObjectId));
        bool playable = attackTarget.Kind == ZoneEntityKind.Player || attackTarget.Summon != null;

        foreach (int id in _aoi.GetVisible(caller.ObjectId))
        {
            if (!_byId.TryGetValue(id, out var other))
                continue;
            if (other.Kind != ZoneEntityKind.Npc || ReferenceEquals(other, caller) || other.CurHp <= 0 || !other.Attackable)
                continue;
            if (other.AggroTargetId > 0)
                continue;
            if (other.Clans == null || !other.Clans.Any(c => caller.Clans.Contains(c)))
                continue;
            if (other.IgnoreNpcIds?.Contains(caller.NpcId) ?? false)
                continue;
            if (!ZoneCombat.Within(caller.X, caller.Y, other.X, other.Y, caller.ClanHelpRange))
                continue;
            if (!SameInstance(caller.ObjectId, other.ObjectId))
                continue;
            if (!CanSeeTarget(caller, other))
                continue;

            long hate = playable ? 1 : callerHate;
            if (!playable && attackTarget.Kind == ZoneEntityKind.Npc && attackTarget.Attackable)
                hate = callerHate;
            else if (!playable)
                continue;

            ZoneLog.Info(
                $"[aggro] faction assist npc={other.ObjectId} ({other.Name}) for npc={caller.ObjectId} on target={attackTarget.ObjectId} hate={hate}");
            Post(new HateMessage(other.ObjectId, attackTarget.ObjectId, hate));
        }
    }

    /// <summary>aCis <c>L2Npc.isMovementDisabled</c> / template <c>canMove</c>.</summary>
    internal static bool NpcCanMove(ZoneEntity npc) =>
        npc.Kind == ZoneEntityKind.Npc && npc.CanMove && !IsImmobilized(npc);

    /// <summary>aCis <c>L2Character.isNoRndWalk</c> (raid bosses set at spawn).</summary>
    internal static bool NpcBlocksRandomWalk(ZoneEntity npc) =>
        npc.Kind == ZoneEntityKind.Npc && npc.IsNoRndWalk;
}