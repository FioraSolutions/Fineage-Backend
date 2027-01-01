using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisDispelFormulaTests
{
    [Theory]
    [InlineData(1200, 74, 52, 80, 1, 25, 75, 75)]
    [InlineData(120, 48, 76, 80, 1, 25, 75, 25)]
    [InlineData(1200, 74, 74, 80, 2, 25, 75, 75)]
    public void Cancel_buff_chance_clamped(
        int periodSec, int cancelMl, int buffMl, double power, double vuln, int min, int max, int expected)
    {
        int chance = ZoneCombat.CalcAcisCancelBuffChancePercent(
            periodSec, cancelMl, buffMl, power, vuln, min, max);
        Assert.Equal(expected, chance);
    }

    [Fact]
    public void Cancel_debuff_chance_uses_remaining_seconds()
    {
        int chance = ZoneCombat.CalcAcisCancelDebuffChancePercent(
            remainingDurationSeconds: 600, cancelMagicLevel: 78, debuffMagicLevel: 60, debuffVulnMultiplier: 1);
        Assert.InRange(chance, 25, 75);
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(-1, int.MaxValue)]
    [InlineData(0, 0)]
    public void Max_negated_cap(int raw, int cap) =>
        Assert.Equal(cap, ZoneCombat.AcisMaxNegatedCap(raw));

    [Theory]
    [InlineData("CANCEL", 25, 75)]
    [InlineData("WARRIOR_BANE", 40, 95)]
    public void Rate_bounds(string skillType, int min, int max)
    {
        var (lo, hi) = ZoneCombat.AcisCancelRateBounds(skillType);
        Assert.Equal(min, lo);
        Assert.Equal(max, hi);
    }
}