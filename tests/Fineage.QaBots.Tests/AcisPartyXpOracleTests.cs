using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class AcisPartyXpOracleTests
{
    static readonly string RepoRoot = AcisClassSkillOracle.FindRepoRoot();
    static readonly AcisPartyXpOracle Oracle = new(RepoRoot);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(9)]
    public void Party_rate_reads_pinned_java_table(int validMembers)
    {
        double fromPin = PinnedAcisPartyBonusTable.PartyRateForValidMemberCount(validMembers, RepoRoot);
        Assert.Equal(fromPin, Oracle.PartyRateForValidMemberCount(validMembers));
    }

    [Fact]
    public void Equal_level_party_of_two_splits_gremlin_exp_with_bonus()
    {
        var members = new List<(int Level, long Damage)> { (10, 500), (10, 500) };
        var expected = Oracle.ExpectedPartyExpByMemberLevel(1, 29, 2, members, 1000);
        long share = expected[10];
        Assert.Equal(8, share);
        Assert.Equal(share, expected.Values.Distinct().Single());
    }

    [Fact]
    public void Member_out_of_damage_pool_not_listed_earns_zero()
    {
        var members = new List<(int Level, long Damage)> { (10, 1000) };
        var expected = Oracle.ExpectedPartyExpByMemberLevel(1, 29, 2, members, 1000);
        Assert.Single(expected);
        Assert.True(expected[10] > 0);
    }

    [Fact]
    public void Member_below_level_cutoff_is_excluded_from_valid_bonus_count()
    {
        var members = new List<(int Level, long Damage)> { (30, 500), (29, 500), (5, 500) };
        var expected = Oracle.ExpectedPartyExpByMemberLevel(30, 1000, 100, members, 1500);
        Assert.Equal(0, expected[5]);
        double bonusPool = 1000 * Oracle.PartyRateForValidMemberCount(2);
        long high = expected[30];
        long mid = expected[29];
        Assert.Equal((long)Math.Round(bonusPool * 30L * 30 / (30L * 30 + 29L * 29)), high);
        Assert.Equal((long)Math.Round(bonusPool * 29L * 29 / (30L * 30 + 29L * 29)), mid);
    }

    [Fact]
    public void Different_levels_split_penalized_gremlin_pool()
    {
        var members = new List<(int Level, long Damage)> { (10, 400), (7, 300), (5, 300) };
        var expected = Oracle.ExpectedPartyExpByMemberLevel(1, 29, 2, members, 1000);
        int poolExp = PinnedAcisKillRewardFormulas.CalculateExpAndSp(9, 1000, 1000, 29, 2).Exp;
        double expPool = poolExp * Oracle.PartyRateForValidMemberCount(3);
        long sq = 100 + 49 + 25;
        Assert.Equal(AcisPartyXpOracle.Round(expPool * 100 / sq), expected[10]);
        Assert.Equal(AcisPartyXpOracle.Round(expPool * 49 / sq), expected[7]);
        Assert.Equal(AcisPartyXpOracle.Round(expPool * 25 / sq), expected[5]);
    }
}