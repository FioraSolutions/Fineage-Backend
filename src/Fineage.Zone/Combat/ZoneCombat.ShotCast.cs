using Fineage.Game.Skills;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>aCis Interlude 382 spirit-shot / cast-time rules (issue #1512).</summary>
    public static class ShotCastRules
    {
        /// <summary>
        /// aCis <c>L2Skill.useSpiritShot</c> (<c>return isMagic()</c>) discharged at effect time
        /// (<c>Creature.onMagicHitTimer</c>). Every magic skill spends except potions, toggles, and static-reuse skills.
        /// </summary>
        public static bool ConsumesSpiritshotOnEffect(SkillDefinition template)
        {
            if (template.MagicType != 1)
                return false;
            if (IsToggleOperateType(template))
                return false;
            return true;
        }

        /// <summary>
        /// aCis <c>Heal._static</c>: item/potion/herb (<c>magicType</c> 2) and NPC static heals (0) skip M.Atk / spirit scaling.
        /// Cast heals (<c>magicType</c> 1) always apply the sqrt(mAtk) term (shot or not).
        /// </summary>
        public static bool IsHealStatic(SkillDefinition template) => template.MagicType is 0 or 2;

        static bool IsToggleOperateType(SkillDefinition template) =>
            string.Equals(template.OperateType, "T", StringComparison.OrdinalIgnoreCase);

        /// <summary>FUSION / SIGNET_CASTTIME: no atk-spd scaling or shot cast-speed (aCis <c>effectWhileCasting</c>).</summary>
        public static bool EffectWhileCasting(SkillDefinition template, IReadOnlySet<int>? signetSkillIds) =>
            signetSkillIds != null && signetSkillIds.Contains(template.SkillId);

        public static bool SpiritshotCastSpeedAtStart(int spiritshotCharge) => spiritshotCharge > 0;

        /// <summary>
        /// aCis effect handlers call <c>setChargedShot(SPIRITSHOT, skill.isStaticReuse())</c> (pinned Mdam / L2SkillDrain):
        /// static-reuse skills keep the charge instead of discharging and running <c>rechargeShots</c>.
        /// </summary>
        public static bool RetainsSpiritshotChargeAfterEffect(SkillDefinition template) => template.StaticReuse;
    }

    /// <summary>
    /// aCis <c>Creature.beginCast</c>: scale hit and cool separately with <c>calcAtkSpd</c>, optional ×0.70 for charged
    /// spirit shot on magic, optional static hit time reset, 500 ms hit floor when base hit ≥ 500. Reuse is unchanged
    /// (caller uses <see cref="SkillReuseMs"/>).
    /// </summary>
    public static SkillCastTimes AcisPlayerSkillCastTimes(
        int hitBaseMs,
        int coolBaseMs,
        bool magic,
        int mAtkSpd,
        int pAtkSpd,
        bool spiritshotChargedAtCastStart,
        bool staticHitTime,
        bool effectWhileCasting) =>
        AcisBeginCastTimes(
            hitBaseMs, coolBaseMs, magic, mAtkSpd, pAtkSpd,
            spiritshotChargedAtCastStart, staticHitTime, effectWhileCasting);

    /// <summary>
    /// aCis Interlude <c>Creature.beginCast</c> timing shared by players, NPCs, and summons (Refs #1593).
    /// </summary>
    public static SkillCastTimes AcisBeginCastTimes(
        int hitBaseMs,
        int coolBaseMs,
        bool magic,
        int mAtkSpd,
        int pAtkSpd,
        bool spiritshotChargedAtCastStart,
        bool staticHitTime,
        bool effectWhileCasting)
    {
        if (effectWhileCasting || staticHitTime)
            return UnscaledSkillCast(hitBaseMs, coolBaseMs);

        int hit = SkillTimeMs(hitBaseMs, magic, mAtkSpd, pAtkSpd);
        int cool = coolBaseMs > 0 ? SkillTimeMs(coolBaseMs, magic, mAtkSpd, pAtkSpd) : 0;

        if (magic && spiritshotChargedAtCastStart)
        {
            hit = (int)(hit * 0.70);
            if (cool > 0)
                cool = (int)(cool * 0.70);
        }

        if (hitBaseMs >= 500 && hit < 500)
            hit = 500;

        int cast = hit + Math.Max(0, cool);
        return new SkillCastTimes(hit, Math.Max(hit, cast));
    }

    /// <summary>
    /// aCis <c>beginCast</c> for a loaded skill template: magicType 2 is catalog-only; otherwise Cspd/Pspd scaling.
    /// </summary>
    public static SkillCastTimes AcisSkillCastTimesFromTemplate(
        SkillDefinition template,
        int level,
        int mAtkSpd,
        int pAtkSpd,
        bool spiritshotChargedAtCastStart,
        bool effectWhileCasting)
    {
        if (template.MagicType == 2)
            return UnscaledSkillCast(template.HitTimeMsAt(level), template.CoolTimeMsAt(level));
        bool magic = template.MagicType == 1;
        return AcisBeginCastTimes(
            template.HitTimeMsAt(level),
            template.CoolTimeMsAt(level),
            magic,
            mAtkSpd,
            pAtkSpd,
            spiritshotChargedAtCastStart,
            template.StaticHitTime,
            effectWhileCasting);
    }

    /// <summary>Interlude mystic class roots (Mobius / aCis <c>isMageClass</c>).</summary>
    public static bool IsMageClass(int classId) => classId >= 0 && MageClassIds.Contains(classId);

    static readonly HashSet<int> MageClassIds =
    [
        10, 11, 12, 13, 14, 15, 16, 17, 25, 26, 27, 28, 29, 30, 38, 39, 40, 41, 42, 43, 49, 50, 51, 52,
        94, 95, 96, 97, 98, 103, 104, 105, 110, 111, 112, 115, 116
    ];

    /// <summary>
    /// aCis <c>Heal.java</c> power before target <c>HEAL_EFFECTIVNESS</c> (Fineage <see cref="CombatStat.HealEffect"/>).
    /// <paramref name="spiritCharge"/> is 0 when no shot; 1 = SPS, 2 = BSS (captured at effect time).
    /// </summary>
    public static double AcisHealPowerBeforeTargetEffectiveness(
        double powerWithProficiency,
        bool healStatic,
        int spiritCharge,
        bool casterIsMageClass,
        bool casterIsSummon,
        bool casterIsNpc,
        double mAtk,
        int mpLaunchConsume)
    {
        if (healStatic)
            return powerWithProficiency;

        double staticShotBonus = 0;
        double mAtkMul = 1;

        if (spiritCharge > 0 && (casterIsMageClass || casterIsSummon))
        {
            staticShotBonus = mpLaunchConsume;
            if (spiritCharge == 2)
            {
                mAtkMul = 4;
                staticShotBonus *= 2.4;
            }
            else
                mAtkMul = 2;
        }
        else if (spiritCharge > 0 && casterIsNpc)
        {
            staticShotBonus = 2.4 * mpLaunchConsume;
            mAtkMul = 4;
        }
        else if (spiritCharge > 0)
        {
            if (spiritCharge == 2)
                mAtkMul *= 4;
            else
                mAtkMul += 1;
        }

        return powerWithProficiency + staticShotBonus + Math.Sqrt(Math.Max(0, mAtkMul * Math.Max(0, mAtk)));
    }

    /// <summary>aCis debuff land <c>getMatkModifier</c>: BSS multiplies mAtk inside sqrt only; SPS does not.</summary>
    public static double DebuffMagicAtkLandMod(double mAtk, double mDef, bool bssOnlyCharge2, int spiritChargeAtEffect)
    {
        double val = mAtk;
        if (bssOnlyCharge2 && spiritChargeAtEffect == 2)
            val = mAtk * 4.0;
        return Math.Sqrt(Math.Max(0, val)) / Math.Max(1d, mDef) * 11d;
    }
}