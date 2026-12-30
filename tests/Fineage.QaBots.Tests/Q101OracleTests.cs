using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class Q101OracleTests
{
    [Fact]
    public void Reward_constants_match_game_tests()
    {
        Assert.Equal(101, Q101QuestOracle.QuestId);
        Assert.Equal(25747, Q101QuestOracle.CompletionExp);
        Assert.Equal(10981, Q101QuestOracle.CompletionAdena);
        Assert.Equal(738, Q101QuestOracle.SwordRewardItemId);
    }
}