using Fineage.Game.Skills;
using Fineage.Protocol;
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

    /// <summary>
    /// Mobius callSkill PvP flag on the original victim before any reflect swap (aCis: caster flags against target).
    /// </summary>
    void FlagHostileSkillPvP(ZoneEntity caster, ZoneEntity originalVictim, long now)
    {
        var attacker = CreditOf(caster);
        if (attacker.Kind != ZoneEntityKind.Player)
            return;
        ZoneEntity? victimPc = originalVictim.Kind == ZoneEntityKind.Player
            ? originalVictim
            : originalVictim.Summon != null
                ? CreditOf(originalVictim)
                : null;
        if (victimPc == null || ReferenceEquals(attacker, victimPc))
            return;
        UpdatePvPStatus(attacker, victimPc, now);
    }

    /// <summary>Roll reflect using <paramref name="rngOwner"/>'s region RNG (parallel-region safe).</summary>
    ZoneCombat.AcisSkillReflect RollAcisSkillReflect(
        ZoneEntity defender, SkillDefinition skill, ZoneEntity rngOwner, Random? rng = null)
    {
        var roll = rng ?? Rng(_combatRandom, rngOwner);
        return ZoneCombat.CalcSkillReflect(roll, BuildAcisSkillReflectRequest(defender, skill));
    }

    internal ZoneCombat.AcisSkillReflect TestRollAcisSkillReflect(
        ZoneEntity defender, SkillDefinition skill, Random rng) =>
        RollAcisSkillReflect(defender, skill, defender, rng);

    internal void TestApplyAcisSkillVengeanceDamage(ZoneEntity defender, ZoneEntity caster, int damage, int skillId, long now) =>
        ApplyAcisSkillVengeanceDamage(defender, caster, damage, skillId, now);

    bool AcisHostileAffectReflectSwap(SkillDefinition template, ZoneEntity originalVictim) =>
        ZoneCombat.AcisContinuousReflectSwap(template.AcisSkillType)
        || (ZoneCombat.AcisDisablersSkillType(template.AcisSkillType)
            && ZoneCombat.AcisDisablersReflectSwap(template.AcisSkillType,
                originalVictim.Kind == ZoneEntityKind.Npc && originalVictim.Attackable));

    /// <summary>
    /// aCis <c>Continuous</c>/<c>Disablers</c>/<c>Manadam</c>: exact <c>SKILL_REFLECT_SUCCEED</c> swaps the skill victim to the caster.
    /// </summary>
    ZoneEntity ResolveContinuousReflectVictim(
        ZoneEntity caster,
        ZoneEntity originalVictim,
        SkillDefinition skill,
        Random rng,
        out ZoneCombat.AcisSkillReflect reflect)
    {
        reflect = RollAcisSkillReflect(originalVictim, skill, caster, rng);
        if (reflect == ZoneCombat.AcisSkillReflect.Succeed)
            return caster;
        return originalVictim;
    }

    /// <summary>Continuous/Disablers path with per-skill aCis filtering (BETRAY, ERASE, … do not swap).</summary>
    ZoneEntity ResolveHostileAffectVictim(
        ZoneEntity caster,
        ZoneEntity originalVictim,
        SkillDefinition skill,
        Random rng,
        out ZoneCombat.AcisSkillReflect reflect)
    {
        if (!AcisHostileAffectReflectSwap(skill, originalVictim))
        {
            reflect = ZoneCombat.AcisSkillReflect.Failed;
            return originalVictim;
        }

        return ResolveContinuousReflectVictim(caster, originalVictim, skill, rng, out reflect);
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

    (int DefenderDisplayedDamage, bool MagicRedirect, int PhysicalOrChargeVengeance) ResolveSkillReflectDamage(
        ZoneEntity caster,
        ZoneEntity defender,
        SkillDefinition template,
        int rolledDamage,
        ZoneCombat.AcisSkillReflect reflect)
    {
        if (rolledDamage <= 0 || reflect == ZoneCombat.AcisSkillReflect.Failed)
            return (rolledDamage, false, 0);

        bool magic = template.MagicType == 1;
        string skillType = (template.AcisSkillType ?? "").Trim().ToUpperInvariant();
        if (magic && ZoneCombat.SkillReflectHasVengeance(reflect))
            return (rolledDamage, true, 0);

        int vengeance = 0;
        if (!magic && ZoneCombat.SkillReflectHasVengeance(reflect))
        {
            if (skillType == "CHARGEDAM")
                vengeance = rolledDamage;
            else
            {
                var defenderNumbers = NumbersOf(defender);
                var casterNumbers = NumbersOf(caster);
                vengeance = ZoneCombat.AcisVengeanceCounterDamage(defenderNumbers.PAtk, casterNumbers.PDef);
            }
        }

        return (rolledDamage, false, vengeance);
    }

    /// <summary>
    /// Plain vengeance damage (aCis <c>reduceCurrentHp</c> on caster): no melee reflect, absorb, HP drain, or PvP flag on defender.
    /// </summary>
    void ApplyAcisSkillVengeanceDamage(
        ZoneEntity defender,
        ZoneEntity caster,
        int damage,
        int skillId,
        long now,
        byte flags = 0,
        bool chargeDamStyle = false)
    {
        if (damage <= 0 || caster.Dead || caster.CurHp <= 0)
            return;

        if (!chargeDamStyle)
            NotifyVengeanceCounter(defender, caster);

        if (caster.Summon != null && caster.Kind == ZoneEntityKind.Npc)
        {
            var summonLoss = DamageSummon(defender, caster, damage, now);
            if (damage > 0 && defender.Kind == ZoneEntityKind.Player)
                QueueAttackerDamageLine(defender, caster, summonLoss.HpLoss, flags);
            return;
        }

        if (caster.Kind == ZoneEntityKind.Player)
        {
            if (DuelBlocksHit(defender, caster))
                return;
            if (caster.FakeDeath)
                WakeUpFromFakeDeath(caster, "damage");
            var dealt = ApplyTargetDamage(caster, defender, damage);
            caster.CombatUntilUnixMs = now + ClanProtocol.CombatStanceMillis;
            FanoutVitals(caster, PlayerVitalsStatus(caster));
            FanoutPlayableHitMessages(defender, caster, dealt, flags);
            if (caster.CurHp > 0)
            {
                MaybeBreakCast(caster, damage);
                return;
            }

            ApplyPlayerDeath(caster, defender.ObjectId);
            return;
        }

        if (caster.Kind == ZoneEntityKind.Npc)
        {
            var npcLoss = ApplyTargetDamage(caster, defender, damage);
            int loss = Math.Max(0, npcLoss.Split.TotalLoss);
            if (loss > 0)
            {
                RecordDamage(caster, defender, loss);
                AddHate(caster, defender, hate: DamageHate(loss, caster.Level));
                ApplyQuestAttack(defender, caster);
            }
            FanoutVitals(caster, StatusFor(caster));
            if (caster.CurHp <= 0)
                RemoveDeadNpc(caster, killer: defender.Kind == ZoneEntityKind.Player ? defender : CreditOf(defender));
            return;
        }
    }

    /// <summary>aCis magic vengeance: full rolled damage on caster, defender shows 0 on the hit row.</summary>
    void ApplyAcisMagicVengeanceRedirect(
        ZoneEntity defender, ZoneEntity caster, int damage, long now, byte flags = 0)
    {
        if (damage <= 0 || caster.Dead || caster.CurHp <= 0)
            return;
        ApplyAcisSkillVengeanceDamage(defender, caster, damage, skillId: 0, now, flags, chargeDamStyle: true);
    }

    bool TryApplyReflectedDamageSkillAbnormal(
        ZoneEntity caster,
        ZoneEntity defender,
        SkillDefinition template,
        int level,
        long now,
        ZoneCombat.AcisSkillReflect reflect)
    {
        if (caster.Dead || caster.CurHp <= 0)
            return false;
        if (!ZoneCombat.SkillReflectSucceedApplies(reflect, template.AcisSkillType, damageSkillPath: true))
            return false;
        if (!template.TryLevelData(level, out var levelData))
            return false;

        if (!ApplyReflectedDamageSkillEffects(template, levelData, caster, now, defender))
            return false;
        NotifyReflectedSkillEffect(caster, template);
        return true;
    }

    /// <summary>aCis <c>Pdam</c>/<c>Mdam</c>/<c>Blow</c> reflected effects: <c>getEffects(target, caster)</c> without defender's damage shield.</summary>
    bool ApplyReflectedDamageSkillEffects(
        SkillDefinition template,
        SkillLevelData levelData,
        ZoneEntity caster,
        long now,
        ZoneEntity defender)
    {
        if (!template.IsDebuff)
            return ApplyAbnormalFromSkill(template, levelData, caster, now, attacker: defender, force: true);
        return ApplyAbnormalFromSkill(template, levelData, caster, now, attacker: defender,
            acisReflectedDamageEffects: true);
    }

    void TryApplyNpcDamageSkillDebuffAfterHit(ZoneEntity hitter, ZoneEntity target, SkillDamageMessage hit)
    {
        if (hit.SkillId <= 0 || hitter.Summon == null)
            return;
        if (_game.Skills.Find(hit.SkillId) is not { IsDebuffSkill: true } debuffTemplate ||
            !debuffTemplate.TryLevelData(hit.Level, out var debuffLevel))
            return;

        int prevSpirit = hitter.EffectSpiritshotCharge;
        if (hit.SpiritshotAtEffect > 0)
            hitter.EffectSpiritshotCharge = hit.SpiritshotAtEffect;
        try
        {
            if (ZoneCombat.SkillReflectSucceedApplies(hit.Reflect, debuffTemplate.AcisSkillType, damageSkillPath: true))
            {
                if (hitter.Dead || hitter.CurHp <= 0)
                    return;
                TryApplyReflectedDamageSkillAbnormal(hitter, target, debuffTemplate, hit.Level, hit.NowUnixMs, hit.Reflect);
            }
            else
                ApplyAbnormalFromSkill(debuffTemplate, debuffLevel, target, hit.NowUnixMs, attacker: hitter,
                    shieldDefenseOverride: hit.ShieldDefense);
        }
        finally
        {
            if (hitter.Status != null)
                hitter.EffectSpiritshotCharge = 0;
            else
                hitter.EffectSpiritshotCharge = prevSpirit;
        }
    }
}