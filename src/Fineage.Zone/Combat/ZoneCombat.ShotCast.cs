using Fineage.Game.Skills;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>aCis Interlude 382 spirit-shot / cast-time rules (issue #1512).</summary>
    public static class ShotCastRules
    {
        /// <summary>
        /// aCis <c>L2Skill.useSpiritShot</c> at effect time: magic damage, magic debuffs/DoTs, and flat <c>Heal</c> only
        /// (not HealPercent, buffs, teleports, resurrects, mana heals, cancel/cleanse, toggles, or potions).
        /// </summary>
        public static bool ConsumesSpiritshotOnEffect(
            SkillDefinition template,
            SkillCombatCatalog combat,
            SkillEffectCatalog effects)
        {
            if (template.MagicType != 1)
                return false;
            if (IsToggleOperateType(template))
                return false;
            if (IsHealStatic(template.SkillId))
                return false;
            if (template.StaticReuse)
                return false;
            if (IsPotionLike(template))
                return false;
            if (effects.HasResurrection(template.SkillId))
                return false;
            if (effects.TryEscape(template.SkillId, out _))
                return false;
            if (template.IsBuffSkill)
                return false;
            if (combat.TryGet(template.SkillId, out var row) && (row.Kind == SkillDamageKind.Magical || row.Magic))
                return true;
            if (effects.HasMagicalAttackMp(template.SkillId))
                return true;
            if (template.IsDebuffSkill)
                return true;
            if (effects.HasFlatHeal(template.SkillId))
                return true;
            return false;
        }

        public static bool IsHealStatic(int skillId) => skillId is 2038 or 2287;

        static bool IsToggleOperateType(SkillDefinition template) =>
            string.Equals(template.OperateType, "T", StringComparison.OrdinalIgnoreCase);

        /// <summary>Item/potion skills in our catalog (magicType 2 self heals with zero mp).</summary>
        static bool IsPotionLike(SkillDefinition template) =>
            template.MagicType == 2 && template.SkillId is 2038 or 2287;

        /// <summary>FUSION / SIGNET_CASTTIME: no atk-spd scaling or shot cast-speed (aCis <c>effectWhileCasting</c>).</summary>
        public static bool EffectWhileCasting(SkillDefinition template, IReadOnlySet<int>? signetSkillIds) =>
            signetSkillIds != null && signetSkillIds.Contains(template.SkillId);

        public static bool SpiritshotCastSpeedAtStart(int spiritshotCharge) => spiritshotCharge > 0;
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
        if (healStatic || spiritCharge <= 0)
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