namespace Fineage.QaBots.Oracle;

/// <summary>
/// Party kill XP share aligned with pinned aCis <c>Party.distributeXpAndSp</c> / <c>BONUS_EXP_SP</c>
/// (independent of Fineage <c>KillRewardFormula</c>).
/// </summary>
public sealed class AcisPartyXpOracle
{
    public const int PartyXpCutoffLevel = 20;
    public const int DefaultPartyRange = 1600;

    readonly string _repoRoot;

    public AcisPartyXpOracle(string repoRoot) => _repoRoot = repoRoot;

    public static AcisPartyXpOracle FromRepo() => new(AcisClassSkillOracle.FindRepoRoot());

    public double PartyRateForValidMemberCount(int validMemberCount) =>
        PinnedAcisPartyBonusTable.PartyRateForValidMemberCount(validMemberCount, _repoRoot);

    public static long Round(double value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Expected exp gain per party member level (before rate multipliers) when members listed are in range,
    /// dealt the given damage shares on the same kill, and pass the level cutoff. Members omitted from
    /// <paramref name="membersInRange"/> earn nothing.
    /// </summary>
    public IReadOnlyDictionary<int, long> ExpectedPartyExpByMemberLevel(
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
        var result = new Dictionary<int, long>();

        foreach (var m in membersInRange.Where(m => !valid.Contains(m)))
            result[m.Level] = 0;

        if (valid.Count == 0)
            return result;

        long partyDamage = membersInRange.Sum(m => m.Damage);
        double partyMul = partyDamage < totalDamageAcrossAllAttackers
            ? (double)partyDamage / totalDamageAcrossAllAttackers
            : 1;

        int levelDiff = partyLevel - npcLevel;
        (int poolExp, _) = PinnedAcisKillRewardFormulas.CalculateExpAndSp(
            levelDiff,
            (int)Math.Min(partyDamage, int.MaxValue),
            totalDamageAcrossAllAttackers,
            rewardExp,
            rewardSp);

        double bonus = PartyRateForValidMemberCount(valid.Count);
        double expPool = poolExp * partyMul * bonus * rateXp;

        long sqLevelSum = valid.Sum(m => (long)m.Level * m.Level);
        if (sqLevelSum <= 0)
        {
            foreach (var m in valid)
                result[m.Level] = 0;
            return result;
        }

        foreach (var m in valid)
        {
            double share = (double)((long)m.Level * m.Level) / sqLevelSum;
            result[m.Level] = Round(expPool * share);
        }

        return result;
    }
}