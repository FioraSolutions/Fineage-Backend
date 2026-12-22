using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Unit tests for <see cref="PlayerDeathConsequenceRules"/> (Mobius death math without ZoneWorld).</summary>
public sealed class PlayerDeathConsequenceRulesTests
{
    [Theory]
    [InlineData(9, true, true)]
    [InlineData(9, false, false)]
    [InlineData(10, true, false)]
    public void IsLucky_matches_mobius_gate(int level, bool luckySkill, bool expected) =>
        Assert.Equal(expected, PlayerDeathConsequenceRules.IsLucky(level, luckySkill));

    [Fact]
    public void ComputeDeathExpLoss_uses_level_bar_not_absolute_exp()
    {
        var rules = DeathRuleCatalog.LoadDefault();
        var table = GameData.LoadDefault().Classes!.Experience;
        long bar = PlayerDeathConsequenceRules.ExpToBeLevel(table, 21)
            - PlayerDeathConsequenceRules.ExpToBeLevel(table, 20);
        long baseExp = PlayerDeathConsequenceRules.ExpToBeLevel(table, 20) + bar - 1;

        var nearLevelUp = PlayerDeathConsequenceRules.ComputeDeathExpLoss(baseExp, 20, rules, table);
        var atFloor = PlayerDeathConsequenceRules.ComputeDeathExpLoss(
            PlayerDeathConsequenceRules.ExpToBeLevel(table, 20), 20, rules, table);

        Assert.Equal(nearLevelUp.Lost, atFloor.Lost);
        Assert.Equal(14_329, nearLevelUp.Lost);
        Assert.Equal(20, nearLevelUp.NewLevel);
        Assert.False(nearLevelUp.Deleveled);
    }

    [Fact]
    public void DeathPenalty_roll_is_inclusive_1_to_chance()
    {
        Assert.True(PlayerDeathConsequenceRules.DeathPenaltyRollSucceeds(20, 20));
        Assert.False(PlayerDeathConsequenceRules.DeathPenaltyRollSucceeds(20, 21));
        Assert.Equal(1, PlayerDeathConsequenceRules.DeathPenaltyLevelAfterRoll(0, 100, 1));
        Assert.Equal(0, PlayerDeathConsequenceRules.DeathPenaltyLevelAfterRoll(0, 20, 21));
        Assert.Equal(15, PlayerDeathConsequenceRules.DeathPenaltyLevelAfterRoll(15, 100, 1));
    }

    [Fact]
    public void ComputeResurrectionExpGain_matches_restore_formula()
    {
        Assert.Equal(0, PlayerDeathConsequenceRules.ComputeResurrectionExpGain(0, 100, 50));
        Assert.Equal(0, PlayerDeathConsequenceRules.ComputeResurrectionExpGain(200, 100, 0));
        Assert.Equal(50, PlayerDeathConsequenceRules.ComputeResurrectionExpGain(200, 100, 50));
        Assert.Equal(100, PlayerDeathConsequenceRules.ComputeResurrectionExpGain(200, 100, 100));
    }

    [Theory]
    [InlineData(0, 1.2, 0)]
    [InlineData(100, 1.2, 100)]
    [InlineData(50, 1.0, 50)]
    [InlineData(50, 1.5, 90)]
    [InlineData(10, 4.0, 60)]
    public void SkillResurrectRestorePercent_wit_bonus_and_cap(double power, double wit, double expected) =>
        Assert.Equal(expected, PlayerDeathConsequenceRules.SkillResurrectRestorePercent(power, wit), 3);

    [Fact]
    public void ComputeDeathExpLoss_lost_is_exp_before_minus_new_not_unclamped_table_share()
    {
        var rules = DeathRuleCatalog.LoadDefault();
        var table = GameData.LoadDefault().Classes!.Experience;
        const long before = 50;
        var result = PlayerDeathConsequenceRules.ComputeDeathExpLoss(before, 20, rules, table);
        Assert.Equal(before, result.ExpBeforeDeath);
        Assert.Equal(0, result.NewExp);
        Assert.Equal(before, result.Lost);
        Assert.True(rules.ExpLost(20, PlayerDeathConsequenceRules.ExpToBeLevel(table, 21)
            - PlayerDeathConsequenceRules.ExpToBeLevel(table, 20)) > before);
    }

    [Fact]
    public void ComputeDeathExpLoss_no_change_preserves_exp_snapshot()
    {
        var noChange = PlayerDeathConsequenceRules.DeathExpLossResult.NoChange(50_000, 12);
        Assert.Equal(0, noChange.Lost);
        Assert.Equal(50_000, noChange.ExpBeforeDeath);
        Assert.Equal(50_000, noChange.NewExp);
        Assert.Equal(12, noChange.NewLevel);
    }

    [Fact]
    public void ApplyDelevelSkillAdjustments_drops_or_downgrades_out_of_range_rows()
    {
        var game = GameData.LoadDefault();
        var tree = game.SkillTrees.FindClass(18)!;
        var learned = new Dictionary<int, int> { [141] = 3, [1405] = 1 };

        PlayerDeathConsequenceRules.ApplyDelevelSkillAdjustments(learned, playerLevel: 1, [tree]);

        Assert.Equal(2, learned[141]);
        Assert.False(learned.ContainsKey(1405));
    }
}