namespace Fineage.Zone.Rewards;

/// <summary>
/// Mobius <c>Attackable.calculateOverhitExp</c> (<c>Attackable.java:1388-1405</c>): bonus XP from excess finishing
/// damage on an over-hit skill, capped at 25% of the monster's max HP and applied as a percentage of base EXP only (not SP).
/// </summary>
public static class OverhitRewardFormula
{
    public const int MaxOverhitPercent = 25;

    /// <summary>
    /// <c>overhitPercentage = min(100 * overhitDamage / maxHp, 25)</c>; returns <c>round(overhitPercentage / 100 * normalExp)</c>.
    /// </summary>
    public static long BonusExp(long normalExp, double overhitDamage, int maxHp)
    {
        if (normalExp <= 0 || overhitDamage <= 0d || maxHp <= 0)
            return 0;

        double overhitPercentage = overhitDamage * 100d / maxHp;
        if (overhitPercentage > MaxOverhitPercent)
            overhitPercentage = MaxOverhitPercent;
        double overhitExp = overhitPercentage / 100d * normalExp;
        return (long)Math.Round(overhitExp, MidpointRounding.AwayFromZero);
    }
}