using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// Mobius reuse: base · (dReuse / mReuse / pReuse) · 333 / atkSpd, then Skill Mastery may snap it to 100 ms.
    /// </summary>
    internal int SkillReuseMsFor(ZoneEntity player, SkillDefinition template, int baseMs) =>
        SkillReuseMsFor(player, template.MagicType == 1, baseMs, SkillPersistRules.IsDance(template.SkillId));

    internal int SkillReuseMsFor(ZoneEntity player, bool magic, int baseMs, bool dance = false)
    {
        var ps = PlayerStats(player);
        double mul = dance ? ps.DReuse : magic ? ps.MReuse : ps.PReuse;
        int reuse = ZoneCombat.SkillReuseMs(baseMs, magic, ps.MAtkSpd, ps.PAtkSpd, mul);
        if (reuse <= 10)
            return reuse;
        var attrs = EffectiveAttributes(player);
        return ZoneCombat.RollSkillMastery(
            Rng(_combatRandom, player), ps.SkillCritical, ps.SkillCriticalProbability, attrs.StrBonus, attrs.IntBonus)
            ? 100
            : reuse;
    }

    /// <summary>
    /// Mobius <c>CreatureStat.getMpConsume</c>: <c>calcStat(*MpConsumeRate, rawMp)</c> so mul/add land on the skill cost.
    /// </summary>
    internal int SkillMpCost(ZoneEntity player, SkillDefinition? template, int rawMp)
    {
        if (rawMp <= 0)
            return 0;
        if (template == null)
            return rawMp;
        var mods = PlayerStatMods(player);
        var stat = SkillPersistRules.IsDance(template.SkillId)
            ? CombatStat.DanceMpConsumeRate
            : template.MagicType == 1
                ? CombatStat.MagicalMpConsumeRate
                : CombatStat.PhysicalMpConsumeRate;
        return Math.Max(0, (int)mods.Apply(stat, rawMp));
    }

    internal void ConsumeSkillMp(ZoneEntity player, SkillDefinition template, int rawMp) =>
        player.CurMp = Math.Max(0, player.CurMp - SkillMpCost(player, template, rawMp));

    /// <summary>
    /// Mobius <c>Creature.reduceHp(value, this, awake, dot=false, isHPConsumption=true)</c>: the flat <c>hpConsume</c>
    /// comes off the caster with the normal HP floor. <c>checkDoCastConditions</c> has already required
    /// <c>CurHp &gt; hpConsume</c>, so a paid cast lands on at least 1 HP and never kills.
    /// Body To Mind 1157, Sacrifice 69, Touch of Life 341, Zealot 420, Shade Sacrifice 4707 all pay here.
    /// </summary>
    internal bool ConsumeSkillHp(ZoneEntity player, int hpConsume)
    {
        if (hpConsume <= 0)
            return false;
        // Mobius reduceHp(..., isHPConsumption=true): a cost paid by the caster, not incoming damage —
        // no CP, no shield, no death, so it must not run through the target-damage path.
        player.CurHp = Math.Max(0, player.CurHp - hpConsume); // hp-write: skill HP cost (Mobius reduceHp isHPConsumption)
        return true;
    }

    /// <summary>
    /// The cast's MP price, paid at cast start (Mobius <c>beginCast</c> takes <c>mpInitialConsume</c> there and
    /// <c>mpConsume</c> at launch). The flat <c>hpConsume</c> is NOT paid here: Mobius takes it in
    /// <c>onMagicHitTimer</c>, in the same step that runs the skill's effect, so an aborted cast costs no HP.
    /// Body To Mind (1157), Sacrifice (69), Touch of Life (341), Zealot (420) all pay through the hit.
    /// </summary>
    /// <returns>The caster's MP bar to hand to <see cref="FanoutSkill"/>.</returns>
    internal StatusUpdateMsg? PaySkillCost(ZoneEntity player, SkillDefinition template, SkillLevelData levelData)
    {
        ConsumeSkillMp(player, template, levelData.MpConsume);
        return CasterMpStatus(player);
    }

    /// <summary>
    /// Mobius <c>onMagicHitTimer</c> → <c>_status.reduceHp(consumeHp, this, true)</c> with
    /// <c>isHPConsumption = true</c>: the caster's own skill price, paid next to the skill effect. It is not incoming
    /// damage — no CP, no shield, no death, no hurt presentation on the client (<see cref="StatusUpdateMsg.HpIsSkillCost"/>).
    /// </summary>
    /// <returns>The caster's HP/MP bars, or null when the skill has no HP price at this level.</returns>
    internal StatusUpdateMsg? PaySkillHpCost(ZoneEntity player, int hpConsume)
    {
        if (!ConsumeSkillHp(player, hpConsume))
            return null;
        StatusUpdateMsg vitals = CasterVitalsStatus(player);
        vitals.HpIsSkillCost = true;
        return vitals;
    }

    /// <summary>The caster's two bars after a cast that moved HP and MP (MP alone has <see cref="CasterMpStatus"/>).</summary>
    internal static StatusUpdateMsg CasterVitalsStatus(ZoneEntity player) => new()
    {
        ObjectId = player.ObjectId,
        AttributeIds = [InterludeStatus.CurHp, InterludeStatus.MaxHp, InterludeStatus.CurMp, InterludeStatus.MaxMp],
        Values = [player.CurHp, player.MaxHp, player.CurMp, player.MaxMp]
    };
    /// <summary>Zero the shield rate when the attacker is outside the Mobius shield cone.</summary>
    internal double ShieldRateInArc(ZoneEntity defender, ZoneEntity attacker, double rate, int shieldDefAngleBonus)
    {
        if (rate <= 1e-6)
            return 0;
        return ZoneCombat.ShieldArcCovers(
            defender.X, defender.Y, defender.Heading, attacker.X, attacker.Y, shieldDefAngleBonus)
            ? rate
            : 0;
    }

    /// <summary>
    /// Mobius reflectDam / absorbDam after a hit lands. Reflect is not itself reflected. Bows skip both.
    /// </summary>
    internal void ApplyReflectAndAbsorb(ZoneEntity attacker, ZoneEntity target, int damage)
    {
        if (damage <= 0 || attacker.ObjectId == target.ObjectId)
            return;
        bool bow = attacker.Kind == ZoneEntityKind.Player &&
                   PlayerStats(attacker).Weapon == WeaponType.Bow;

        double reflectPct = target.Kind == ZoneEntityKind.Player
            ? PlayerStats(target).ReflectDam
            : StatMods(target).Apply(CombatStat.ReflectDam, 0d);
        int reflected = ZoneCombat.ReflectedDamage(damage, reflectPct, target.MaxHp, bow);
        if (reflected > 0 && attacker.CurHp > 0)
        {
            ApplyTargetDamage(attacker, target, reflected);
            if (attacker.Kind == ZoneEntityKind.Player)
                FanoutVitals(attacker, PlayerVitalsStatus(attacker));
            else
                FanoutVitals(attacker, StatusFor(attacker));
            if (attacker.CurHp <= 0)
                KillFromReflect(attacker, target);
        }

        if (bow || attacker.Kind != ZoneEntityKind.Player || attacker.CurHp <= 0)
            return;
        var aps = PlayerStats(attacker);
        int absorb = ZoneCombat.AbsorbedDamage(damage, aps.AbsorbDam, attacker.MaxHp - attacker.CurHp, bow);
        if (absorb <= 0)
            return;
        attacker.CurHp = Math.Min(attacker.MaxHp, attacker.CurHp + absorb);
        FanoutVitals(attacker, PlayerVitalsStatus(attacker));
    }

    void KillFromReflect(ZoneEntity attacker, ZoneEntity target)
    {
        if (attacker.Kind == ZoneEntityKind.Player)
        {
            ApplyPlayerDeath(attacker, target.ObjectId);
        }
        else if (attacker.Kind == ZoneEntityKind.Npc && attacker.Summon == null)
        {
            RemoveDeadNpc(attacker, killer: target.Kind == ZoneEntityKind.Player ? target : CreditOf(target));
        }
    }

    internal int HealedAmount(ZoneEntity target, int rawHeal)
    {
        if (rawHeal <= 0)
            return 0;
        if (target.Kind != ZoneEntityKind.Player)
            return rawHeal;
        return Math.Max(0, (int)PlayerStatMods(target).Apply(CombatStat.HealEffect, rawHeal));
    }
}
