using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;

namespace Fineage.Zone.World;

/// <summary>aCis <c>Chests</c> and <c>HotSpringDisease</c> (#1734 PR4).</summary>
public sealed partial class ZoneWorld
{
    const long ChestMimicHateSkillSee = 999;

    /// <summary>
    /// aCis <c>Chests.onSkillSee</c> for catalog chest NPCs. Returns true when further open-chest handling must stop.
    /// </summary>
    internal bool TryChestsAiOnSkillOpen(ZoneEntity caster, ZoneEntity chest, int skillId, int skillLevel, long now,
        bool? forceBoxRoll = null, bool? forceKeySuccess = null)
    {
        if (!AttackableAiScripts.Chest(chest.NpcId) || !IsChestNpc(chest))
            return false;
        if (chest.ChestInteracted)
            return true;
        if (caster.Kind != ZoneEntityKind.Player)
            return false;

        chest.ChestInteracted = true;
        bool isBox = forceBoxRoll ?? (Rng(_combatRandom, chest).Next(100) < AttackableAiScripts.ChestIsBoxChancePercent);
        chest.ChestRevealedAsBox = isBox;

        if (isBox)
        {
            if (skillId == AttackableAiScripts.ChestBoxKeySkillId || skillId == AttackableAiScripts.ChestDeluxeKeySkillId)
            {
                int chance = AttackableAiScripts.ChestKeyOpenChancePercent(skillId, skillLevel, chest.Level);
                bool success = forceKeySuccess ?? (Rng(_combatRandom, caster).Next(100) < chance);
                if (success)
                {
                    chest.ChestSpecialDrop = true;
                    OpenChestKill(chest, caster);
                    return true;
                }

                DespawnNpc(chest);
                return true;
            }

            ChestSelfDestruct(chest, caster, now);
            return true;
        }

        ChestProvokeMimic(chest, caster, ChestMimicHateSkillSee);
        return true;
    }

    /// <summary>aCis <c>Chests.onAttack</c> — first melee hit on a script chest.</summary>
    bool TryChestsAiOnAttack(ZoneEntity attacker, ZoneEntity chest, int damage, long now)
    {
        if (!AttackableAiScripts.Chest(chest.NpcId) || !IsChestNpc(chest))
            return false;
        if (chest.ChestInteracted)
            return false;

        chest.ChestInteracted = true;
        bool isBox = Rng(_combatRandom, chest).Next(100) < AttackableAiScripts.ChestIsBoxChancePercent;
        chest.ChestRevealedAsBox = isBox;
        if (isBox)
        {
            ChestSelfDestruct(chest, CreditOf(attacker), now);
            return true;
        }

        var credit = CreditOf(attacker);
        long hate = damage > 0 ? (damage * 100L) / (chest.Level + 7) : 1;
        ChestProvokeMimic(chest, credit, hate);
        return false;
    }

    void ChestProvokeMimic(ZoneEntity chest, ZoneEntity attacker, long hate)
    {
        if (!chest.Running)
        {
            chest.Running = true;
            FanoutMoveType(chest);
        }

        AddHate(chest, attacker, hate: hate);
    }

    void ChestSelfDestruct(ZoneEntity chest, ZoneEntity provoker, long now)
    {
        int skillId = AttackableAiScripts.ChestSelfDestructSkillId;
        int level = Math.Min(10, (chest.Level + 5) / 10);
        if (_skillCombat.TryGet(skillId, out var combat) && combat != null && provoker is { Dead: false })
            CastNpcAttackSkill(chest, provoker, new NpcAiSkill(skillId, level), combat, now);
        else if (!_skillCombat.TryGet(skillId, out _))
            ZoneLog.Error($"[attackable-ai] Chests npcId={chest.NpcId} missing skill combat data for {skillId}");

        chest.ChestSpecialDrop = false;
        chest.CurHp = 0;
        FanoutVitals(chest, StatusFor(chest));
        var credit = CreditOf(provoker);
        RecordDamage(chest, credit, Math.Max(1, chest.MaxHp));
        if (RemoveDeadNpc(chest, killer: credit))
            GrantKillReward(credit, chest);
    }

    /// <summary>aCis <c>HotSpringDisease.onAttackAct</c> when a Hot Springs mob swings at a player.</summary>
    void TryHotSpringsOnAttackAct(ZoneEntity npc, ZoneEntity victim, long now)
    {
        if (victim.Kind != ZoneEntityKind.Player || !AttackableAiScripts.HotSprings(npc.NpcId))
            return;

        TryApplyHotSpringsDisease(npc, victim, AttackableAiScripts.HotSpringsMalariaSkillId, now);
        if (AttackableAiScripts.TryHotSpringsDisease(npc.NpcId, out int diseaseId))
            TryApplyHotSpringsDisease(npc, victim, diseaseId, now);
    }

    void TryApplyHotSpringsDisease(ZoneEntity npc, ZoneEntity victim, int skillId, long now)
    {
        if (Rng(_combatRandom, npc).Next(100) >= AttackableAiScripts.HotSpringsDiseaseChancePercent)
            return;

        int level = 1;
        foreach (var entry in victim.Abnormals.ToArray())
        {
            if (entry.Id != skillId)
                continue;
            level += entry.SkillLevel;
        }

        victim.Abnormals.RemoveAll(a => a.Id == skillId);

        level = Math.Min(10, level);
        if (_game.Skills.Find(skillId) is not { } template ||
            !template.TryLevelData(level, out var levelData))
        {
            ZoneLog.Error($"[attackable-ai] HotSprings npcId={npc.NpcId} missing skill data for disease {skillId} level {level}");
            return;
        }

        ApplyAbnormalFromSkill(template, levelData, victim, now, attacker: npc, force: true);
    }
}