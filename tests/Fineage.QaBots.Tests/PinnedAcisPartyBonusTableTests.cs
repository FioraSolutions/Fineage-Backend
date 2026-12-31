using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class PinnedAcisPartyBonusTableTests
{
    [Fact]
    public void Pinned_party_java_exposes_ten_bonus_entries()
    {
        var table = PinnedAcisPartyBonusTable.BonusExpSp(AcisClassSkillOracle.FindRepoRoot());
        Assert.Equal(10, table.Count);
        Assert.Equal(1.0, table[1]);
        Assert.Equal(1.71, table[9]);
    }
}