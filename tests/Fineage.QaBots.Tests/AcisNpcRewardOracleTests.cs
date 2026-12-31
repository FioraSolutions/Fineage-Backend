using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class AcisNpcRewardOracleTests
{
    static readonly string Root = AcisClassSkillOracle.FindRepoRoot();

    [Fact]
    public void Gremlin_level_10_deep_blue_gap_pays_penalized_13_0()
    {
        var oracle = new AcisNpcRewardOracle(Root);
        var exp = oracle.SoloKill(20001, playerLevel: 10, damageDealt: 100, totalDamage: 100);
        Assert.Equal(13, exp.Exp);
        Assert.Equal(0, exp.Sp);
    }

    [Fact]
    public void Gremlin_solo_kill_uses_acis_template_and_full_damage_share()
    {
        var oracle = new AcisNpcRewardOracle(Root);
        var exp = oracle.SoloKill(20001, playerLevel: 5, damageDealt: 100, totalDamage: 100);
        Assert.Equal(29, exp.BaseExp);
        Assert.Equal(29, exp.Exp);
    }

    [Fact]
    public void Gremlin_18342_L10_diff9_matches_ci_failure_profile()
    {
        var oracle = new AcisNpcRewardOracle(Root);
        var exp = oracle.SoloKill(18342, playerLevel: 10, damageDealt: 100, totalDamage: 100);
        Assert.Equal(13, exp.Exp);
        Assert.Equal(0, exp.Sp);
    }

    [Fact]
    public void Gremlin_18342_L6_diff5_is_full_base_reward()
    {
        var oracle = new AcisNpcRewardOracle(Root);
        var exp = oracle.SoloKill(18342, playerLevel: 6, damageDealt: 100, totalDamage: 100);
        Assert.Equal(29, exp.Exp);
        Assert.Equal(2, exp.Sp);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    public void High_level_gap_applies_acis_penalty(int levelDiff)
    {
        const long rewardExp = 600;
        var (baseExp, _) = PinnedAcisKillRewardFormulas.CalculateExpAndSp(
            levelDiff,
            100,
            100,
            rewardExp,
            rewardSp: 0);
        double factor = Math.Pow(5.0 / 6.0, levelDiff - 5);
        Assert.Equal((int)(rewardExp * factor), baseExp);
    }

    [Fact]
    public void Server_rate_xp_applies_before_level_gap_penalty()
    {
        var oracle = new AcisNpcRewardOracle(Root, rateXp: 2.0d);
        var exp = oracle.SoloKill(20001, 5, 100, 100);
        Assert.Equal(58, exp.Exp);
        var penalized = oracle.SoloKill(20001, 10, 100, 100);
        Assert.Equal(27, penalized.Exp);
        Assert.Equal(0, penalized.Sp);
    }

    [Fact]
    public void Fault_injection_detects_wrong_observed_xp()
    {
        var oracle = new AcisNpcRewardOracle(Root);
        bool ok = oracle.MatchesObservedKillReward(20001, 5, 100, 100, observedExp: 999, observedSp: 0, out string? detail);
        Assert.False(ok);
        Assert.Contains("expected", detail!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("999", detail);
    }
}