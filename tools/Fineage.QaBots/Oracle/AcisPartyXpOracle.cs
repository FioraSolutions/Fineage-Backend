namespace Fineage.QaBots.Oracle;

/// <summary>
/// Party kill XP share aligned with Mobius <c>Party.distributeXpAndSp</c> / Fineage
/// <c>KillRewardFormula</c> (pinned aCis Interlude via ref/acis-382-stable datapack parity on the server).
/// </summary>
public static class AcisPartyXpOracle
{
    public const int PartyXpCutoffLevel = 20;
    public const int DefaultPartyRange = 1600;
    public const int DefaultMonsterExpMaxLevelDifference = 40;

    static readonly double[] BonusExpSp = [1.0, 1.10, 1.20, 1.30, 1.40, 1.50, 2.0, 2.10, 2.20];

    public static double PartyBonus(int memberCount)
    {
        int i = memberCount - 1;
        if (i < 1)
            return 1;
        if (i >= BonusExpSp.Length)
            i = BonusExpSp.Length - 1;
        return BonusExpSp[i];
    }

    public static (double Exp, double Sp) CalculateExpAndSp(
        int charLevel,
        int npcLevel,
        long rewardExp,
        int rewardSp,
        long damage,
        long totalDamage,
        int maxLevelDifference)
    {
        int levelDiff = charLevel - npcLevel;
        if (totalDamage <= 0 || levelDiff <= -maxLevelDifference || levelDiff >= maxLevelDifference)
            return (0, 0);

        double exp = Math.Max(0, (double)(rewardExp * damage / totalDamage));
        double sp = Math.Max(0, (double)(rewardSp * damage / totalDamage));
        return (exp, sp);
    }

    public static long Round(double value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Expected exp gain per party member (before rate multipliers) when all listed members are in range
    /// and dealt the given damage shares on the same kill.
    /// </summary>
    public static IReadOnlyDictionary<int, long> ExpectedPartyExpByMemberLevel(
        int npcLevel,
        long rewardExp,
        int rewardSp,
        IReadOnlyList<(int Level, long Damage)> membersInRange,
        long totalDamageAcrossAllAttackers,
        double rateXp = 1,
        double rateSp = 1)
    {
        if (membersInRange.Count == 0 || totalDamageAcrossAllAttackers <= 0)
            return new Dictionary<int, long>();

        int partyLevel = membersInRange.Max(m => m.Level);
        var valid = membersInRange.Where(m => partyLevel - m.Level <= PartyXpCutoffLevel).ToList();
        if (valid.Count == 0)
            return membersInRange.ToDictionary(m => m.Level, _ => 0L);

        long partyDamage = valid.Sum(m => m.Damage);
        double partyMul = partyDamage < totalDamageAcrossAllAttackers
            ? (double)partyDamage / totalDamageAcrossAllAttackers
            : 1;

        var pool = CalculateExpAndSp(
            partyLevel,
            npcLevel,
            rewardExp,
            rewardSp,
            partyDamage,
            totalDamageAcrossAllAttackers,
            DefaultMonsterExpMaxLevelDifference);

        double bonus = PartyBonus(valid.Count);
        double expPool = pool.Exp * partyMul * bonus * rateXp;

        long sqLevelSum = valid.Sum(m => (long)m.Level * m.Level);
        if (sqLevelSum <= 0)
            return valid.ToDictionary(m => m.Level, _ => 0L);

        var result = new Dictionary<int, long>();
        foreach (var m in valid)
        {
            double share = (double)((long)m.Level * m.Level) / sqLevelSum;
            result[m.Level] = Round(expPool * share);
        }

        foreach (var m in membersInRange.Where(m => !valid.Contains(m)))
            result[m.Level] = 0;

        return result;
    }
}