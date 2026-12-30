using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class AcisPartyXpOracleTests
{
    [Fact]
    public void Equal_level_party_of_two_splits_gremlin_exp_with_bonus()
    {
        var members = new List<(int Level, long Damage)> { (10, 500), (10, 500) };
        var expected = AcisPartyXpOracle.ExpectedPartyExpByMemberLevel(1, 29, 2, members, 1000);
        long share = expected[10];
        Assert.Equal(16, share);
        Assert.Equal(share, expected.Values.Distinct().Single());
    }
}