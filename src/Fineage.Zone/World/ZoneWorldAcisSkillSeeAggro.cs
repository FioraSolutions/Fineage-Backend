using Fineage.Game.Skills;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// aCis default monster AI <c>L2AttackableAIScript.onSkillSee</c> heal/buff hate
/// (<c>ref/acis-382-stable/java/L2AttackableAIScript-onSkillSee.java</c>).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Mobius/aCis <c>Creature.callSkill</c> ON_SKILL_SEE scan radius.</summary>
    const int AcisSkillSeeRadius = 1000;

    /// <summary>aCis <c>(skillAggroPoints * 150) / (attackable.getLevel() + 7)</c>.</summary>
    internal static long AcisSkillSeeAggroHate(int skillAggroPoints, int npcLevel) =>
        (long)skillAggroPoints * 150 / (Math.Max(1, npcLevel) + 7);

    /// <summary>
    /// When a player (or pet) support skill lands, mobs already attacking a skill target add hate on the caster using
    /// the pinned aCis formula and <c>skill.getAggroPoints()</c> (Fineage: positive <see cref="SkillDefinition.EffectPointAt"/>).
    /// </summary>
    internal void ApplyAcisAttackableSkillSeeAggro(
        ZoneEntity playerCaster,
        ReadOnlySpan<ZoneEntity> skillTargets,
        SkillDefinition template,
        int level,
        ZoneEntity? hateCrediteeOverride = null)
    {
        if (playerCaster.Kind != ZoneEntityKind.Player)
            return;

        int skillAggroPoints = template.EffectPointAt(level);
        if (skillAggroPoints <= 0)
            return;

        ZoneEntity hateCreditee = hateCrediteeOverride ?? playerCaster;

        int scanX = playerCaster.X;
        int scanY = playerCaster.Y;
        foreach (int id in _aoi.GetVisible(playerCaster.ObjectId))
        {
            if (!_byId.TryGetValue(id, out var npc) || npc.Kind != ZoneEntityKind.Npc || npc.Summon != null ||
                npc.CurHp <= 0 || !npc.Attackable)
                continue;
            if (!ZoneCombat.Within(scanX, scanY, npc.X, npc.Y, AcisSkillSeeRadius) ||
                !SameInstance(playerCaster.ObjectId, npc.ObjectId))
                continue;
            if (!AcisAttackableInCombat(npc))
                continue;

            foreach (var skillTarget in skillTargets)
            {
                if (skillTarget.CurHp <= 0)
                    continue;
                if (npc.AggroTargetId != skillTarget.ObjectId && npc.ObjectId != skillTarget.ObjectId)
                    continue;
                long hate = AcisSkillSeeAggroHate(skillAggroPoints, npc.Level);
                if (hate <= 0)
                    continue;
                AddHate(npc, hateCreditee, hate);
            }
        }
    }
}