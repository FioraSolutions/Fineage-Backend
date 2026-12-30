using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class AcisLevelExpOracleTests
{
    [Theory]
    [InlineData(10, 7.0)]
    [InlineData(40, 4.0)]
    [InlineData(76, 2.0)]
    public void Death_percent_matches_acis_tiers(int level, double expectedPercent)
    {
        Assert.Equal(expectedPercent, AcisLevelExpOracle.DeathPercentLost(level));
    }

    [Fact]
    public void Death_exp_loss_on_level_10_bar()
    {
        long barStart = AcisExperienceTable.ExpForLevel(10);
        long barEnd = AcisExperienceTable.ExpForLevel(11);
        long exp = barStart + (barEnd - barStart) / 2;
        var result = AcisLevelExpOracle.DeathExpLoss(exp, currentLevel: 10);
        Assert.True(result.LostExp > 0);
        Assert.Equal(exp - result.LostExp, result.ExpAfter);
        Assert.Equal(10, result.LevelAfter);
    }

    [Fact]
    public void Death_can_delevel_when_bar_is_empty()
    {
        long exp = AcisExperienceTable.ExpForLevel(10);
        var result = AcisLevelExpOracle.DeathExpLoss(exp, currentLevel: 10);
        Assert.True(result.LostExp > 0);
        Assert.True(result.LevelAfter <= 10);
    }

    [Fact]
    public void Exp_table_level_2_is_68()
    {
        Assert.Equal(68, AcisExperienceTable.ExpForLevel(2));
    }
}