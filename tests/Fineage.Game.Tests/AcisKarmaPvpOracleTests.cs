using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisKarmaPvpOracleTests
{
    static readonly KarmaLossCatalog Modifiers = KarmaLossCatalog.LoadDefault();

    [Theory]
    [InlineData(1, 240)]
    [InlineData(2, 360)]
    [InlineData(99, 12_000)]
    [InlineData(100, 12_030)]
    [InlineData(180, 14_400)]
    public void Karma_gain_matches_pinned_acis_table(int pkCount, int expected)
    {
        Assert.Equal(expected, AcisKarmaPvpOracle.KarmaGain(pkCount, isSummon: false));
    }

    [Theory]
    [InlineData(1, 60)]
    [InlineData(2, 90)]
    [InlineData(3, 120)]
    [InlineData(4, 150)]
    public void Summon_pk_uses_acis_bit_shift_branch(int pkCount, int expected)
    {
        Assert.Equal(expected, AcisKarmaPvpOracle.KarmaGain(pkCount, isSummon: true));
    }

    [Fact]
    public void Karma_lost_uses_divisor_15_without_rate_xp()
    {
        double mod1 = Modifiers.ModifierForLevel(1);
        long exp = 1200;
        int expected = (int)(exp / mod1 / AcisPvpKarmaDefaults.KarmaLostDivisor);
        Assert.Equal(expected, AcisKarmaPvpOracle.KarmaLost(1, exp, Modifiers));
        Assert.Equal(expected, AcisKarmaPvpOracle.KarmaLostCapped(1000, 1, exp, Modifiers));
        Assert.Equal(5, AcisKarmaPvpOracle.KarmaLostCapped(5, 1, 1_000_000, Modifiers));
    }
}