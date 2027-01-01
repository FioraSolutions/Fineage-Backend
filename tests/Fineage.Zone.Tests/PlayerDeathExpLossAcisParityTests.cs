using Fineage.Game;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>L2PcInstance.deathPenalty</c> exp loss parity vs <see cref="AcisLevelExpOracle"/>.</summary>
public sealed class PlayerDeathExpLossAcisParityTests
{
    static readonly DeathRuleCatalog Rules = DeathRuleCatalog.LoadDefault();
    static readonly ExperienceTable Table = GameData.LoadDefault().Classes!.Experience;

    [Theory]
    [InlineData(1)]
    [InlineData(39)]
    [InlineData(40)]
    [InlineData(75)]
    [InlineData(76)]
    [InlineData(80)]
    public void Tier_boundaries_match_acis_base_percents(int level)
    {
        Assert.Equal(
            AcisDeathExpDefaults.BasePercentForLevel(level),
            Rules.PercentForLevel(level),
            6);
        Assert.Equal(
            AcisLevelExpOracle.DeathPercentLost(level),
            Rules.PercentForLevel(level),
            6);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(45)]
    [InlineData(78)]
    public void Unit_rules_match_oracle_on_mid_bar(int level)
    {
        long floor = PlayerDeathConsequenceRules.ExpToBeLevel(Table, level);
        long bar = PlayerDeathConsequenceRules.ExpToBeLevel(Table, level + 1) - floor;
        long exp = floor + bar / 2;

        var rulesResult = PlayerDeathConsequenceRules.ComputeDeathExpLoss(exp, level, Rules, Table);
        var oracle = AcisLevelExpOracle.DeathExpLoss(exp, level);

        Assert.Equal(oracle.LostExp, rulesResult.Lost);
        Assert.Equal(oracle.ExpAfter, rulesResult.NewExp);
        Assert.Equal(oracle.LevelAfter, rulesResult.NewLevel);
    }

    [Fact]
    public void Karma_rate_multiplies_base_percent()
    {
        const double rate = 2.5d;
        var ctx = new DeathExpLossContext(VictimKarma: 100, KarmaExpLostRate: rate);
        double modified = ctx.ModifyPercent(AcisDeathExpDefaults.TierLowPercent);
        Assert.Equal(AcisDeathExpDefaults.TierLowPercent * rate, modified, 6);

        long floor = PlayerDeathConsequenceRules.ExpToBeLevel(Table, 12);
        long bar = PlayerDeathConsequenceRules.ExpToBeLevel(Table, 13) - floor;
        long exp = floor + bar / 2;
        var rulesResult = PlayerDeathConsequenceRules.ComputeDeathExpLoss(exp, 12, Rules, Table, ctx);
        var oracle = AcisLevelExpOracle.DeathExpLoss(exp, 12, karmaRate: rate);
        Assert.Equal(oracle.LostExp, rulesResult.Lost);
    }

    [Fact]
    public void Festival_siege_and_war_divide_percent_by_four()
    {
        foreach (var ctx in new[]
                 {
                     new DeathExpLossContext(FestivalParticipant: true),
                     new DeathExpLossContext(InsideSiegeZone: true),
                     new DeathExpLossContext(ClanWarEitherSide: true),
                 })
        {
            double modified = ctx.ModifyPercent(8.0d);
            Assert.Equal(2.0d, modified, 6);
        }
    }

    [Fact]
    public void Pvp_arena_skips_loss_when_killed_by_player()
    {
        long exp = 50_000;
        var ctx = new DeathExpLossContext(InPvpZone: true, KillerIsPlayer: true, InsideSiegeZone: false);
        var result = PlayerDeathConsequenceRules.ComputeDeathExpLoss(exp, 20, Rules, Table, ctx);
        Assert.Equal(0, result.Lost);
        Assert.Equal(exp, result.NewExp);
    }

    [Fact]
    public void Siege_participant_skips_loss_from_player_or_siege_guard()
    {
        long exp = 50_000;
        foreach (var ctx in new[]
                 {
                     new DeathExpLossContext(
                         InPvpZone: true, InsideSiegeZone: true, VictimSiegeParticipant: true, KillerIsPlayer: true),
                     new DeathExpLossContext(
                         InPvpZone: true, InsideSiegeZone: true, VictimSiegeParticipant: true, KillerIsSiegeGuard: true),
                 })
        {
            var result = PlayerDeathConsequenceRules.ComputeDeathExpLoss(exp, 20, Rules, Table, ctx);
            Assert.Equal(0, result.Lost);
        }
    }

    [Fact]
    public void Combined_war_and_karma_matches_oracle_flag()
    {
        long floor = PlayerDeathConsequenceRules.ExpToBeLevel(Table, 55);
        long bar = PlayerDeathConsequenceRules.ExpToBeLevel(Table, 56) - floor;
        long exp = floor + bar / 3;
        const double karmaRate = 1.5d;

        var ctx = new DeathExpLossContext(
            ClanWarEitherSide: true,
            InsideSiegeZone: true,
            VictimKarma: 1,
            KarmaExpLostRate: karmaRate);
        var rulesResult = PlayerDeathConsequenceRules.ComputeDeathExpLoss(exp, 55, Rules, Table, ctx);
        var oracle = AcisLevelExpOracle.DeathExpLoss(exp, 55, atWarOrSiege: true, karmaRate: karmaRate);

        Assert.Equal(oracle.LostExp, rulesResult.Lost);
        Assert.Equal(oracle.ExpAfter, rulesResult.NewExp);
        Assert.Equal(oracle.LevelAfter, rulesResult.NewLevel);
    }
}