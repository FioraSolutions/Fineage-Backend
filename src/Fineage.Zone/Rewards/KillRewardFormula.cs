namespace Fineage.Zone.Rewards;

/// <summary>
/// aCis Interlude C6 <c>L2Attackable.calculateExpAndSp</c> (pinned under
/// <c>ref/acis-382-stable/java/L2Attackable-reward/</c>) for mob kill shares, plus aCis
/// <c>Party.distributeXpAndSp</c> party bonus from pinned <c>ref/acis-382-stable/java/group/Party.java</c>.
/// </summary>
public static class KillRewardFormula
{
    /// <summary>
    /// aCis <c>BONUS_EXP_SP</c> (10 entries); party rate uses index <c>Math.min(validMemberCount, 9)</c>.
    /// </summary>
    static readonly double[] BonusExpSp =
    [
        1.0, 1.0, 1.30, 1.39, 1.50, 1.54, 1.58, 1.63, 1.67, 1.71
    ];

    /// <summary>aCis <c>Character.ini PartyXpCutoffMethod = level</c> + <c>PartyXpCutoffLevel = 20</c>.</summary>
    public const int PartyXpCutoffLevel = 20;

    /// <param name="validMemberCount">Members who pass level cutoff and receive XP (aCis <c>validMembers.size()</c>).</param>
    public static double PartyBonus(int validMemberCount)
    {
        if (validMemberCount < 1)
            validMemberCount = 1;
        return BonusExpSp[Math.Min(validMemberCount, 9)];
    }

    /// <summary>
    /// Applies server XP/SP rates the way aCis <c>L2Npc.getExpReward</c> / <c>getSpReward</c> do
    /// (<c>(int)(template * Config.RATE_*)</c>) before level-gap math.
    /// </summary>
    public static (long RatedExp, int RatedSp) ApplyNpcRewardRates(long templateExp, int templateSp, double rateXp, double rateSp) =>
        (rateXp == 1.0d ? templateExp : (long)(int)(templateExp * rateXp),
            rateSp == 1.0d ? templateSp : (int)(templateSp * rateSp));

    /// <summary>
    /// aCis <c>calculateExpAndSp</c>: damage share, optional NPC skill 4408 omitted (follow-up), level-gap penalty
    /// <c>(5/6)^(diff-5)</c> when <c>diff &gt; 5</c>, decimal zero checks before <c>(int)</c> cast.
    /// </summary>
    public static (int Exp, int Sp) CalculateExpAndSp(
        int charLevel, int npcLevel, long rewardExp, int rewardSp, long damage, long totalDamage)
    {
        if (damage <= 0 || totalDamage <= 0)
            return (0, 0);

        int diff = charLevel - npcLevel;
        if (diff < -5)
            diff = -5;

        double xp = rewardExp * (double)damage / totalDamage;
        double sp = rewardSp * (double)damage / totalDamage;

        if (diff > 5)
        {
            double pow = Math.Pow(5.0 / 6.0, diff - 5);
            xp *= pow;
            sp *= pow;
        }

        if (xp <= 0)
            return (0, 0);
        if (sp <= 0)
            sp = 0;

        return ((int)xp, (int)sp);
    }

    /// <summary>Java <c>Math.round</c> (half up) when party split or notices need fractional inputs.</summary>
    public static long Round(double value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);
}