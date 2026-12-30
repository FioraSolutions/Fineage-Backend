// Source: ref/acis-382-stable — L2Attackable.calculateExpAndSp (aCis Interlude C6 / 382).

namespace Fineage.QaBots.Oracle;

/// <summary>
/// Pinned aCis mob kill exp/sp share before rate multipliers (<c>L2Attackable.calculateExpAndSp</c>).
/// Level-diff penalty uses <c>(5/6)^(diff-5)</c> when the killer is more than 5 levels above the mob;
/// diff below -5 is clamped to -5 (no extra bonus).
/// </summary>
public static class PinnedAcisKillRewardFormulas
{
    public static (int Exp, int Sp) CalculateExpAndSp(
        int levelDiff,
        int damage,
        long totalDamage,
        long rewardExp,
        int rewardSp,
        double hpSkill4408Power = 1.0d)
    {
        if (damage <= 0 || totalDamage <= 0)
            return (0, 0);

        if (levelDiff < -5)
            levelDiff = -5;

        double xp = rewardExp * (double)damage / totalDamage;
        double sp = rewardSp * (double)damage / totalDamage;

        if (hpSkill4408Power != 1.0d)
        {
            xp *= hpSkill4408Power;
            sp *= hpSkill4408Power;
        }

        if (levelDiff > 5)
        {
            double pow = Math.Pow(5.0 / 6.0, levelDiff - 5);
            xp *= pow;
            sp *= pow;
        }

        if (xp <= 0)
            return (0, 0);
        if (sp <= 0)
            sp = 0;

        return ((int)xp, (int)sp);
    }

    public static long ApplyRate(long baseReward, double rateXp) =>
        rateXp == 1.0d ? baseReward : (long)Math.Round(baseReward * rateXp, MidpointRounding.AwayFromZero);
}