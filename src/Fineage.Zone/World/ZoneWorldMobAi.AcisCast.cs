using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;

namespace Fineage.Zone.World;

/// <summary>aCis 382 <c>L2AttackableAI.thinkAttack</c> cast phase + melee flee (before physical swing).</summary>
public sealed partial class ZoneWorld
{
    /// <summary>aCis <c>addShortOrLongRangeSkill</c>: &gt;150 long, else &gt;0 short.</summary>
    const int AcisMobCastDistShortMax = 150;

    /// <summary>aCis flee check: <c>dist &lt;= 60 + combinedCollision</c>.</summary>
    const int AcisMobFleeCloseDist = 60;

    const int AcisMobFleeStep = 300;

    /// <summary>aCis CAST CHECK damage lists (short/long) before the melee gate. Returns true when a cast started.</summary>
    bool MobThinkAttackCastPhase(ZoneEntity npc, ZoneEntity target, double dist, long now)
    {
        if (npc.CastingUntilMs > now || npc.PendingHit != null)
            return false;
        if (npc.AiSkills is not { Count: > 0 })
            return false;
        if (!MobWillCastASpell(npc))
            return false;

        if (dist <= AcisMobCastDistShortMax && MobTryCastAtTarget(npc, target, dist, now, longRange: false))
            return true;
        // aCis long-range attack skills (castRange &gt; 150) still fire inside that reach when the pawn is close.
        if (MobTryCastAtTarget(npc, target, dist, now, longRange: true))
            return true;

        return false;
    }

    /// <summary>
    /// aCis <c>willCastASpell</c>: MAGE/HEALER always (unless muted); others 10% unless physically muted.
    /// Spawn/template <see cref="ZoneEntity.MinSkillChance"/> / <see cref="ZoneEntity.MaxSkillChance"/> override the
    /// 10% gate the same way <see cref="TryNpcSkillInsteadOfMelee"/> rolls NPC aiSkillChanceMin/Max.
    /// </summary>
    bool MobWillCastASpell(ZoneEntity npc)
    {
        switch (npc.NpcAiType)
        {
            case NpcAiType.Mage:
            case NpcAiType.Healer:
                return !IsSilenced(npc);
            default:
                if (IsPhysicallyMuted(npc))
                    return false;
                int min = Math.Clamp(npc.MinSkillChance, 0, 100);
                int max = Math.Clamp(Math.Max(min, npc.MaxSkillChance), 0, 100);
                if (min > 0 || max > 0)
                {
                    var rng = Rng(_combatRandom, npc);
                    int threshold = min >= max ? min : min + rng.Next(max - min + 1);
                    return rng.Next(100) < threshold;
                }
                return Rng(_combatRandom, npc).Next(100) < 10;
        }
    }

    /// <summary>
    /// Pick one random skill from the aCis short or long attack list and cast when inside <see cref="SkillCastReach"/>.
    /// </summary>
    bool MobTryCastAtTarget(ZoneEntity npc, ZoneEntity target, double dist, long now, bool longRange)
    {
        if (npc.AiSkills is not { Count: > 0 })
            return false;

        var candidates = new List<(NpcAiSkill Skill, SkillCombatData Combat)>();
        foreach (var ai in npc.AiSkills)
        {
            if (!_skillCombat.TryGet(ai.SkillId, out var combat) || combat == null)
                continue;
            int castRange = combat.CastRange;
            bool inBucket = longRange ? castRange > AcisMobCastDistShortMax : castRange is > 0 and <= AcisMobCastDistShortMax;
            if (!inBucket)
                continue;
            if (npc.SkillReuseUntilMs.TryGetValue(ai.SkillId, out long until) && until > now)
                continue;
            int level = Math.Clamp(ai.Level, 1, Math.Max(1, combat.Levels));
            int mp = combat.MpAt(level) + combat.MpInitialAt(level);
            if (npc.CurMp < mp)
                continue;
            if (!ZoneCombat.Within(npc.X, npc.Y, target.X, target.Y, SkillCastReach(castRange, npc, target)))
                continue;
            if (!CanSeeTarget(npc, target))
                continue;
            candidates.Add((new NpcAiSkill(ai.SkillId, level), combat));
        }

        if (candidates.Count == 0)
            return false;

        var pick = candidates[Rng(_combatRandom, npc).Next(candidates.Count)];
        return CastNpcAttackSkill(npc, target, pick.Skill, pick.Combat, now);
    }

    /// <summary>
    /// aCis FLEE CHECK: MAGE/HEALER always flee when too close; ARCHER falls through on <c>Rnd.get(4) &lt;= 1</c>.
    /// </summary>
    internal bool MobTryAcisMeleeFlee(ZoneEntity npc, ZoneEntity target, double dist, long now)
    {
        int combined = CollisionRadiusOf(npc) + CollisionRadiusOf(target);
        if (dist > AcisMobFleeCloseDist + combined)
            return false;

        switch (npc.NpcAiType)
        {
            case NpcAiType.Archer:
                if (Rng(_combatRandom, npc).Next(4) > 1)
                    return false;
                break;
            case NpcAiType.Mage:
            case NpcAiType.Healer:
                break;
            default:
                return false;
        }

        int posX = npc.X;
        int posY = npc.Y;
        int posZ = npc.Z + 30;

        if (target.X < posX)
            posX += AcisMobFleeStep;
        else
            posX -= AcisMobFleeStep;

        if (target.Y < posY)
            posY += AcisMobFleeStep;
        else
            posY -= AcisMobFleeStep;

        if (_geo.HasGeo(npc.X, npc.Y))
        {
            (posX, posY, posZ) = _geo.MoveCheck(npc.X, npc.Y, npc.Z, posX, posY, posZ, out bool blocked, Doors);
            if (blocked)
                return false;
        }
        else
            posZ = SanitizeDestZ(npc.X, npc.Y, npc.Z, posX, posY, posZ);

        PrepareMobChaseRun(npc, now);
        npc.Chasing = false;
        StartNpcMove(npc, posX, posY, posZ, now);
        return true;
    }
}