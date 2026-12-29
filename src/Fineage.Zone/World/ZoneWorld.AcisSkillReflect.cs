using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>SystemMessageId.YOU_FEEL_S1_EFFECT</c>.</summary>
    public const int SysMsgYouFeelSkillEffect = 110;

    /// <summary>Mobius <c>COUNTERED_S1_ATTACK</c>.</summary>
    public const int SysMsgCounteredAttack = 1997;

    /// <summary>Mobius <c>S1_PERFORMING_COUNTERATTACK</c>.</summary>
    public const int SysMsgPerformingCounterattack = 1998;

    ZoneCombat.AcisSkillReflect RollAcisSkillReflect(ZoneEntity defender, SkillDefinition skill, Random? rng = null)
    {
        var roll = rng ?? Rng(_combatRandom, defender);
        return ZoneCombat.CalcSkillReflect(roll, BuildAcisSkillReflectRequest(defender, skill));
    }

    internal ZoneCombat.AcisSkillReflect TestRollAcisSkillReflect(ZoneEntity defender, SkillDefinition skill, Random rng) =>
        RollAcisSkillReflect(defender, skill, rng);

    /// <summary>
    /// aCis <c>Continuous</c>/<c>Disablers</c>/<c>Manadam</c>: exact <c>SKILL_REFLECT_SUCCEED</c> swaps the skill victim to the caster.
    /// </summary>
    ZoneEntity ResolveContinuousReflectVictim(
        ZoneEntity caster, ZoneEntity originalVictim, SkillDefinition skill, Random rng, out ZoneCombat.AcisSkillReflect reflect)
    {
        reflect = RollAcisSkillReflect(originalVictim, skill, rng);
        if (reflect == ZoneCombat.AcisSkillReflect.Succeed)
            return caster;
        return originalVictim;
    }

    void NotifyReflectedSkillEffect(ZoneEntity recipient, SkillDefinition skill)
    {
        if (recipient.Session == null)
            return;
        ShotNotice(recipient.Session, SysMsgYouFeelSkillEffect, $"You feel the effect of {skill.Name}.");
    }

    void NotifyVengeanceCounter(ZoneEntity defender, ZoneEntity attacker)
    {
        if (defender.Session != null)
            ShotNotice(defender.Session, SysMsgCounteredAttack, $"You countered {attacker.Name}'s attack.");
        if (attacker.Session != null)
            ShotNotice(attacker.Session, SysMsgPerformingCounterattack, $"{defender.Name} is performing a counterattack.");
    }

    (int ReportedDamage, bool MagicRedirect, int PhysicalVengeance) ResolveSkillReflectDamage(
        ZoneEntity caster,
        ZoneEntity defender,
        SkillDefinition template,
        int rolledDamage,
        ZoneCombat.AcisSkillReflect reflect)
    {
        if (rolledDamage <= 0 || reflect == ZoneCombat.AcisSkillReflect.Failed)
            return (rolledDamage, false, 0);

        bool magic = template.MagicType == 1;
        if (magic && ZoneCombat.SkillReflectHasVengeance(reflect))
            return (rolledDamage, true, 0);

        int vengeance = 0;
        if (!magic && ZoneCombat.SkillReflectHasVengeance(reflect))
        {
            var defenderNumbers = NumbersOf(defender);
            var casterNumbers = NumbersOf(caster);
            vengeance = ZoneCombat.AcisVengeanceCounterDamage(defenderNumbers.PAtk, casterNumbers.PDef);
        }

        return (rolledDamage, false, vengeance);
    }

    void ApplyPhysicalVengeanceDamage(
        ZoneEntity defender, ZoneEntity caster, int damage, int skillId, long now)
    {
        if (damage <= 0 || caster.Dead || caster.CurHp <= 0)
            return;
        NotifyVengeanceCounter(defender, caster);
        if (caster.Kind == ZoneEntityKind.Player)
        {
            var loss = ApplySkillDamageToPlayer(defender, caster, damage, now);
            _ = loss;
            return;
        }

        if (caster.Kind == ZoneEntityKind.Npc)
        {
            var npcLoss = ApplyTargetDamage(caster, defender, damage);
            FanoutVitals(caster, StatusFor(caster));
            if (skillId > 0 && npcLoss.Split.HpLoss > 0)
                ApplyHpDrainAfterDamage(defender, caster, npcLoss.Split.HpLoss, skillId);
            if (caster.CurHp <= 0 && caster.Summon == null)
                RemoveDeadNpc(caster, killer: defender.Kind == ZoneEntityKind.Player ? defender : CreditOf(defender));
        }
    }

    ZoneEntity ResolveDamageSkillAbnormalVictim(
        ZoneEntity caster,
        ZoneEntity defender,
        SkillDefinition template,
        ZoneCombat.AcisSkillReflect reflect)
    {
        if (!ZoneCombat.SkillReflectSucceedApplies(reflect, template.AcisSkillType, damageSkillPath: true))
            return defender;
        NotifyReflectedSkillEffect(caster, template);
        ClearSkillAbnormalStack(caster, template.SkillId);
        return caster;
    }

    void ClearSkillAbnormalStack(ZoneEntity entity, int skillId)
    {
        int removed = entity.Abnormals.RemoveAll(a => a.Id == skillId);
        if (removed > 0)
        {
            if (entity.Abnormals.Count == 0)
                _byId.Leave(entity, ActiveSets.WithAbnormals);
            FanoutAbnormal(entity);
        }
    }
}