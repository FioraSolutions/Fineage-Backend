using Fineage.QaBots.Oracle;
using Fineage.Zone.Rewards;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Production <see cref="KillRewardFormula.PartyBonus"/> must match values read from pinned aCis <c>Party.java</c>.
/// </summary>
public sealed class AcisPartyBonusPinParityTests
{
    static readonly string RepoRoot = AcisClassSkillOracle.FindRepoRoot();

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(9)]
    public void Party_bonus_matches_pinned_bonus_exp_sp_table(int validMemberCount)
    {
        double pinned = PinnedAcisPartyBonusTable.PartyRateForValidMemberCount(validMemberCount, RepoRoot);
        Assert.Equal(pinned, KillRewardFormula.PartyBonus(validMemberCount));
    }
}