using Fineage.Game;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    public const int AcisMinLandRate = 1;
    public const int AcisMaxLandRate = 99;

    public const byte AcisShieldFailed = 0;
    public const byte AcisShieldSucceed = 1;
    public const byte AcisShieldPerfect = 2;

    public static byte AcisShieldFromRoll(ShieldResult result) =>
        result switch
        {
            ShieldResult.Perfect => AcisShieldPerfect,
            ShieldResult.Block => AcisShieldSucceed,
            _ => AcisShieldFailed,
        };

    /// <summary>Pinned aCis <c>Formulas</c> debuff land clamps (1..99).</summary>
    public static double ClampAcisLandRate(double rate) =>
        Math.Max(AcisMinLandRate, Math.Min(rate, AcisMaxLandRate));

    /// <summary>aCis <c>calcSkillStatModifier</c> using CON/MEN bonus tables (sqrt of CON/MEN multiplier).</summary>
    public static double AcisSkillStatModifier(string? effectType, int targetCon, int targetMen, StatBonusTable bonuses)
    {
        string t = (effectType ?? "").Trim().ToUpperInvariant();
        double multiplier = 1d;
        switch (t)
        {
            case "STUN":
            case "BLEED":
            case "POISON":
                multiplier = 2d - Math.Sqrt(bonuses.BonusClamped(StatSlot.Con, targetCon, out _));
                break;
            case "SLEEP":
            case "DEBUFF":
            case "WEAKNESS":
            case "ERASE":
            case "ROOT":
            case "MUTE":
            case "FEAR":
            case "BETRAY":
            case "CONFUSION":
            case "AGGREDUCE_CHAR":
            case "PARALYZE":
                multiplier = 2d - Math.Sqrt(bonuses.BonusClamped(StatSlot.Men, targetMen, out _));
                break;
        }
        return Math.Max(0, multiplier);
    }

    /// <summary>
    /// aCis <c>getLevelModifier</c>: <c>levelDepend == 0</c> → 1; else
    /// <c>1 + (delta &lt; 0 ? 0.01 : 0.005) * delta</c> with
    /// delta = (magicLvl or attackerLvl) + levelDepend − targetLvl.
    /// </summary>
    public static double AcisLevelModifier(
        int levelDepend, int magicLevel, int attackerLevel, int targetLevel)
    {
        if (levelDepend == 0)
            return 1d;
        int casterMl = magicLevel > 0 ? magicLevel : attackerLevel;
        int delta = casterMl + levelDepend - targetLevel;
        return 1d + (delta < 0 ? 0.01 : 0.005) * delta;
    }

    /// <summary>aCis <c>getMatkModifier</c> for magic skills (BSS ×4 inside sqrt only).</summary>
    public static double AcisMatkLandModifier(double mAtk, double mDef, bool isMagic, bool bss)
    {
        if (!isMagic)
            return 1d;
        double val = mAtk;
        if (bss)
            val = mAtk * 4d;
        return Math.Sqrt(Math.Max(0, val)) / Math.Max(1d, mDef) * 11d;
    }

    /// <summary>
    /// aCis <c>calcSkillVulnerability</c> vuln switch on <paramref name="effectType"/> only (elemental folded separately).
    /// <paramref name="vulnMultiplier"/> is the folded vuln stat (default 1).
    /// </summary>
    public static double AcisSkillVulnerabilityCore(string? effectType, double vulnMultiplier) =>
        Math.Max(0, vulnMultiplier);

    /// <summary>CANCEL effect type always lands in aCis <c>calcEffectSuccess</c>.</summary>
    public static bool AcisCancelAlwaysLands(string? effectType) =>
        string.Equals(effectType, "CANCEL", StringComparison.OrdinalIgnoreCase);

    /// <summary>aCis <c>calcSkillSuccess</c> chance before RNG (raid gate; no CANCEL auto-land).</summary>
    public static double CalcSkillSuccessChancePercent(in AcisDebuffLandRequest req)
    {
        if (req.ShieldDefense == AcisShieldPerfect)
            return 0d;
        if (req.RaidRelated && !AcisRaidDebuffAllowed(req.EffectType, req.RaidDebuffRollPermille))
            return 0d;

        double baseChance = req.BaseChance;
        if (req.NullTypePlainRoll)
            return Math.Clamp(baseChance, 0, 100);

        if (req.IgnoreResists)
            return baseChance;

        return ClampAcisLandRate(ComposeLandRate(req));
    }

    /// <summary>aCis <c>calcEffectSuccess</c> chance before RNG (CANCEL always 100; plain null-type roll).</summary>
    public static double CalcEffectSuccessChancePercent(in AcisDebuffLandRequest req)
    {
        if (req.ShieldDefense == AcisShieldPerfect)
            return 0d;
        if (AcisCancelAlwaysLands(req.EffectType))
            return 100d;

        double baseChance = req.BaseChance;
        if (req.NullTypePlainRoll)
            return Math.Clamp(baseChance, 0, 100);

        if (req.IgnoreResists)
            return baseChance;

        return ClampAcisLandRate(ComposeLandRate(req));
    }

    static double ComposeLandRate(in AcisDebuffLandRequest req)
    {
        double statMod = AcisSkillStatModifier(req.EffectType, req.TargetCon, req.TargetMen, req.Bonuses);
        double skillMod = AcisSkillVulnerabilityCore(req.EffectType, req.VulnMultiplier * req.ElementalMultiplier);
        double mAtkMod = AcisMatkLandModifier(req.MAtk, req.MDef, req.IsMagic, req.Bss);
        double lvlMod = AcisLevelModifier(req.LevelDepend, req.MagicLevel, req.AttackerLevel, req.TargetLevel);
        return req.BaseChance * statMod * skillMod * mAtkMod * lvlMod;
    }

    [Obsolete("Use CalcSkillSuccessChancePercent or CalcEffectSuccessChancePercent.")]
    public static double AcisDebuffLandChancePercent(in AcisDebuffLandRequest req) =>
        CalcEffectSuccessChancePercent(in req);

    /// <summary>
    /// aCis <c>calcRaidAffected</c>: MANADAM/MDOT always; listed debuffs only on 1/1000 raid roll.
    /// </summary>
    public static bool AcisRaidDebuffAllowed(string? effectType, int raidRollPermille)
    {
        string t = (effectType ?? "").Trim().ToUpperInvariant();
        switch (t)
        {
            case "MANADAM":
            case "MDOT":
                return true;
            case "CONFUSION":
            case "ROOT":
            case "STUN":
            case "MUTE":
            case "FEAR":
            case "DEBUFF":
            case "PARALYZE":
            case "SLEEP":
            case "AGGDEBUFF":
            case "AGGREDUCE_CHAR":
                return raidRollPermille == 1;
            default:
                return false;
        }
    }

    /// <summary>aCis land roll: success when <c>Rnd(100) &lt; chance</c> (same as Mobius abnormal roll).</summary>
    public static bool RollAcisDebuffLand(Random rnd, double chancePercent) =>
        chancePercent > 0 && rnd.Next(100) < chancePercent;

    public static CombatStat? AcisVulnStatForEffectType(string? effectType)
    {
        switch ((effectType ?? "").Trim().ToUpperInvariant())
        {
            case "BLEED": return CombatStat.BleedVuln;
            case "POISON": return CombatStat.PoisonVuln;
            case "STUN": return CombatStat.StunVuln;
            case "PARALYZE": return CombatStat.ParalyzeVuln;
            case "ROOT": return CombatStat.RootVuln;
            case "SLEEP": return CombatStat.SleepVuln;
            case "MUTE":
            case "FEAR":
            case "BETRAY":
            case "AGGDEBUFF":
            case "AGGREDUCE_CHAR":
            case "ERASE":
            case "CONFUSION":
                return CombatStat.DerangementVuln;
            case "DEBUFF":
            case "WEAKNESS":
                return CombatStat.DebuffVuln;
            case "CANCEL":
                return CombatStat.CancelVuln;
            default:
                return null;
        }
    }

    /// <summary>Maps aCis land effect type to Mobius defenceTrait key for jewelry passives still on trait tables.</summary>
    public static string? DefenceTraitKeyForEffectType(string? effectType) =>
        (effectType ?? "").Trim().ToUpperInvariant() switch
        {
            "POISON" => "poison",
            "ROOT" => "hold",
            "BLEED" => "bleed",
            "STUN" => "stun",
            "SHOCK" => "stun",
            "SLEEP" => "sleep",
            "DERANGEMENT" or "MUTE" or "FEAR" or "CONFUSION" => "derangement",
            _ => null
        };

    public readonly record struct AcisDebuffLandRequest(
        double BaseChance,
        string? EffectType,
        bool IsMagic,
        int AttackerLevel,
        int TargetLevel,
        int MagicLevel,
        int LevelDepend,
        int TargetCon,
        int TargetMen,
        double MAtk,
        double MDef,
        bool Bss,
        bool IgnoreResists,
        double VulnMultiplier,
        byte ShieldDefense,
        bool RaidRelated,
        int RaidDebuffRollPermille,
        StatBonusTable Bonuses,
        bool NullTypePlainRoll = false,
        double ElementalMultiplier = 1d);
}