namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>aCis Cancel.java rate clamps: CANCEL 25–75%, bane types 40–95%.</summary>
    public static (int Min, int Max) AcisCancelRateBounds(string? acisSkillType) =>
        string.Equals(acisSkillType, "CANCEL", StringComparison.OrdinalIgnoreCase)
            ? (25, 75)
            : (40, 95);

    /// <summary>
    /// aCis Cancel.java <c>calcCancelSuccess(period, diffLevel, skillPower, skillVuln, min, max)</c> before RNG.
    /// <paramref name="effectDurationSeconds"/> is the buff abnormal duration (aCis effect period).
    /// </summary>
    public static int CalcAcisCancelBuffChancePercent(
        int effectDurationSeconds,
        int cancelMagicLevel,
        int buffMagicLevel,
        double skillPower,
        double cancelVulnMultiplier,
        int minRate,
        int maxRate)
    {
        int diffLevel = cancelMagicLevel - buffMagicLevel;
        double rate = skillPower + diffLevel * 2d + effectDurationSeconds / 120d;
        rate *= Math.Max(0, cancelVulnMultiplier);
        return (int)Math.Clamp(rate, minRate, maxRate);
    }

    /// <summary>
    /// aCis EffectCancelDebuff / cleanse negate: 2×(cancelMl−buffMl) + remaining/1200, × vuln, clamp 25–75.
    /// </summary>
    public static int CalcAcisCancelDebuffChancePercent(
        int remainingDurationSeconds,
        int cancelMagicLevel,
        int debuffMagicLevel,
        double debuffVulnMultiplier,
        int minRate = 25,
        int maxRate = 75)
    {
        int diffLevel = cancelMagicLevel - debuffMagicLevel;
        double rate = diffLevel * 2d + Math.Max(0, remainingDurationSeconds) / 1200d;
        rate *= Math.Max(0, debuffVulnMultiplier);
        return (int)Math.Clamp(rate, minRate, maxRate);
    }

    public static bool RollAcisCancel(Random rnd, int chancePercent) =>
        chancePercent > 0 && rnd.Next(100) < chancePercent;

    /// <summary>aCis <c>maxNegated</c>: -1 means no cap.</summary>
    public static int AcisMaxNegatedCap(int maxNegatedEffects) =>
        maxNegatedEffects < 0 ? int.MaxValue : Math.Max(0, maxNegatedEffects);
}